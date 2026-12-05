"""Exercise the released Windows launcher with an isolated game and player profile."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import socket
import subprocess
import time
import urllib.request
import zipfile


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("base", "launcher", "full", "delta", "mod", "fixture"):
        parser.add_argument(f"--{field}", type=Path, required=True)
    args = parser.parse_args()
    fixture = args.fixture.resolve()
    fixture.mkdir(parents=True, exist_ok=False)
    shell = fixture / "launcher"
    shell.mkdir()
    with zipfile.ZipFile(args.launcher) as archive:
        assert archive.testzip() is None
        archive.extractall(shell)
    exe = shell / "BnsmLauncher.exe"
    save = fixture / "saves"
    settings = fixture / "connection.json"
    env = dict(os.environ, BNSM_SAVE_ROOT=str(save), BNSM_CONNECTION_FILE=str(settings))

    def run(label, *command, success=True, timeout=120):
        result = subprocess.run(
            [exe, *command], cwd=shell, env=env, capture_output=True, timeout=timeout
        )
        (fixture / f"{label}.log").write_bytes(result.stdout + b"\n" + result.stderr)
        assert (result.returncode == 0) == success, (label, result.stderr, result.returncode)
        return json.loads(result.stdout) if result.stdout else None

    pending = run("inspect-base", "inspect", args.base.resolve())
    assert pending["kind"] == "完整安装" and pending["issue"] is None
    run("install-base", "apply", args.base.resolve())
    game = shell / "Game"
    workspace = game / "LocalWorkspace.json"
    original = workspace.read_bytes()
    delta = run("inspect-skipped-revision", "inspect", args.delta.resolve())
    assert delta["issue"] and delta["needed_files"] == 4
    run("reject-skipped-revision", "apply", args.delta.resolve(), success=False)
    assert workspace.read_bytes() == original
    run("reject-installed-base", "apply", args.base.resolve(), success=False)

    spec = run("inspect-bundled", "inspect", args.launcher.resolve())
    assert spec["kind"] == "差量补丁" and spec["issue"] is None
    bad_zip = fixture / "bad.zip"
    with zipfile.ZipFile(args.launcher) as good, zipfile.ZipFile(bad_zip, "w") as bad:
        for entry in good.infolist():
            if not entry.filename.startswith("LauncherFeed/"):
                continue
            data = good.read(entry)
            if entry.filename.endswith(".gz"):
                data = b"invalid object"
            bad.writestr(entry.filename, data)
    run("reject-bad-object", "apply", bad_zip, success=False)
    assert workspace.read_bytes() == original
    updated = run("install-bundled", "apply", args.launcher.resolve())
    assert updated["downloadedBytes"] == spec["needed_bytes"]
    active = read(workspace)
    assert active["launcherRevision"] == 2
    core = (game / active["serverPath"]).with_name("Bnsm.ServerCore.dll")
    correct = digest(core)
    core.unlink()
    # Drop the cached object too, so the repair must actually read from the full ZIP.
    (shell / f".bnsm-launcher/objects/{correct}.gz").unlink()
    repair = run("inspect-full-repair", "inspect", args.full.resolve())
    assert repair["kind"] == "全量更新" and repair["issue"] is None and repair["needed_files"] == 1
    fetched = run("apply-full-repair", "apply", args.full.resolve())
    assert fetched["downloadedBytes"] == repair["needed_bytes"]
    selected = read(workspace)
    server = game / selected["serverPath"]
    assert digest(server.with_name("Bnsm.ServerCore.dll")) == correct
    assert not run("current", "check")["program_update"]
    assert not run("empty-mods", "mods")
    mod, = run("import-mod", "import-mod", args.mod.resolve())
    assert not mod["enabled"]
    enabled, = run("enable-mod", "mod", mod["id"], "enable")
    assert enabled["enabled"]
    disabled, = run("disable-mod", "mod", mod["id"], "disable")
    assert not disabled["enabled"]
    run("bots-offline", "bots", success=False)
    settings.write_text(json.dumps({"useLocal": False, "host": "localhost", "directoryPort": 20343}), encoding="utf-8")
    run("bots-external", "bots", success=False)
    settings.unlink()

    for port in (10101, 10102, 10103, 58601):
        with socket.socket() as probe:
            probe.settimeout(0.25)
            assert probe.connect_ex(("127.0.0.1", port)) != 0, f"Port occupied: {port}"
    directory = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with (fixture / "headless.log").open("wb") as log:
        child = subprocess.Popen(
            [exe, "play", "--headless"], cwd=shell, env=env, stdout=log, stderr=subprocess.STDOUT
        )
        try:
            deadline = time.monotonic() + 30
            while True:
                assert child.poll() is None and time.monotonic() < deadline, "Local host did not start"
                try:
                    with directory.open("http://127.0.0.1:58601/health", timeout=1) as response:
                        if json.load(response).get("status") == "ready":
                            break
                except OSError:
                    time.sleep(0.25)
            bots = run("list-bots", "bots")
            added = run("generate-bots", "generate-bots", "4", "regular")
            assert len(added) == len(bots) + 4
            uid = str(added[-1]["uid"])
            configured = run("configure-bot", "configure-bot", uid, "expert", "sustain")
            changed = next(row for row in configured if str(row["uid"]) == uid)
            assert changed["style"] == "sustain" and changed["strength"] == "expert"
            archive = fixture / "logs.zip"
            report = run("export-logs", "export-logs", archive)
            with zipfile.ZipFile(archive) as exported:
                assert exported.testzip() is None
                assert report["files"] == len(exported.namelist()) > 0
                assert all("logs" not in name and name.endswith(".log") for name in exported.namelist())
            assert child.wait(timeout=125) == 0
        finally:
            if child.poll() is None:
                child.wait(timeout=135)
    timeline = game / "evidence/client-probe-headless/timeline.txt"
    assert "seconds=60; scene=Game;" in timeline.read_text(encoding="utf-8-sig")
    result = {
        "gameBaseInstall": True,
        "skippedDeltaRejected": True,
        "corruptUpdateRejected": True,
        "deltaBytesFromBase": updated["downloadedBytes"],
        "fullArchiveRepairBytes": fetched["downloadedBytes"],
        "fullArchiveRepairFiles": repair["needed_files"],
        "modImportEnableDisable": True,
        "localBotsGenerated": len(added) - len(bots),
        "localBotConfiguration": True,
        "externalModeRejectsLocalBotChanges": True,
        "logsExported": report["files"],
        "headlessPlayed": True,
        "archiveSha256": digest(args.launcher),
        "fullArchiveSha256": digest(args.full),
        "privateSaveUsed": False,
    }
    (fixture / "results.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
