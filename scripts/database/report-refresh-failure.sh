#!/usr/bin/env bash
set -euo pipefail

state=/var/lib/amusing-refresh
recovery=completed
if ! /bin/bash "$state/bin/refresh-live-dev.sh" recover; then
    recovery=manual
fi
printf '%s Amusing dev refresh failed; recovery=%s\n' "$(date -u +%FT%TZ)" "$recovery" |
    tee "$state/last-failure" | systemd-cat --identifier=amusing-dev-refresh --priority=err
[[ "$recovery" == completed ]]
