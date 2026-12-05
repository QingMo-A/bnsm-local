"""Exercise the actual Windows settings dialog and its external-launch path."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
import urllib.request
from tempfile import mkdtemp


ROOT = Path(__file__).resolve().parents[1]
STAGE = ROOT / "Builds/.staging/Windows"
EVIDENCE = Path(mkdtemp(prefix="server-connection-", dir=ROOT / "Verification"))
HOST = STAGE / "LocalServer/WindowsLatest/Bnsm.LocalServer.exe"
PLAYER = STAGE / "UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe"
POWERSHELL = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"


def choose_external(port: int) -> Path:
    script = EVIDENCE / "dialog.ps1"
    script.write_text(r"""
param([string]$Package,[string]$Selected,[int]$ExternalPort)
$ErrorActionPreference='Stop'
. (Join-Path $Package 'ServerConnection.ps1')
Add-Type -AssemblyName System.Windows.Forms
$timer=New-Object Windows.Forms.Timer
$timer.Interval=100
$result=@{}
$timer.Add_Tick({
    $form=[Windows.Forms.Application]::OpenForms | Where-Object { $_.Text -like '*服务器设置' } | Select-Object -First 1
    if (-not $form) { return }
    $timer.Stop()
    try {
        $check=$form.Controls | Where-Object { $_ -is [Windows.Forms.CheckBox] }
        $fields=@($form.Controls | Where-Object { $_ -is [Windows.Forms.TextBox] })
        $save=$form.AcceptButton
        if (-not $check.Checked -or $fields[0].Enabled -or $fields[1].Enabled) { throw 'Default mode is not local' }
        $check.Checked=$false
        if (-not $fields[0].Enabled -or -not $fields[1].Enabled) { throw 'External fields did not enable' }
        $fields[0].Text='https://localhost/test'
        $fields[1].Text='10101'
        $save.PerformClick()
        if ((Test-Path -LiteralPath $Selected) -or $form.DialogResult -ne 'None') { throw 'Invalid host was saved' }
        $fields[0].Text='localhost'
        $fields[1].Text='65536'
        $save.PerformClick()
        if ((Test-Path -LiteralPath $Selected) -or $form.DialogResult -ne 'None') { throw 'Invalid port was saved' }
        $fields[1].Text=[string]$ExternalPort
        $save.PerformClick()
        $result.passed=$form.DialogResult -eq 'OK'
        if (-not $result.passed) { throw 'Valid endpoint was not saved' }
    } catch { $result.error=$_.Exception.Message; $form.Close() }
})
$timer.Start()
$saved=Show-BnsmConnectionSettings $Selected
$timer.Dispose()
if (-not $saved -or -not $result.passed) { throw $result.error }
$actual=Read-BnsmConnection $Selected
if ($actual.useLocal -or $actual.host -ne 'localhost' -or $actual.directoryPort -ne $ExternalPort) { throw 'Saved endpoint differs' }
""", encoding="utf-8-sig")
    path = EVIDENCE / "connection.json"
    subprocess.run(
        [str(POWERSHELL), "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File",
         str(script), str(STAGE), str(path), str(port)],
        check=True, timeout=25, cwd=STAGE, creationflags=subprocess.CREATE_NO_WINDOW)
    return path


def main() -> None:
    with socket.socket() as reserved:
        reserved.bind(("127.0.0.1", 0))
        debug_port = reserved.getsockname()[1]
    remote = EVIDENCE / "remote-saves"
    local = EVIDENCE / "unused-local-saves"
    mod_config = EVIDENCE / "server-mods.json"
    profile = {"Version": 1, "Mods": [{"Id": "test.hong-boost", "Version": 1,
        "Requires": "qingmo.hong", "RequiresVersion": 1, "Patches": [
            {"CardId": 1900040001, "FirstSkillDamagePercent": 125}]}]}
    mod_config.write_text(json.dumps(profile), encoding="utf-8")
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with (EVIDENCE / "remote-host.log").open("wb") as log:
        command = [str(HOST), "--content-root", str(STAGE), "--save-directory", str(remote),
                   "--save-root", str(remote), "--directory-port", "0", "--login-port", "0",
                   "--game-port", "0", "--debug-port", str(debug_port), "--external", "--mod-config", str(mod_config)]
        host = subprocess.Popen(command, cwd=STAGE, stdout=log, stderr=subprocess.STDOUT,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for _ in range(100):
                if host.poll() is not None:
                    raise RuntimeError(f"Fixture server exited. See {EVIDENCE}")
                try:
                    with opener.open(f"http://127.0.0.1:{debug_port}/health", timeout=2) as response:
                        health = json.load(response)
                    if health["status"] == "ready":
                        break
                except OSError:
                    time.sleep(.2)
            else:
                raise RuntimeError("Fixture server was not ready")
            assert health["directoryPort"] != 10101
            path = choose_external(health["directoryPort"])
            mismatch_log = EVIDENCE / "mod-mismatch-client.log"
            environment = dict(os.environ, BNSM_CONNECTION_MODE="external", BNSM_CONNECTION_HOST="localhost",
                               BNSM_CONNECTION_PORT=str(health["directoryPort"]))
            environment.pop("BNSM_CONTENT_SELECTION", None)
            denied = subprocess.Popen([str(PLAYER), "-batchmode", "-nographics", "-bnsm-probe", "-bnsm-autoconnect",
                                       "-logFile", str(mismatch_log)], cwd=PLAYER.parent, env=environment,
                                      creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                until = time.monotonic()+50
                while time.monotonic()<until and denied.poll() is None:
                    if mismatch_log.exists() and "缺少：test.hong-boost" in mismatch_log.read_text(encoding="utf-8",errors="replace"):
                        break
                    time.sleep(.25)
                else:
                    raise RuntimeError(f"Native denial message was not received. See {mismatch_log}")
                assert not (remote/"players.json").exists() or not any(
                    row["Account"].startswith("bnsm-") for row in json.loads((remote/"players.json").read_text("utf-8-sig")))
            finally:
                if denied.poll() is None:
                    denied.terminate()
                    denied.wait(timeout=8)
            # The launcher reads its selected profile while the remote host retains its own copy.
            local.mkdir()
            shutil.copyfile(mod_config, local/"mods.json")
            with (EVIDENCE / "remote-launcher.log").open("wb") as launch_log:
                subprocess.run(
                    [str(POWERSHELL), "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                     str(STAGE / "Start-RecoveryGame.ps1"), "-HeadlessTest", "-SaveRoot", str(local),
                     "-ConnectionFile", str(path)],
                    check=True, cwd=STAGE, stdout=launch_log, stderr=subprocess.STDOUT, timeout=125,
                    creationflags=subprocess.CREATE_NO_WINDOW)
            timeline = (STAGE / "evidence/client-probe-headless/timeline.txt").read_text(encoding="utf-8-sig")
            assert "seconds=60; scene=Game;" in timeline
            assert "errors=0" in timeline and {p.name for p in local.iterdir()}=={"mods.json"}
            assert host.poll() is None
            players = json.loads((remote / "players.json").read_text(encoding="utf-8-sig"))
            assert any(p["Account"].startswith("bnsm-") for p in players)
            assert all(p["Account"] != "local-player" for p in players)
            result = {
                "passed": True, "nativeDialogValidated": True, "externalDomainLogin": True,
                "mismatchedModsRejected": True, "matchingModsEnteredGame": True,
                "localSaveOpened": False, "directoryPort": health["directoryPort"],
                "clientAssemblySha256": hashlib.sha256(
                    (STAGE / "UnityRebuilt/WindowsBuild-Latest/BnsmLocal_Data/Managed/Assembly-CSharp.dll").read_bytes()
                ).hexdigest(), "evidence": str(EVIDENCE),
            }
            (ROOT / "Verification/server-connection-latest.json").write_text(
                json.dumps(result, indent=2), encoding="utf-8")
            print(json.dumps(result), flush=True)
        finally:
            if host.poll() is None:
                host.terminate()
                host.wait(timeout=8)


if __name__ == "__main__":
    main()
