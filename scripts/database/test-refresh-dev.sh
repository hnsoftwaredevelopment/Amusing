#!/usr/bin/env bash
set -euo pipefail
umask 077

script="$(realpath "$(dirname "$0")/refresh-dev.py")"
root="$(mktemp -d)"
server_pid=
cleanup() {
    if [[ -n "$server_pid" ]]; then
        kill "$server_pid" 2>/dev/null || true
        wait "$server_pid" 2>/dev/null || true
    fi
    rm -rf -- "$root"
}
trap cleanup EXIT

server="$(command -v mariadbd || printf '%s' /usr/sbin/mariadbd)"
mariadb-install-db --no-defaults --datadir="$root/data" --skip-test-db >"$root/install.log" 2>&1
"$server" --no-defaults --skip-networking --skip-log-bin --innodb-buffer-pool-size=32M \
    --datadir="$root/data" --socket="$root/db.sock" --pid-file="$root/db.pid" >"$root/server.log" 2>&1 &
server_pid=$!
db() { mariadb --no-defaults --socket="$root/db.sock" --batch --skip-column-names "$@"; }
for attempt in {1..100}; do
    if db -e 'SELECT 1' > /dev/null 2>&1; then break; fi
    sleep 0.1
done

db <<'SQL'
CREATE DATABASE kan24_fixture_source CHARACTER SET utf8mb4;
CREATE DATABASE kan24_fixture_dev CHARACTER SET utf8mb4;
CREATE TABLE kan24_fixture_source.sample (label VARCHAR(100)) ENGINE=InnoDB;
INSERT INTO kan24_fixture_source.sample VALUES ('synthetic source');
CREATE TABLE kan24_fixture_dev.sample (label VARCHAR(100)) ENGINE=InnoDB;
INSERT INTO kan24_fixture_dev.sample VALUES ('previous dev');
CREATE USER 'fixture_reader'@'localhost';
CREATE USER 'fixture_stage'@'localhost';
CREATE USER 'fixture_target'@'localhost';
GRANT SELECT ON kan24_fixture_source.* TO 'fixture_reader'@'localhost';
GRANT ALL ON kan24_fixture_dev_candidate.* TO 'fixture_stage'@'localhost';
GRANT ALL ON kan24_fixture_dev_checkpoint.* TO 'fixture_stage'@'localhost';
GRANT ALL ON kan24_fixture_dev.* TO 'fixture_target'@'localhost';
SQL

export FIXTURE_HOME="$root"
export FIXTURE_CLIENT="$(command -v mariadb)"
mkdir "$root/bin" "$root/state"
printf '[client]\nuser=fixture_reader\n' >"$root/source.cnf"
printf '[client]\nuser=fixture_stage\n' >"$root/stage.cnf"
printf '[client]\nuser=fixture_target\n' >"$root/target.cnf"
cat >"$root/hook" <<'HOOK'
#!/usr/bin/env bash
set -euo pipefail
root="$FIXTURE_HOME"
database="$1"
query() {
    "$FIXTURE_CLIENT" --no-defaults --socket="$root/db.sock" --batch --skip-column-names "$database" -e "$1"
}
case "${0##*/}" in
    preflight) [[ ! -e "$root/blocked" ]] ;;
    prepare) query "UPDATE sample SET label = 'masked fixture'" ;;
    check) [[ "$(query 'SELECT COUNT(*) FROM sample')" == 1 ]] ;;
    quiesce) touch "$root/blocked" ;;
    probe)
        [[ -e "$root/blocked" ]]
        query 'SELECT label FROM sample' >"$root/probed"
        ;;
    resume) rm -f -- "$root/blocked" ;;
esac
HOOK
chmod +x "$root/hook"
for hook in preflight prepare check quiesce probe resume; do
    ln -s "$root/hook" "$root/$hook"
done

cat >"$root/bin/mariadb" <<'WRAPPER'
#!/usr/bin/env bash
set -euo pipefail
root="$FIXTURE_HOME"
if [[ "${*: -2}" == '--database kan24_fixture_dev' && -f "$root/fault" ]]; then
    fault="$(cat "$root/fault")"
    rm -- "$root/fault"
    if [[ "$fault" == import ]]; then
        exec "$FIXTURE_CLIENT" "$@" <<< 'CREATE TABLE partial (id INT); INVALID SQL;'
    fi
    "$FIXTURE_CLIENT" "$@" <<< 'CREATE TABLE partial (id INT);'
    kill -KILL "$PPID"
    for attempt in {1..100}; do
        if [[ -e "$root/release-child" ]]; then break; fi
        sleep 0.1
    done
    exit 1
fi
exec "$FIXTURE_CLIENT" "$@"
WRAPPER
chmod +x "$root/bin/mariadb"
export PATH="$root/bin:$PATH"

cat >"$root/config.json" <<JSON
{
  "socket": "$root/db.sock",
  "source": "kan24_fixture_source",
  "target": "kan24_fixture_dev",
  "accounts": {"source":"$root/source.cnf","stage":"$root/stage.cnf","target":"$root/target.cnf"},
  "hooks": {
    "preflight":"$root/preflight","prepare":"$root/prepare","check":"$root/check",
    "quiesce":"$root/quiesce","probe":"$root/probe","resume":"$root/resume"
  }
}
JSON

refresh() { python3 "$script" "$1" --config "$root/config.json" --state-dir "$root/state"; }
assert_data() {
    [[ "$(db kan24_fixture_dev -e 'SELECT label FROM sample')" == "$1" ]]
    [[ -z "$(db kan24_fixture_dev -e "SHOW TABLES LIKE 'partial'")" ]]
    [[ "$(db kan24_fixture_source -e 'SELECT label FROM sample')" == 'synthetic source' ]]
    [[ ! -e "$root/blocked" && ! -e "$root/state/refresh.json" ]]
}

refresh preview
assert_data 'previous dev'
echo 'PASS: preview preserves the original target'

echo import >"$root/fault"
if refresh execute; then exit 1; fi
assert_data 'previous dev'
echo 'PASS: failed target import restores the previous rows and removes partial DDL'

echo kill >"$root/fault"
if refresh execute; then exit 1; fi
[[ -e "$root/blocked" && -e "$root/state/refresh.json" ]]
[[ "$(db kan24_fixture_dev -e 'SHOW TABLES')" == partial ]]
if refresh recover; then exit 1; fi
touch "$root/release-child"
for attempt in {1..100}; do
    if flock -n "$root/state/lock" true; then break; fi
    sleep 0.1
done
if refresh execute; then exit 1; fi
refresh recover
refresh recover
assert_data 'previous dev'
echo 'PASS: new process restores after SIGKILL and recovery can be repeated'

refresh execute
assert_data 'masked fixture'
echo 'PASS: successful refresh publishes only the prepared synthetic data'
