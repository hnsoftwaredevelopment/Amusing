import argparse
import stat
import subprocess
import time
from pathlib import Path

REQUESTS = (
    ("activatie", "mijn_account_activation", ""),
    ("wachtwoordherstel_mijn", "mijn_password_reset", " AND actor_type = 'choir_person'"),
    ("emailwijziging", "mijn_emailwijziging", ""),
    ("open_roluitnodiging", "mijn_role_invitations",
     " AND accepted_at IS NULL AND cancelled_at IS NULL"),
)
DATABASES = {"production-requests": "amusing", "dev-requests": "amusingdev"}
DEV_MAIL_DIRECTORY = Path("/var/lib/amusing-mijn-dev/mailopvang")
DEV_MAIL_SECONDS = 14 * 24 * 60 * 60


def request_sql(execute):
    statements = [
        "START TRANSACTION;" if execute else "START TRANSACTION READ ONLY;",
        "SET @cutoff = UTC_TIMESTAMP(6) - INTERVAL 30 DAY;",
    ]
    for label, table, extra in REQUESTS:
        predicate = f"expires_at <= @cutoff{extra}"
        if execute:
            statements.append(f"DELETE FROM {table} WHERE {predicate};")
            statements.append(f"SELECT '{label}', ROW_COUNT();")
        else:
            statements.append(f"SELECT '{label}', COUNT(*) FROM {table} WHERE {predicate};")
    return "\n".join([*statements, "COMMIT;"])


def cleanup_test_mail(directory, cutoff, execute):
    if directory.resolve(strict=True) != directory:
        raise ValueError("Mail pickup directory must be an absolute path without symlinks")

    count = 0
    for entry in directory.iterdir():
        if entry.suffix != ".eml":
            continue
        try:
            file = entry.lstat()
            if not stat.S_ISREG(file.st_mode) or file.st_mtime > cutoff:
                continue
            if execute:
                entry.unlink()
        except FileNotFoundError:
            continue
        count += 1
    return count


def main():
    parser = argparse.ArgumentParser(description="Count or remove expired Mijn requests or dev pickup mail.")
    parser.add_argument("scope", choices=(*DATABASES, "dev-mail"))
    parser.add_argument("--execute", action="store_true", help="Delete candidates. The default only counts.")
    args = parser.parse_args()
    mode = "deleted" if args.execute else "candidates"
    if args.scope == "dev-mail":
        count = cleanup_test_mail(DEV_MAIL_DIRECTORY, time.time() - DEV_MAIL_SECONDS, args.execute)
        counts = f"testmail\t{count}"
    else:
        result = subprocess.run(
            ["mariadb", "--protocol=socket", "--batch", "--skip-column-names", DATABASES[args.scope]],
            input=request_sql(args.execute), text=True, stdout=subprocess.PIPE, check=True,
        )
        counts = result.stdout.rstrip()
    print(f"{args.scope}\t{mode}\n{counts}")


if __name__ == "__main__":
    main()
