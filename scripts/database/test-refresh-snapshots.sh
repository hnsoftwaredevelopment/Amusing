#!/usr/bin/env bash
set -euo pipefail
umask 077

# Run as the operator. sudo is used solely for read-only snapshots and metadata.
scratch="$(mktemp -d)"
pid=
cleanup() {
    if [[ -n "$pid" ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
    fi
    rm -rf -- "$scratch"
}
trap cleanup EXIT

dump_live() {
    sudo -n mariadb-dump --protocol=socket --single-transaction --quick \
        --skip-lock-tables --skip-events --skip-dump-date "$@"
}
for schema in amusing amusingdev; do
    # Abort on objects that this pilot intentionally does not import.
    unsupported="$(sudo -n mariadb --protocol=socket -NB -e "
        SELECT
            (SELECT COUNT(*) FROM information_schema.TABLES
             WHERE TABLE_SCHEMA='$schema' AND (TABLE_TYPE <> 'BASE TABLE' OR ENGINE <> 'InnoDB'))
          + (SELECT COUNT(*) FROM information_schema.EVENTS WHERE EVENT_SCHEMA='$schema')")"
    [[ "$unsupported" == 0 ]]
done
excluded_data=(
    ah_personen_wachtwoorden tokens
    mijn_account_activation mijn_password_reset mijn_emailwijziging mijn_role_invitations
    mijn_inschrijfmail mijn_planningswaarschuwing_event beheer_mail_campaign beheer_mail_message
)
exclude=()
for table in "${excluded_data[@]}"; do
    exclude+=("--ignore-table-data=amusing.$table")
done
dump_live --skip-triggers --skip-routines "${exclude[@]}" amusing >"$scratch/source.sql"
dump_live --triggers --routines amusingdev >"$scratch/previous.sql"
dump_live --no-create-info --no-data --triggers --routines amusingdev >"$scratch/objects.sql"

server="$(command -v mariadbd || printf '%s' /usr/sbin/mariadbd)"
mariadb-install-db --no-defaults --datadir="$scratch/data" --skip-test-db >"$scratch/install.log" 2>&1
"$server" --no-defaults --skip-networking --skip-log-bin --innodb-buffer-pool-size=32M \
    --datadir="$scratch/data" --socket="$scratch/db.sock" --pid-file="$scratch/db.pid" >"$scratch/server.log" 2>&1 &
pid=$!
db() { mariadb --no-defaults --protocol=socket --socket="$scratch/db.sock" "$@" 2>"$scratch/client.log"; }
for attempt in {1..100}; do
    if db -e 'SELECT 1' > /dev/null 2>&1; then break; fi
    sleep 0.1
done
schema_defaults="$(sudo -n mariadb --protocol=socket -NB -e "
    SELECT CONCAT(DEFAULT_CHARACTER_SET_NAME, ' ', DEFAULT_COLLATION_NAME)
    FROM information_schema.SCHEMATA WHERE SCHEMA_NAME='amusingdev'")"
[[ "$schema_defaults" =~ ^[a-zA-Z0-9_]+[[:space:]][a-zA-Z0-9_]+$ ]]
read -r charset collation <<<"$schema_defaults"
reset_target() {
    db -e "DROP DATABASE IF EXISTS amusingdev;
           CREATE DATABASE amusingdev CHARACTER SET $charset COLLATE $collation;"
}
snapshot() {
    local manifest="$1"
    db -NB -e "
        SELECT TRIGGER_NAME, DEFINER, EVENT_MANIPULATION, ACTION_TIMING, ACTION_STATEMENT
        FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev' ORDER BY TRIGGER_NAME;
        SELECT ROUTINE_NAME, DEFINER, SECURITY_TYPE, ROUTINE_DEFINITION
        FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev' ORDER BY ROUTINE_NAME;" >"$manifest"
}
digest_data() {
    mariadb-dump --no-defaults --protocol=socket --socket="$scratch/db.sock" \
        --no-create-info --skip-triggers --skip-routines --skip-lock-tables --skip-dump-date \
        --order-by-primary amusingdev "$@" | sha256sum
}

reset_target
db --binary-mode amusingdev <"$scratch/previous.sql"
snapshot "$scratch/objects.before"
before="$(digest_data)"
read -r triggers routines < <(db -NB -e "
    SELECT (SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev'),
           (SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev')")
[[ "$triggers" -gt 0 && "$routines" -gt 0 ]]

reset_target
db --binary-mode amusingdev <"$scratch/source.sql"
contacts_before="$(digest_data ah_zanggroepen ah_personen ah_contactgegevens)"
db amusingdev -e "START TRANSACTION;
    UPDATE ah_beheer SET password='', PasswordHash=NULL;
    UPDATE beheer_mail_gate SET last_attempt=NULL, paused_until=NULL, blocked_reason=NULL;
    COMMIT;"
[[ "$(db -NB amusingdev -e "SELECT COUNT(*) FROM ah_beheer WHERE password <> '' OR COALESCE(PasswordHash,'') <> ''")" == 0 ]]
for table in "${excluded_data[@]}"; do
    [[ "$(db -NB amusingdev -e "SELECT COUNT(*) FROM \`$table\`")" == 0 ]]
done
[[ "$contacts_before" == "$(digest_data ah_zanggroepen ah_personen ah_contactgegevens)" ]]
echo 'PASS: choir and contact data preserved; excluded credentials, tokens and queues kept out of the candidate'
db --binary-mode amusingdev <"$scratch/objects.sql"
snapshot "$scratch/objects.candidate"
cmp -s "$scratch/objects.before" "$scratch/objects.candidate"
# Nothing starts against this copy. Database contents stay inside the private scratch directory.
echo "PASS: production snapshot imported with $triggers dev triggers and $routines dev procedures"

reset_target
db --binary-mode amusingdev <"$scratch/previous.sql"
snapshot "$scratch/objects.after"
cmp -s "$scratch/objects.before" "$scratch/objects.after"
[[ "$before" == "$(digest_data)" ]]
echo 'PASS: original dev data and object definitions restored from the recovery snapshot'
