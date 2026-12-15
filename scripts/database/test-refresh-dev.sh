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
CREATE USER 'fixture_app'@'localhost';
GRANT SELECT, INSERT ON kan24_fixture_dev.sample TO 'fixture_app'@'localhost';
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
verify_objects() {
    [[ "$(query "SELECT SECURITY_TYPE FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA=DATABASE() AND ROUTINE_NAME='read_sample'")" == INVOKER ]]
    [[ "$(query "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA=DATABASE() AND TRIGGER_NAME='normalise_sample'")" == 1 ]]
    if [[ "$database" == kan24_fixture_dev ]]; then
        local app=("$FIXTURE_CLIENT" --no-defaults --socket="$root/db.sock" --user=fixture_app --batch --skip-column-names "$database")
        [[ "$("${app[@]}" -e 'CALL read_sample()')" == "$(query 'SELECT label FROM sample')" ]]
        [[ "$("${app[@]}" -e "START TRANSACTION; INSERT INTO sample VALUES (' fixture '); SELECT label FROM sample WHERE label='FIXTURE'; ROLLBACK;")" == FIXTURE ]]
        if "${app[@]}" -e 'DELETE FROM sample' 2>/dev/null; then return 1; fi
        if "${app[@]}" -e 'SELECT label FROM kan24_fixture_source.sample' 2>/dev/null; then return 1; fi
    fi
}
case "${0##*/}" in
    restore-objects)
        case "$database" in
            kan24_fixture_dev|kan24_fixture_dev_candidate|kan24_fixture_dev_checkpoint) ;;
            *) exit 2 ;;
        esac
        query 'CREATE TRIGGER normalise_sample BEFORE INSERT ON sample FOR EACH ROW SET NEW.label=UPPER(TRIM(NEW.label)); CREATE PROCEDURE read_sample() SQL SECURITY INVOKER SELECT label FROM sample;'
        if [[ "$database" == kan24_fixture_dev ]]; then
            query "GRANT EXECUTE ON PROCEDURE kan24_fixture_dev.read_sample TO 'fixture_app'@'localhost'"
        fi
        ;;
    preflight) [[ ! -e "$root/blocked" ]] ;;
    prepare) query "UPDATE sample SET label = 'masked fixture'" ;;
    check) [[ "$(query 'SELECT COUNT(*) FROM sample')" == 1 ]]; verify_objects ;;
    quiesce) touch "$root/blocked" ;;
    probe)
        [[ -e "$root/blocked" ]]
        verify_objects
        query 'SELECT label FROM sample' >"$root/probed"
        ;;
    resume) rm -f -- "$root/blocked" ;;
esac
HOOK
chmod +x "$root/hook"
for hook in preflight prepare restore-objects check quiesce probe resume; do
    ln -s "$root/hook" "$root/$hook"
done

"$root/restore-objects" kan24_fixture_dev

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
    "preflight":"$root/preflight","prepare":"$root/prepare","restore-objects":"$root/restore-objects","check":"$root/check",
    "quiesce":"$root/quiesce","probe":"$root/probe","resume":"$root/resume"
  }
}
JSON

refresh() { python3 "$script" "$1" --config "$root/config.json" --state-dir "$root/state"; }
assert_data() {
    "$root/check" kan24_fixture_dev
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
echo 'PASS: failed target import restores the previous rows, trigger, procedure and app permissions'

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
