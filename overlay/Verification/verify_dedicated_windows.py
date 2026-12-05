"""Validate a standalone host with the published Windows player and its administrator command."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request


ROOT = Path(__file__).resolve().parents[1]
PROXY_FREE = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def wait_for(test, process, description, timeout=45):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline and process.poll() is None:
        result = test()
        if result:
            return result
        time.sleep(.25)
    raise RuntimeError(f"{description} (exit {process.poll()})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--address", default="127.0.0.1")
    parser.add_argument("--player", type=Path)
    args = parser.parse_args()
    package = args.package.resolve()
    registry = json.loads((ROOT / "Builds/latest-artifacts.json").read_text("utf-8-sig"))
    player = (args.player or Path(registry["windows"]["client"])).resolve()
    evidence = Path(tempfile.mkdtemp(prefix="dedicated-windows-", dir=ROOT / "Verification"))
    print(evidence, flush=True)
    storage = evidence / "ServerData"
    with socket.socket() as port_reservation:
        port_reservation.bind(("127.0.0.1", 0))
        admin_port = port_reservation.getsockname()[1]

    def get(path, key=None):
        headers = {"X-Bnsm-Admin": key} if key else {}
        req = urllib.request.Request(f"http://127.0.0.1:{admin_port}{path}", headers=headers)
        with PROXY_FREE.open(req, timeout=3) as response:
            return json.load(response)

    def ready():
        try:
            status = get("/health")
            return status if status["status"] == "ready" else None
        except OSError:
            return None

    def admin(*arguments):
        windows_ps = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
        return subprocess.run([str(windows_ps), "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                               str(evidence / "Manage-AI.ps1"), *arguments],
                              capture_output=True, check=True, timeout=45)

    for file in ("Manage-AI.ps1", "server.json"):
        shutil.copyfile(package / file, evidence / file)
    (evidence / "server.json").write_text(json.dumps({"adminPort": admin_port}), "utf-8")
    host_command = [str(package / "Server/Bnsm.LocalServer.exe"), "--content-root", str(package),
                    "--save-root", str(storage), "--external", "--listen-address", args.address,
                    "--advertised-address", args.address, "--directory-port", "0",
                    "--login-port", "0", "--game-port", "0", "--debug-port", str(admin_port)]

    def finish(process):
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=12)

    with (evidence / "host.log").open("wb") as host_log:
        host = subprocess.Popen(host_command, stdout=host_log, stderr=subprocess.STDOUT,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            health = wait_for(ready, host, "Dedicated host could not start")
            assert health["dedicated"] and health["bots"] == 0
            for path, expected in (("/admin/bots", 401), ("/debug/bots", 404)):
                try:
                    get(path)
                except urllib.error.HTTPError as error:
                    assert error.code == expected
                else:
                    raise AssertionError(path)
            env = dict(os.environ, BNSM_CONNECTION_MODE="external", BNSM_CONNECTION_HOST=args.address,
                       BNSM_CONNECTION_PORT=str(health["directoryPort"]))
            env.pop("BNSM_CONTENT_SELECTION", None)
            log = evidence / "client.log"
            client = subprocess.Popen([str(player), "-batchmode", "-nographics", "-bnsm-probe", "-bnsm-autoconnect",
                                       "-logFile", str(log)], cwd=player.parent, env=env,
                                      creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                profile = Path(health["saveProfile"]["directory"]) / "players.json"

                def connected():
                    if not log.is_file() or not profile.is_file():
                        return False
                    try:
                        players = json.loads(profile.read_text("utf-8-sig"))
                    except (OSError, ValueError):
                        return False
                    return (any(row["Account"].startswith("bnsm-") for row in players)
                            and "scene=Game;" in log.read_text("utf-8-sig", errors="replace"))

                wait_for(connected, client, "The published Windows player failed external login", timeout=65)
            finally:
                finish(client)
            key = (storage / "admin-key.txt").read_text("utf-8").strip()
            assert get("/admin/bots", key)["count"] == 0
            admin("-Action", "add", "-Count", "2", "-Strength", "regular")
            residents = get("/admin/bots", key)
            assert residents["count"] == 2 and not residents["settings"]["automaticPopulation"] and not residents["factionPvpReady"]
            uid = residents["bots"][0]["uid"]
            admin("-Action", "configure", "-Uid", str(uid), "-Strength", "expert", "-Style", "control")
            assert next(row for row in get("/admin/bots", key)["bots"] if row["uid"] == uid)["style"] == "control"
        finally:
            finish(host)

    with (evidence / "restart.log").open("wb") as host_log:
        host = subprocess.Popen(host_command, stdout=host_log, stderr=subprocess.STDOUT,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            assert wait_for(ready, host, "Dedicated host could not restart")["bots"] == 2
            assert {row["uid"] for row in get("/admin/bots", key)["bots"]} == {row["uid"] for row in residents["bots"]}
        finally:
            finish(host)
    proof = {"passed": True, "nativeWindowsLogin": True, "startsWithZeroResidents": True,
             "adminAuthentication": True, "manualResidentsPersist": True,
             "clientAssemblySha256": hashlib.sha256((player.parent / "BnsmLocal_Data/Managed/Assembly-CSharp.dll").read_bytes()).hexdigest(),
             "serverCoreSha256": hashlib.sha256((package / "Server/Bnsm.ServerCore.dll").read_bytes()).hexdigest(),
             "verificationDirectory": str(evidence)}
    (ROOT / "Builds/evidence/dedicated-windows-latest.json").write_text(json.dumps(proof, indent=2), "utf-8")
    print(json.dumps(proof))


if __name__ == "__main__":
    main()
