import socket
import subprocess
import sys
import tempfile
from contextlib import ExitStack
from pathlib import Path


DENIED = ("IPAddressDeny=any", "RestrictAddressFamilies=AF_UNIX")


def probe(expected, path, *ports):
    for family, address, port in zip(
            (socket.AF_INET, socket.AF_INET6), ("127.0.0.1", "::1"), ports, strict=True):
        try:
            with socket.socket(family) as client:
                client.settimeout(2)
                client.connect((address, int(port)))
        except OSError:
            if expected != "blocked":
                raise
        else:
            if expected == "blocked":
                raise RuntimeError("TCP egress reached the canary")
    with socket.socket(socket.AF_UNIX) as client:
        client.connect(path)


def test():
    with tempfile.TemporaryDirectory() as directory, ExitStack() as stack:
        path = str(Path(directory) / "local.sock")
        unix = stack.enter_context(socket.socket(socket.AF_UNIX))
        unix.bind(path)
        unix.listen()
        ports = []
        for family, address in ((socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")):
            listener = stack.enter_context(socket.socket(family))
            listener.bind((address, 0))
            listener.listen()
            ports.append(str(listener.getsockname()[1]))

        command = ["systemd-run", "--wait", "--pipe", "--collect", "--quiet"]
        script = str(Path(__file__).resolve())
        subprocess.run(command + [sys.executable, script, "allowed", path, *ports], check=True)
        for setting in DENIED:
            subprocess.run(command + [f"--property={setting}", sys.executable, script,
                                      "blocked", path, *ports], check=True)
            print(f"PASS: {setting} blocked IPv4 and IPv6; Unix socket remained usable")


if __name__ == "__main__":
    if len(sys.argv) > 1:
        probe(*sys.argv[1:])
    else:
        test()
