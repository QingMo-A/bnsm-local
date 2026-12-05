"""Check the native Hong workstation with an isolated legacy save and full bag."""
import hashlib
import json
from pathlib import Path
import subprocess
import time
from tempfile import mkdtemp

ROOT = Path(__file__).resolve().parents[1]
VERIFICATION = ROOT / "Verification"
BUILD = ROOT / "Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest"
FIXTURE = VERIFICATION / "BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll"
FOLDER = Path(mkdtemp(prefix="hong-forge-", dir=VERIFICATION))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


with (FOLDER / "fixture.log").open("wb") as log:
    server = subprocess.Popen(["dotnet", str(FIXTURE), "--hong-forge-fixture", str(FOLDER)],
                              cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
    client = None
    try:
        expiry = time.monotonic() + 40
        while not (FOLDER / "endpoints.json").exists():
            if server.poll() is not None or time.monotonic() > expiry:
                raise RuntimeError(f"Forge fixture did not start. See {FOLDER}")
            time.sleep(.2)
        setup = json.loads((FOLDER / "endpoints.json").read_text())
        client = subprocess.Popen([str(BUILD / "BnsmLocal.exe"), "-bnsm-probe", "-bnsm-autoconnect",
                                   "-bnsm-hong-forge-test", f"-bnsm-test-directory-port={setup['directoryPort']}",
                                   f"-bnsm-hong-forge-output={FOLDER}", "-screen-fullscreen", "0",
                                   "-screen-width", "1600", "-screen-height", "900", "-logFile", str(FOLDER / "client.log")],
                                  cwd=BUILD, creationflags=subprocess.CREATE_NO_WINDOW)
        client.wait(timeout=155)
        proof_path = FOLDER / "hong-forge.json"
        if not proof_path.is_file():
            raise RuntimeError(f"Native test did not finish. See {FOLDER}")
        proof = json.loads(proof_path.read_text())
        current = json.loads((FOLDER / "saves/players.json").read_text())[0]
        gear = {item["Sequence"]: item["ItemId"] for item in current["EquipmentItems"]}
        proof["savedThreeForgedInstances"] = all(
            gear.get(serial) == 1900044000 + i * 100 for i, serial in enumerate(setup["blanks"]))
        proof["savedWornInstanceUnchanged"] = gear.get(setup["worn"]) == 1900044200
        proof["savedSameItemCount"] = len(gear) == 202
        proof["passed"] &= client.returncode == 0 and all(proof[key] for key in
            ("savedThreeForgedInstances", "savedWornInstanceUnchanged", "savedSameItemCount"))
        proof.update(evidence=str(FOLDER),
                     clientAssemblySha256=digest(BUILD / "BnsmLocal_Data/Managed/Assembly-CSharp.dll"),
                     serverCoreSha256=digest(FIXTURE.parent / "Bnsm.ServerCore.dll"))
        (VERIFICATION / "hong-forge-latest.json").write_text(json.dumps(proof, indent=2))
        print(json.dumps(proof), flush=True)
        raise SystemExit(0 if proof["passed"] else 1)
    finally:
        for process in (client, server):
            if process is not None and process.poll() is None:
                process.terminate()
                process.wait(timeout=10)
