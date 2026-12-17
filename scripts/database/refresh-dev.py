import argparse
import fcntl
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
from pathlib import Path


class RefreshError(Exception):
    pass


def private_path(path, directory=False):
    mode = path.stat()
    expected = stat.S_ISDIR if directory else stat.S_ISREG
    if (path.resolve(strict=True) != path or not expected(mode.st_mode)
            or mode.st_uid != os.geteuid() or mode.st_mode & 0o077):
        raise RefreshError("Expected a private absolute path owned by the runner")
    return path


class Refresh:
    def __init__(self, config, state, lock_fd):
        self.socket = Path(config["socket"])
        self.source, self.target = config["source"], config["target"]
        if (self.source, self.target) != ("amusing", "amusingdev") and (
                self.source, self.target) != ("kan24_fixture_source", "kan24_fixture_dev"):
            raise RefreshError("Unsupported database pair")
        if not self.socket.is_absolute() or not stat.S_ISSOCK(self.socket.stat().st_mode):
            raise RefreshError("An explicit MariaDB Unix socket is required")
        self.candidate = self.target + "_candidate"
        self.checkpoint = self.target + "_checkpoint"
        self.accounts = {
            role: private_path(Path(config["accounts"][role]))
            for role in ("source", "stage", "target")
        }
        if len(set(self.accounts.values())) != 3:
            raise RefreshError("Use separate option files for source, stage and target")
        self.hooks = {}
        for name in ("preflight", "prepare", "restore-objects", "check", "quiesce", "probe", "resume"):
            command = Path(config["hooks"][name])
            if not command.is_absolute() or not command.is_file() or not os.access(command, os.X_OK):
                raise RefreshError(f"Missing executable hook: {name}")
            self.hooks[name] = command
        self.lock_fd = lock_fd
        self.state = state
        self.journal = state / "refresh.json"
        self.backup = state / "previous.sql"
        self.binding = [str(self.socket), self.source, self.target]

    def run(self, args, label, **kwargs):
        # An interrupted runner must retain the lock until its in-flight child exits.
        result = subprocess.run(args, stderr=subprocess.DEVNULL, check=False,
                                pass_fds=(self.lock_fd,), **kwargs)
        if result.returncode:
            raise RefreshError(f"{label} failed (exit {result.returncode})")
        return result

    def hook(self, name, database):
        self.run([self.hooks[name], database], f"{name} hook",
                 stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL)

    def mysql(self, tool, role):
        return [tool, f"--defaults-file={self.accounts[role]}", "--protocol=socket",
                f"--socket={self.socket}"]

    def sql(self, role, statement):
        return self.run(self.mysql("mariadb", role) + [
            "--batch", "--skip-column-names", "--execute", statement
        ], f"{role} metadata/DDL", stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE, text=True).stdout.splitlines()

    def inventory(self, role, database):
        schema = self.sql(role, "SELECT DEFAULT_CHARACTER_SET_NAME, DEFAULT_COLLATION_NAME "
                          "FROM information_schema.SCHEMATA "
                          f"WHERE SCHEMA_NAME = '{database}'")
        if len(schema) != 1 or not re.fullmatch(r"[a-zA-Z0-9_]+\t[a-zA-Z0-9_]+", schema[0]):
            raise RefreshError(f"Cannot determine schema defaults for {database}")
        objects = self.sql(role, "SELECT COUNT(*), "
                           "COALESCE(SUM(TABLE_TYPE <> 'BASE TABLE' OR ENGINE <> 'InnoDB'), 0) "
                           "FROM information_schema.TABLES "
                           f"WHERE TABLE_SCHEMA = '{database}'")
        count, unsupported = map(int, objects[0].split("\t"))
        if not count or unsupported:
            raise RefreshError(f"{database} must contain only InnoDB base tables")
        charset, collation = schema[0].split("\t")
        return {"charset": charset, "collation": collation}

    def dump(self, role, database, output):
        self.run(self.mysql("mariadb-dump", role) + [
            "--single-transaction", "--quick", "--skip-lock-tables", "--no-tablespaces",
            "--skip-triggers", "--skip-routines", "--skip-events", database
        ], f"{database} export", stdin=subprocess.DEVNULL, stdout=output)

    def restore(self, role, database, schema, source):
        charset, collation = schema["charset"], schema["collation"]
        if not all(re.fullmatch(r"[a-zA-Z0-9_]+", value) for value in (charset, collation)):
            raise RefreshError("Invalid schema defaults")
        self.sql(role, f"DROP DATABASE IF EXISTS `{database}`; "
                 f"CREATE DATABASE `{database}` CHARACTER SET {charset} COLLATE {collation}")
        source.seek(0)
        self.run(self.mysql("mariadb", role) + ["--binary-mode", "--database", database],
                 f"{database} import", stdin=source, stdout=subprocess.DEVNULL)

    def sync_state(self):
        fd = os.open(self.state, os.O_DIRECTORY)
        try:
            os.fsync(fd)
        finally:
            os.close(fd)

    def write_phase(self, phase, schema=None):
        temporary = self.state / "refresh.tmp"
        with temporary.open("w", encoding="utf-8") as file:
            json.dump({"binding": self.binding, "phase": phase, "schema": schema}, file)
            file.flush()
            os.fsync(file.fileno())
        temporary.replace(self.journal)
        self.sync_state()

    def recover(self):
        if not self.journal.exists():
            return
        record = json.loads(self.journal.read_text(encoding="utf-8"))
        if record["binding"] != self.binding:
            raise RefreshError("Pending recovery belongs to another database pair or socket")
        phase = record["phase"]
        if phase == "replacing":
            print("Restoring the previous dev database", flush=True)
            self.hook("quiesce", self.target)
            with self.backup.open("rb") as backup:
                self.restore("target", self.target, record["schema"], backup)
            self.hook("restore-objects", self.target)
            self.hook("probe", self.target)
            self.write_phase("verified")
        elif phase not in ("quiescing", "verified"):
            raise RefreshError("Unknown recovery phase")
        self.hook("resume", self.target)
        self.journal.unlink()
        self.sync_state()

    def clean_staging(self):
        for database in (self.candidate, self.checkpoint):
            self.sql("stage", f"DROP DATABASE IF EXISTS `{database}`")

    def save_backup(self):
        self.hook("check", self.target)
        schema = self.inventory("target", self.target)
        temporary = self.state / "previous.tmp"
        try:
            with temporary.open("w+b") as output:
                self.dump("target", self.target, output)
                output.flush()
                os.fsync(output.fileno())
                self.restore("stage", self.checkpoint, schema, output)
                self.hook("restore-objects", self.checkpoint)
                self.hook("check", self.checkpoint)
            temporary.replace(self.backup)
            self.sync_state()
        finally:
            temporary.unlink(missing_ok=True)
        return schema

    def refresh(self, execute):
        if execute and self.target == "amusingdev":
            raise RefreshError("Live dev replacement requires preservation of routines and triggers")
        if self.journal.exists():
            raise RefreshError("Pending recovery. Run the recover command first")
        users = [self.sql(role, "SELECT CURRENT_USER()")[0] for role in self.accounts]
        if len(set(users)) != len(self.accounts):
            raise RefreshError("MariaDB must authenticate three distinct accounts")
        self.hook("preflight", self.target)
        try:
            source_schema = self.inventory("source", self.source)
            with tempfile.TemporaryFile(dir=self.state) as raw:
                self.dump("source", self.source, raw)
                self.restore("stage", self.candidate, source_schema, raw)
            self.hook("prepare", self.candidate)
            self.hook("restore-objects", self.candidate)
            self.hook("check", self.candidate)
            if not execute:
                print("Candidate verified")
                return

            candidate_schema = self.inventory("stage", self.candidate)
            with tempfile.TemporaryFile(dir=self.state) as candidate:
                self.dump("stage", self.candidate, candidate)
                self.write_phase("quiescing")
                self.hook("quiesce", self.target)
                previous_schema = self.save_backup()
                self.write_phase("replacing", previous_schema)
                self.restore("target", self.target, candidate_schema, candidate)
                self.hook("restore-objects", self.target)
                self.hook("probe", self.target)
                self.write_phase("verified")
                self.recover()
                print("Refresh verified")
        except Exception:
            self.recover()
            raise
        finally:
            if not self.journal.exists():
                self.clean_staging()


def main():
    parser = argparse.ArgumentParser(description="Stage, refresh or recover the Amusing dev database")
    parser.add_argument("action", choices=("preview", "execute", "recover"))
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--state-dir", type=Path, required=True)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        state = private_path(args.state_dir, directory=True)
        with (state / "lock").open("a") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            config = json.loads(private_path(args.config).read_text(encoding="utf-8"))
            refresh = Refresh(config, state, lock.fileno())
            if args.action == "recover":
                refresh.recover()
                refresh.clean_staging()
            else:
                refresh.refresh(execute=args.action == "execute")
        return 0
    except RefreshError as error:
        print(f"Refresh failed: {error}", file=sys.stderr)
    except BlockingIOError:
        print("Refresh failed: another refresh process is active", file=sys.stderr)
    except (OSError, ValueError, KeyError) as error:
        print(f"Refresh failed: {type(error).__name__}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
