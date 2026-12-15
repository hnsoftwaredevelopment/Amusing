import json
import os
import subprocess
import sys
from pathlib import Path


BLOCK = Path("/var/lib/amusing-refresh/dev-start-blocked")
APPS = ("amusing-dev.service", "amusing-mijn-dev.service")
CLEANUPS = (
    "amusing-mijn-retention@dev-requests.service",
    "amusing-mijn-retention@dev-mail.service",
)
SYSTEMD_BUS = "org.freedesktop.systemd1"


def systemctl(*args, capture=False, check=True):
    return subprocess.run(
        ["systemctl", *args], check=check, text=True, capture_output=capture,
    )


def sync_directory():
    fd = os.open(BLOCK.parent, os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def bus_data(*args):
    result = subprocess.run(
        ["busctl", "--json=short", *args], check=True, capture_output=True, text=True,
    )
    return json.loads(result.stdout)["data"]


def require_conditions():
    for unit in APPS + CLEANUPS:
        path, = bus_data(
            "call", SYSTEMD_BUS, "/org/freedesktop/systemd1",
            f"{SYSTEMD_BUS}.Manager", "LoadUnit", "s", unit,
        )
        conditions = bus_data("get-property", SYSTEMD_BUS, path, f"{SYSTEMD_BUS}.Unit", "Conditions")
        if not any(row[:4] == ["ConditionPathExists", False, True, str(BLOCK)] for row in conditions):
            raise RuntimeError(f"Persistent start condition missing for {unit}")


def quiesce():
    require_conditions()
    BLOCK.touch(exist_ok=True)
    sync_directory()
    systemctl("stop", *APPS, *CLEANUPS)
    for unit in APPS + CLEANUPS:
        state = systemctl("show", unit, "--property=ActiveState", "--value", capture=True)
        if state.stdout.strip() not in ("inactive", "failed"):
            raise RuntimeError(f"Writer still running: {unit}")


def resume():
    require_conditions()
    BLOCK.unlink(missing_ok=True)
    sync_directory()
    try:
        systemctl("start", *APPS)
        for unit in APPS:
            systemctl("is-active", "--quiet", unit)
    except subprocess.CalledProcessError:
        quiesce()
        raise


def main():
    if len(sys.argv) != 3 or sys.argv[2] != "amusingdev":
        return 2
    action = {
        "check-dev-gate": require_conditions,
        "quiesce-dev": quiesce,
        "resume-dev": resume,
    }.get(sys.argv[1])
    if action is None:
        return 2
    action()
    return 0


if __name__ == "__main__":
    sys.exit(main())
