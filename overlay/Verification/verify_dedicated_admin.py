"""Drive the packaged console, then verify its effects across a supervised restart."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import tempfile
import urllib.error
import urllib.request
import uuid

from verify_dedicated_windows import PROXY_FREE, ROOT, wait_for


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--player", type=Path)
    args = parser.parse_args()
    package = args.package.resolve()
    area = Path(tempfile.mkdtemp(prefix="dedicated-admin-", dir=ROOT / "Verification"))
    print(area, flush=True)
    bundle = area / "Server Test"
    # The build cache can live on Z: while isolated verification remains on I:.
    shutil.copytree(package, bundle, copy_function=shutil.copy2, ignore=shutil.ignore_patterns("server.json"))
    probes = [socket.socket() for _ in range(4)]
    try:
        for probe in probes:
            probe.bind(("127.0.0.1", 0))
        directory, login, game, admin = (probe.getsockname()[1] for probe in probes)
    finally:
        for probe in probes:
            probe.close()
    (bundle / "server.json").write_text(json.dumps(dict(address="127.0.0.1", directoryPort=directory,
                                                       loginPort=login, gamePort=game, adminPort=admin)), "utf-8")

    ps = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    def file(name, *parameters):
        return [str(ps), "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(bundle / name), *parameters]

    def command(*parameters):
        result = subprocess.run(file("Server-Console.ps1", *parameters), capture_output=True,
                                creationflags=subprocess.CREATE_NO_WINDOW, timeout=60)
        assert not result.returncode, (parameters, result.stdout[-1024:], result.stderr[-1024:])
        return result

    def get_health():
        try:
            with PROXY_FREE.open(f"http://127.0.0.1:{admin}/health", timeout=2) as response:
                return json.load(response)
        except OSError:
            return None

    def post(*words, key=None, request_id=None, expected_process=0):
        headers = {"Content-Type": "application/json; charset=utf-8"}
        if key:
            headers["X-Bnsm-Admin"] = key
        body = json.dumps(dict(id=request_id or str(uuid.uuid4()), arguments=words, expectedProcess=expected_process))
        req = urllib.request.Request(f"http://127.0.0.1:{admin}/admin/command", body.encode(), headers)
        with PROXY_FREE.open(req, timeout=8) as response:
            return json.load(response)

    registry = json.loads((ROOT / "Builds/latest-artifacts.json").read_text("utf-8-sig"))
    player = (args.player or Path(registry["windows"]["client"])).resolve()
    with (area / "supervisor.log").open("wb") as output:
        supervisor = subprocess.Popen(file("Start-Server.ps1"), stdout=output, stderr=subprocess.STDOUT,
                                      creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            original_host = wait_for(get_health, supervisor, "Server launcher did not start")
            assert original_host["dedicated"] and original_host["bots"] == 0
            try:
                post("players")
            except urllib.error.HTTPError as error:
                assert error.code == 401
            else:
                raise AssertionError("An unauthenticated caller was allowed")
            key = (bundle / "ServerData/admin-key.txt").read_text().strip()
            player_json = Path(original_host["saveProfile"]["directory"]) / "players.json"
            environment = dict(os.environ, BNSM_CONNECTION_MODE="external", BNSM_CONNECTION_HOST="127.0.0.1",
                               BNSM_CONNECTION_PORT=str(directory))
            environment.pop("BNSM_CONTENT_SELECTION", None)
            log = area / "client.log"
            client = subprocess.Popen([str(player), "-batchmode", "-nographics", "-bnsm-probe", "-bnsm-autoconnect",
                                       "-logFile", str(log)], cwd=player.parent, env=environment,
                                      creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                def read_player():
                    if log.is_file() and player_json.is_file() and "scene=Game;" in log.read_text("utf-8-sig", errors="replace"):
                        return next((p for p in json.loads(player_json.read_text("utf-8-sig")) if p["Account"].startswith("bnsm-")), None)
                    return None
                before = wait_for(read_player, client, "Published PC client did not create an account", timeout=65)
            finally:
                if client.poll() is None:
                    client.terminate()
                    client.wait(10)
            uid, account = str(before["Uid"]), before["Account"]
            command("players")
            assert b"205081296" in command("items", "205081296").stdout
            by_name = post("items", "极魔", key=key)["items"]
            assert any(row["id"] == 205081296 for row in by_name), by_name[:4]
            assert not post("give", "missing-account", "205081296", "10", key=key)["ok"]
            assert not post("give", uid, "2147483647", "1", key=key)["ok"]
            assert not post("currency", uid, "gold", "-2147483647", key=key)["ok"]
            command("give", uid, "205081296", "10")
            command("give", account, "109074038", "2")
            command("level", account, "60")
            command("currency", uid, "gold", "+50000")
            command("currency", uid, "gold", "-100")
            command("save")
            receipt_id = str(uuid.uuid4())
            unique = post("give", uid, "205081296", "3", key=key, request_id=receipt_id)
            duplicate = post("give", account, "205081296", "3", key=key, request_id=receipt_id)
            assert unique["ok"] and not unique["replayed"] and duplicate["ok"] and duplicate["replayed"]
            assert not post("give", uid, "205081296", "999", key=key, request_id=receipt_id)["ok"]

            command("status")
            command("restart")
            new_host = get_health()
            assert new_host["processId"] != original_host["processId"]
            assert new_host["directoryPort"] == directory and new_host["bots"] == 0
            assert not post("stop", key=key, expected_process=original_host["processId"])["ok"]
            assert post("give", uid, "205081296", "3", key=key, request_id=receipt_id)["replayed"]
            assert len(post("audit", uid, key=key)["history"]) == 6
            saved = json.loads(player_json.read_text("utf-8-sig"))[0]
            assert saved["Uid"] == before["Uid"] and saved["Level"] == 60 and saved["Exp"] > before["Exp"]
            assert saved["Gold"] == before["Gold"] + 49900
            assert saved["Inventory"]["205081296"] == before["Inventory"].get("205081296", 0) + 13
            equipment = [entry["Sequence"] for entry in saved["EquipmentItems"] if entry["ItemId"] == 109074038]
            assert len(equipment) == len(set(equipment)) == 2
            command("stop")
            assert supervisor.wait(timeout=15) == 0 and get_health() is None
        finally:
            if supervisor.poll() is None:
                health = get_health()
                if health and (bundle / "ServerData/admin-key.txt").exists():
                    try:
                        post("stop", key=(bundle / "ServerData/admin-key.txt").read_text().strip(),
                             expected_process=health["processId"])
                        supervisor.wait(timeout=15)
                    except (OSError, subprocess.TimeoutExpired):
                        pass
                if supervisor.poll() is None:
                    supervisor.terminate()
                    supervisor.wait(timeout=10)
    proof = dict(passed=True, publishedClientLogin=True, unauthorizedDenied=True, exactTarget=True,
                 grantPersists=True, upgradesPersist=True, replayIsIdempotent=True, gracefulRestart=True,
                 gracefulStop=True, evidence=str(area),
                 serverCoreSha256=hashlib.sha256((package / "Server/Bnsm.ServerCore.dll").read_bytes()).hexdigest(),
                 clientAssemblySha256=hashlib.sha256((player.parent/"BnsmLocal_Data/Managed/Assembly-CSharp.dll").read_bytes()).hexdigest())
    (ROOT / "Builds/evidence/dedicated-admin-latest.json").write_text(json.dumps(proof, indent=2), "utf-8")
    print(json.dumps(proof))


if __name__ == "__main__":
    main()
