#!/usr/bin/env bash
set -euo pipefail
umask 077

state=/var/lib/amusing-refresh
script_dir="$(dirname "$(realpath "$0")")"
apps=(amusing-dev.service amusing-mijn-dev.service)
units=("${apps[@]}" amusing-mijn-retention@dev-requests.service amusing-mijn-retention@dev-mail.service)
[[ $EUID -eq 0 ]] || { echo 'Run via sudo on the Amusing VPS' >&2; exit 2; }
install -d -m 700 "$state"
exec 9>"$state/lock"
flock -n 9
gate() { python3 "$script_dir/dev-service-gate.py" "$1" amusingdev; }
live() { mariadb --protocol=socket --batch --skip-column-names "$@"; }
dump() {
    mariadb-dump --protocol=socket --single-transaction --quick --skip-lock-tables \
        --skip-events --skip-dump-date "$@"
}
sync_state() { sync -f "$state"; }
phase() {
    printf '%s\n' "$1" >"$state/phase.tmp"
    sync -d "$state/phase.tmp"
    mv -f "$state/phase.tmp" "$state/phase"
    sync_state
}
reset_live() {
    live -e 'DROP DATABASE IF EXISTS amusingdev;
             CREATE DATABASE amusingdev CHARACTER SET utf8mb3 COLLATE utf8mb3_general_ci;'
}
recover() {
    [[ -f "$state/phase" ]] || return 0
    if [[ "$(cat "$state/phase")" == replacing ]]; then
        echo 'Restoring the original dev database'
        gate quiesce-dev || return 1
        reset_live || return 1
        live --binary-mode amusingdev <"$state/previous.sql" 2>"$state/restore.err" || return 1
        [[ "$(live -e "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev'")" == 4 ]] || return 1
        [[ "$(live -e "SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev'")" == 11 ]] || return 1
        phase verified || return 1
    fi
    gate resume-dev || return 1
    rm -f -- "$state/phase"
    sync_state
}

case "${1:-}" in
    recover) recover; exit ;;
    execute|preview) ;;
    *) echo 'Usage: refresh-live-dev.sh execute|preview|recover' >&2; exit 2 ;;
esac
[[ ! -e "$state/phase" ]] || { echo 'Recover the previous run first' >&2; exit 1; }
for unit in "${apps[@]}"; do
    pid="$(systemctl show "$unit" -p MainPID --value)"
    [[ "$pid" -gt 0 ]]
    grep -azqx 'Amusing__BlockOutboundMail=true' "/proc/$pid/environ"
    case "$unit" in
      amusing-dev.service) key=DefaultConnection ;;
      amusing-mijn-dev.service) key=Mijn ;;
    esac
    grep -azqiE "^ConnectionStrings__${key}=([[:space:]]*[^;]+;)*[[:space:]]*Database[[:space:]]*=[[:space:]]*amusingdev[[:space:]]*(;|$)" "/proc/$pid/environ"
done
for schema in amusing amusingdev; do
    [[ "$(live -e "SELECT COUNT(*) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME='$schema' AND DEFAULT_COLLATION_NAME='utf8mb3_general_ci'")" == 1 ]]
    [[ "$(live -e "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA='$schema' AND (TABLE_TYPE<>'BASE TABLE' OR ENGINE<>'InnoDB')")" == 0 ]]
    [[ "$(live -e "SELECT COUNT(*) FROM information_schema.EVENTS WHERE EVENT_SCHEMA='$schema'")" == 0 ]]
done
[[ "$(live -e "SELECT COUNT(*) FROM mysql.procs_priv WHERE Db='amusingdev'")" == 0 ]]
[[ "$(live -e "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev'")" == 4 ]]
[[ "$(live -e "SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev'")" == 11 ]]
permission_tables=(beheer_permission_revision beheer_role_permission beheer_role_permission_audit)
permission_names="'beheer_permission_revision','beheer_role_permission','beheer_role_permission_audit'"
permission_count="$(live -e "SELECT COUNT(*) FROM information_schema.TABLES
    WHERE TABLE_SCHEMA='amusingdev' AND TABLE_NAME IN ($permission_names)")"
[[ "$permission_count" == 0 || "$permission_count" == "${#permission_tables[@]}" ]]
[[ "$(live -e "SELECT COUNT(*) FROM information_schema.TABLES p LEFT JOIN information_schema.TABLES d ON d.TABLE_SCHEMA='amusingdev' AND d.TABLE_NAME=p.TABLE_NAME WHERE p.TABLE_SCHEMA='amusing' AND p.TABLE_NAME<>'flyway_schema_history' AND p.TABLE_NAME NOT IN ($permission_names) AND d.TABLE_NAME IS NULL")" == 0 ]]
[[ "$(live -e "SELECT COUNT(*) FROM information_schema.COLUMNS d LEFT JOIN information_schema.COLUMNS p ON p.TABLE_SCHEMA='amusing' AND p.TABLE_NAME=d.TABLE_NAME AND p.COLUMN_NAME=d.COLUMN_NAME AND p.COLUMN_TYPE=d.COLUMN_TYPE AND p.IS_NULLABLE=d.IS_NULLABLE WHERE d.TABLE_SCHEMA='amusingdev' AND d.TABLE_NAME NOT IN ($permission_names) AND p.COLUMN_NAME IS NULL")" == 0 ]]

scratch="$(mktemp -d "$state/work.XXXXXXXX")"
server_pid=
cleanup() {
    rc=$?
    trap - EXIT
    if [[ -f "$state/phase" ]] && ! recover; then
        echo 'Recovery incomplete. Run the recover command before restarting dev.' >&2
        rc=1
    fi
    if [[ -n "$server_pid" ]]; then
        kill "$server_pid" 2>/dev/null || true
        wait "$server_pid" 2>/dev/null || true
    fi
    rm -rf -- "$scratch"
    exit "$rc"
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM

# The candidate is never on the running MariaDB server.
mariadb-install-db --no-defaults --user=root --datadir="$scratch/data" --skip-test-db >"$scratch/install.log" 2>&1
/usr/sbin/mariadbd --no-defaults --user=root --skip-networking --skip-log-bin --innodb-buffer-pool-size=32M \
    --datadir="$scratch/data" --socket="$scratch/db.sock" --pid-file="$scratch/db.pid" >"$scratch/server.log" 2>&1 &
server_pid=$!
stage() { mariadb --no-defaults --protocol=socket --socket="$scratch/db.sock" --batch --skip-column-names "$@"; }
for attempt in {1..100}; do
    if stage -e 'SELECT 1' >/dev/null 2>&1; then break; fi
    sleep .1
done
stage -e 'CREATE DATABASE amusingdev CHARACTER SET utf8mb3 COLLATE utf8mb3_general_ci;
          CREATE DATABASE previous_auth;'
excluded=(tokens mijn_account_activation mijn_password_reset mijn_emailwijziging mijn_role_invitations
          mijn_inschrijfmail mijn_planningswaarschuwing_event beheer_mail_campaign beheer_mail_message)
exclude=(--ignore-table=amusing.flyway_schema_history)
for table in "${permission_tables[@]}"; do exclude+=("--ignore-table=amusing.$table"); done
for table in "${excluded[@]}"; do exclude+=("--ignore-table-data=amusing.$table"); done
dump --skip-triggers --skip-routines "${exclude[@]}" amusing |
    stage --binary-mode amusingdev 2>"$scratch/candidate.err"

# Only independently set dev credentials carry over. The comparison also checks production hashes
# under other account IDs, in case the same credential was copied to more than one account.
dump --skip-triggers --skip-routines amusingdev ah_beheer ah_personen ah_personen_wachtwoorden |
    stage --binary-mode previous_auth 2>"$scratch/auth.err"
credential_file="$state/exercise-accounts"
[[ -f "$credential_file" && "$(stat -c '%u:%a' "$credential_file")" == 0:600 ]]
mapfile -t credentials <"$credential_file"
[[ "${#credentials[@]}" == 4 ]]
manage_user="${credentials[0]}"
manage_secret="${credentials[1]}"
portal_user="${credentials[2]}"
portal_secret="${credentials[3]}"
unset credentials
[[ "$manage_user" =~ ^kan24-[a-f0-9]{12}$ && "$portal_user" == "$manage_user@example.invalid" ]]
[[ "$manage_secret" =~ ^[a-f0-9]{36}$ && "$portal_secret" =~ ^[a-f0-9]{36}$ ]]
manage_hash="$(printf '%s' "$manage_secret" | php -r 'echo password_hash(stream_get_contents(STDIN), PASSWORD_BCRYPT, ["cost"=>12]);')"
portal_hash="$(printf '%s' "$portal_secret" | php -r 'echo password_hash(stream_get_contents(STDIN), PASSWORD_BCRYPT, ["cost"=>12]);')"
stage amusingdev <<SQL
START TRANSACTION;
CREATE TEMPORARY TABLE production_hashes (hash VARBINARY(1024) NOT NULL);
INSERT INTO production_hashes
SELECT hash FROM ah_personen_wachtwoorden WHERE COALESCE(hash,'') <> ''
UNION ALL SELECT PasswordHash FROM ah_beheer WHERE COALESCE(PasswordHash,'') <> ''
UNION ALL SELECT password FROM ah_beheer WHERE COALESCE(password,'') <> '';
UPDATE ah_beheer p
LEFT JOIN previous_auth.ah_beheer d ON BINARY d.username=BINARY p.username AND d.user_id=p.user_id
LEFT JOIN production_hashes h ON h.hash=BINARY d.PasswordHash
SET p.password='', p.PasswordHash=IF(h.hash IS NULL AND d.PasswordHash LIKE '\$2%',d.PasswordHash,NULL);
DELETE FROM ah_personen_wachtwoorden;
INSERT INTO ah_personen_wachtwoorden(id,hash)
SELECT p.persoon_id,w.hash
FROM previous_auth.ah_personen_wachtwoorden w
JOIN previous_auth.ah_personen d ON d.persoon_id=w.id
JOIN ah_personen p ON p.persoon_id=d.persoon_id AND BINARY p.email=BINARY d.email
LEFT JOIN production_hashes h ON h.hash=BINARY w.hash
WHERE h.hash IS NULL AND w.hash LIKE '\$2%';
UPDATE beheer_mail_gate SET last_attempt=NULL, paused_until=NULL, blocked_reason=NULL;
INSERT INTO ah_beheer(username,password,role,PasswordHash) VALUES('$manage_user','','admin','$manage_hash');
INSERT INTO ah_personen(voornaam,achternaam,email) VALUES('Oefenaccount','KAN-24','$portal_user');
SET @tester=LAST_INSERT_ID();
INSERT INTO ah_personen_wachtwoorden(id,hash) VALUES(@tester,'$portal_hash');
INSERT INTO ah_personen_rollen(persoon_id,zanggroep_id,rol)
SELECT @tester,zanggroep_id,'contactpersoon1' FROM ah_zanggroepen WHERE actief=1 ORDER BY zanggroep_id LIMIT 1;
COMMIT;
SQL
choir="$(stage amusingdev -e "SELECT r.zanggroep_id FROM ah_personen_rollen r JOIN ah_personen p USING(persoon_id) WHERE p.email='$portal_user'")"
[[ "$choir" =~ ^[0-9]+$ ]]
for table in "${excluded[@]}"; do
    [[ "$(stage amusingdev -e "SELECT COUNT(*) FROM \`$table\`")" == 0 ]]
done
preserve_dev_permissions() {
    if [[ "$permission_count" == 0 ]]; then return; fi

    # Capture dev state in one consistent snapshot. In execute mode the writers
    # are already stopped, so updates made during candidate preparation survive.
    dump --compact --order-by-primary --skip-triggers --skip-routines \
        amusingdev "${permission_tables[@]}" >"$scratch/dev-permissions.sql"
    stage --binary-mode amusingdev <"$scratch/dev-permissions.sql" 2>"$scratch/dev-permissions.err"
    [[ "$(stage amusingdev -e 'SELECT COUNT(*) FROM beheer_permission_revision WHERE id=1')" == 1 ]]
    mariadb-dump --no-defaults --protocol=socket --socket="$scratch/db.sock" --single-transaction --quick \
        --skip-lock-tables --skip-events --skip-dump-date --compact --order-by-primary \
        --skip-triggers --skip-routines amusingdev "${permission_tables[@]}" >"$scratch/staged-permissions.sql"
    cmp -s "$scratch/dev-permissions.sql" "$scratch/staged-permissions.sql"
    echo 'Verified the three dev permissions tables in the candidate.'
}

dump --no-data --no-create-info --triggers --routines amusingdev >"$scratch/objects.sql"
stage --binary-mode amusingdev <"$scratch/objects.sql" 2>"$scratch/objects.err"
[[ "$(stage -e "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev'")" == 4 ]]
[[ "$(stage -e "SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev'")" == 11 ]]
echo 'Prepared the isolated candidate with mail queues empty.'
if [[ "$1" == preview ]]; then preserve_dev_permissions; exit 0; fi

# Apply the persistent gate to dev units only. No timer is installed or enabled here.
for unit in "${units[@]}"; do
    directory="/etc/systemd/system/$unit.d"
    install -d -m 755 "$directory"
    install -o root -g root -m 644 "$script_dir/kan24-dev-start.conf" "$directory/98-kan24-gate.conf"
done
systemctl daemon-reload
gate check-dev-gate
phase quiescing
gate quiesce-dev
preserve_dev_permissions
# Export the prepared data after capturing the latest dev-only settings.
mariadb-dump --no-defaults --protocol=socket --socket="$scratch/db.sock" --skip-lock-tables \
    --skip-routines --skip-triggers --skip-events amusingdev >"$scratch/candidate.sql"
dump --triggers --routines amusingdev >"$scratch/previous.sql"
stage -e 'DROP DATABASE amusingdev; CREATE DATABASE amusingdev CHARACTER SET utf8mb3 COLLATE utf8mb3_general_ci;'
stage --binary-mode amusingdev <"$scratch/previous.sql" 2>"$scratch/checkpoint.err"
[[ "$(stage -e "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA='amusingdev'")" == 4 ]]
[[ "$(stage -e "SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA='amusingdev'")" == 11 ]]
install -m 600 "$scratch/previous.sql" "$state/previous.new"
sync -d "$state/previous.new"
mv -f "$state/previous.new" "$state/previous.sql"
sync_state
phase replacing
reset_live
live --binary-mode amusingdev <"$scratch/candidate.sql" 2>"$scratch/import.err"
live --binary-mode amusingdev <"$scratch/objects.sql" 2>"$scratch/live-objects.err"
gate resume-dev

# Use public HTTPS so cookie protection and the actual reverse proxy are part of the proof.
export TEST_ADMIN_USER="$manage_user" TEST_ADMIN_SECRET="$manage_secret"
export TEST_PORTAL_USER="$portal_user" TEST_PORTAL_SECRET="$portal_secret" TEST_CHOIR="$choir"
python3 "$script_dir/verify-live-refresh.py"
phase verified
date -u +%FT%TZ >"$state/last-success.tmp"
sync -d "$state/last-success.tmp"
mv -f "$state/last-success.tmp" "$state/last-success"
rm -f -- "$state/phase"
sync_state
echo 'The dev copy is live and both acceptance logins passed.'
