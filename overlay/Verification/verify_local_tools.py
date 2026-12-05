"""Exercise the staged Windows builds with an isolated assistant workspace."""
import json
import os
from pathlib import Path
import random
import socket
import subprocess
import tempfile
import time
from urllib.request import ProxyHandler, build_opener


ROOT = Path(__file__).resolve().parents[1]
STAGE = ROOT / "Builds/.staging/Windows"
SERVER = STAGE / "LocalServer/WindowsLatest/Bnsm.LocalServer.exe"
CLIENT = STAGE / "UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe"
MOD = ROOT / "Builds/Mods/大佬商店+调试台.zip"
TOOLS_ID = "qingmo.local-tools"


def main():
    evidence = Path(tempfile.mkdtemp(prefix="local-tools-native-", dir=ROOT / "Verification"))
    print(f"Isolated tools verification: {evidence}", flush=True)
    workspace = evidence / "profiles"
    env = {key: value for key, value in os.environ.items() if key != "BNSM_CONTENT_SELECTION"}
    server = [str(SERVER), "--content-root", str(STAGE), "--save-root", str(workspace),
              "--legacy-save-directory", str(evidence / "no-legacy")]

    def manage(action, *arguments):
        data = subprocess.check_output(server + ["--mod-command", action, *arguments],
                                       cwd=STAGE, env=env, timeout=30)
        return json.loads(data)

    def run_client(name, active):
        output = evidence / name
        output.mkdir()
        with socket.socket() as reservation:
            # The host allocates three ephemeral game ports after this probe
            # releases its reservation. Keep the debug listener out of that range.
            for candidate in random.sample(range(22000, 40000), 24):
                try:
                    reservation.bind(("127.0.0.1", candidate))
                    break
                except OSError:
                    continue
            else:
                raise RuntimeError("No isolated debug port is available")
            port = reservation.getsockname()[1]
        http = build_opener(ProxyHandler({}))
        base = f"http://127.0.0.1:{port}"
        with (output / "server.log").open("wb") as log:
            process = subprocess.Popen(server + ["--directory-port", "0", "--login-port", "0",
                                                 "--game-port", "0", "--debug-port", str(port)],
                                       cwd=STAGE, env=env, stdout=log, stderr=subprocess.STDOUT,
                                       creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                deadline = time.monotonic() + 75
                while True:
                    try:
                        with http.open(base + "/health", timeout=3) as response:
                            health = json.load(response)
                        break
                    except OSError:
                        if process.poll() is not None or time.monotonic() >= deadline:
                            raise RuntimeError("Windows host failed to start. See " + log.name)
                        time.sleep(.25)
                selection = json.loads(health["contentSelection"])
                assert any(mod["Id"] == TOOLS_ID for mod in selection["Mods"]) == active
                command = [str(CLIENT), "-bnsm-probe", "-bnsm-autoconnect", "-bnsm-local-tools-test",
                           f"-bnsm-local-tools-output={output}", f"-bnsm-test-directory-port={health['directoryPort']}",
                           f"-bnsm-test-debug-port={port}", "-screen-fullscreen", "0", "-screen-width", "1280",
                           "-screen-height", "720", "-logFile", str(output / "client.log")]
                if active:
                    command.append("-bnsm-local-tools-enabled")
                result = subprocess.run(command, cwd=CLIENT.parent,
                                        env=dict(env, BNSM_CONTENT_SELECTION=health["contentSelection"]), timeout=300)
                proof = json.loads((output / "local-tools-ui.json").read_text("utf-8-sig"))
                proof.update(clientAssemblySha256=__import__('hashlib').sha256((CLIENT.parent/'BnsmLocal_Data/Managed/Assembly-CSharp.dll').read_bytes()).hexdigest(), evidence=str(output), productionSaveUsed=False)
                (ROOT/'Verification'/('item-sources-'+name+'-latest.json')).write_text(json.dumps(proof,ensure_ascii=False,indent=2),'utf-8')
                assert result.returncode == 0 and proof["passed"] and proof["errors"] == 0, proof
                with http.open(base + "/debug/state", timeout=6) as response:
                    assert json.load(response)["ok"] == active
                print(name, proof["checks"], flush=True)
            finally:
                process.terminate()
                process.wait(timeout=12)

    assert manage("list")["mods"] == []
    run_client("public", False)
    manage("import", "--mod-file", str(MOD))
    assert not manage("list")["mods"][0]["enabled"]
    manage("enable", "--mod-id", TOOLS_ID)
    run_client("enabled", True)
    manage("disable", "--mod-id", TOOLS_ID)
    run_client("disabled", False)
    cases={name:json.loads((ROOT/'Verification'/('item-sources-'+name+'-latest.json')).read_text('utf-8')) for name in ('public','enabled','disabled')}
    proof=dict(passed=all(case['passed'] for case in cases.values()),cases=cases,clientAssemblySha256=cases['enabled']['clientAssemblySha256'],
               serverCoreSha256=__import__('hashlib').sha256((SERVER.parent/'Bnsm.ServerCore.dll').read_bytes()).hexdigest(),
               modSha256=__import__('hashlib').sha256(MOD.read_bytes()).hexdigest(),productionSaveUsed=False,mobileDeviceVerified=False,evidence=str(evidence))
    (ROOT/'Verification/item-sources-native-latest.json').write_text(json.dumps(proof,ensure_ascii=False,indent=2),'utf-8')
    print("PASS disposable workspace: public, imported and enabled, disabled", flush=True)


if __name__ == "__main__":
    main()
