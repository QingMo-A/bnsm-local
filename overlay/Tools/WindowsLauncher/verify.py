"""Verify a published launcher against an isolated copy of the packaged game."""

import argparse
import base64
from functools import partial
import hashlib
import http.server
import json
import os
from pathlib import Path
import re
import socket
import subprocess
from threading import Thread
import zipfile


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("game", "launcher", "feed", "content-feed", "older-mod", "proof"):
        parser.add_argument(f"--{name}", required=True, type=Path)
    args = parser.parse_args()
    game, exe, feed = args.game.resolve(), args.launcher.resolve(), args.feed.resolve()
    proof = args.proof.resolve()
    proof.mkdir(parents=True, exist_ok=False)
    env = dict(os.environ, BNSM_SAVE_ROOT=str(proof / "saves"))
    config_path = game / "LauncherConfig.json"
    config = read_json(config_path)
    workspace = game / "LocalWorkspace.json"
    original = workspace.read_bytes()
    active = read_json(workspace)
    base = {component: (game / active[f"{component}Path"]).parent for component in ("client", "server")}
    portrait = Path("BnsmLocal_Data/StreamingAssets/PortraitLayouts.json")
    portrait_original = b'{"layouts":[]}'
    assert not (base["client"] / portrait).exists()
    (base["client"] / portrait).write_bytes(portrait_original)
    catalog = (feed / "catalog.json").read_bytes()
    manifest = json.loads(base64.b64decode(json.loads(catalog)["manifest"]))
    changed = {}
    unchanged = 0
    for entry in manifest["program"]["files"]:
        component, path = entry["path"].split("/", 1)
        obj = entry["object"]
        old = base[component] / path
        if old.is_file() and old.stat().st_size == obj["size"] and digest(old) == obj["sha256"]:
            unchanged += 1
        else:
            changed[f"{obj['sha256']}.gz"] = obj["transfer_size"]
    assert len(changed) > 1 and unchanged > 0
    bad_object = next(reversed(changed))
    tampered = json.loads(catalog)
    signature = tampered["signature"]
    tampered["signature"] = ("0" if signature[0] != "0" else "1") + signature[1:]
    requests = []
    fault = "signature"

    class Handler(http.server.SimpleHTTPRequestHandler):
        def log_message(self, *unused):
            pass

        def do_GET(self):
            requests.append(self.path)
            if self.path == "/catalog.json" and fault == "signature":
                data = json.dumps(tampered).encode()
            elif self.path == f"/objects/{bad_object}" and fault == "data":
                data = b"corrupt object"
            else:
                super().do_GET()
                return
            self.send_response(200)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

    def run(label, *command, passed=True, timeout=95):
        result = subprocess.run(
            command, cwd=game, env=env, capture_output=True, timeout=timeout
        )
        (proof / f"{label}.log").write_bytes(result.stdout + b"\n" + result.stderr)
        assert (result.returncode == 0) == passed, (label, result.returncode, result.stderr)
        if command[-1] == "--headless":
            return ""
        return result.stdout.decode("utf-8-sig")

    def cli(label, *command, **options):
        return run(label, exe, "--root", game, *command, **options)

    def source(location):
        config_path.write_text(json.dumps(dict(config, feed=str(location))), encoding="utf-8")

    local_server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=feed))
    with local_server:
        thread = Thread(target=local_server.serve_forever, daemon=True)
        thread.start()
        local_feed = f"http://127.0.0.1:{local_server.server_address[1]}"
        try:
            source(local_feed)
            cli("bad-signature", "check", passed=False)
            assert requests == ["/catalog.json"]
            assert workspace.read_bytes() == original
            fault = "data"
            before = json.loads(cli("program-before", "check"))
            assert before["program_files"] == len(changed)
            assert before["program_bytes"] == sum(changed.values())
            cli("program-interrupted", "update", passed=False)
            assert workspace.read_bytes() == original
            fault = None
            started_retry = len(requests)
            retry = json.loads(cli("program-retried", "update"))
            retry_requests = requests[started_retry:]
            assert retry_requests == ["/catalog.json", f"/objects/{bad_object}"]
            assert retry["downloadedBytes"] == changed[bad_object]
            after = json.loads(cli("program-after", "check"))
            assert after["program_bytes"] == 0 and not after["program_update"]
            assert json.loads(cli("program-repeat", "update"))["downloadedBytes"] == 0
            activated = workspace.read_bytes()
            active = read_json(workspace)
            updated = {k: (game / active[f"{k}Path"]).parent for k in base}
            for entry in manifest["program"]["files"]:
                component, path = entry["path"].split("/", 1)
                assert digest(updated[component] / path) == entry["object"]["sha256"]
            assert (updated["client"] / portrait).read_bytes() == portrait_original
            item, = manifest["contents"]
            content_start = len(requests)
            content = json.loads(cli("content-install", "content", item["id"]))
            assert content["downloadedBytes"] == item["object"]["size"]
            assert requests[content_start:] == [
                "/catalog.json", f"/objects/{item['object']['sha256']}.raw"
            ]
            installed, = json.loads(cli("content-installed", "check"))["contents"]
            assert installed["installed"] == item["version"] and not installed["enabled"]
            assert workspace.read_bytes() == activated
        finally:
            local_server.shutdown()
            thread.join()

    with zipfile.ZipFile(args.older_mod) as archive:
        older = json.loads(archive.read("manifest.json").decode("utf-8-sig"))
    server = game / active["serverPath"]
    mod = (server, "--save-root", env["BNSM_SAVE_ROOT"], "--mod-command")
    run("older-content", *mod, "import", "--mod-file", args.older_mod.resolve())
    run("enable-older-content", *mod, "enable", "--mod-id", older["Id"])
    source(args.content_feed.resolve())
    status = json.loads(cli("content-upgrade-before", "check"))
    entry, = status["contents"]
    assert status["program"] is None and entry["enabled"] and entry["available"]
    assert entry["installed"] == older["Version"] < entry["version"]
    upgraded = json.loads(cli("content-upgrade", "content", older["Id"]))
    upgraded_status, = json.loads(cli("content-upgrade-after", "check"))["contents"]
    assert upgraded_status["installed"] == entry["version"] and upgraded_status["enabled"]
    assert workspace.read_bytes() == activated
    run("disable-upgraded-content", *mod, "disable", "--mod-id", older["Id"])

    for port in (10101, 10102, 10103, 58601):
        with socket.socket() as probe:
            probe.settimeout(0.25)
            assert probe.connect_ex(("127.0.0.1", port)) != 0, f"Loopback port {port} is occupied"
    source(local_feed)
    cli("offline-check", "check", passed=False)
    cli("offline-startup", "play", "--headless", timeout=140)
    timeline = (game / "evidence/client-probe-headless/timeline.txt").read_text(encoding="utf-8-sig")
    errors = [int(n) for n in re.findall(r"errors=(\d+)", timeline)]
    assert "seconds=60; scene=Game;" in timeline and errors and max(errors) == 0
    (proof / "game-timeline.txt").write_text(timeline, encoding="utf-8")
    config_path.write_text(json.dumps(config), encoding="utf-8")
    report = {
        "programDeltaBytes": before["program_bytes"],
        "programChangedFiles": len(changed),
        "programUnchangedFiles": unchanged,
        "programRetryBytes": retry["downloadedBytes"],
        "programFailedUpdatePreservedWorkspace": True,
        "tamperedCatalogRejected": True,
        "portraitLayoutPreserved": True,
        "contentFirstInstallBytes": content["downloadedBytes"],
        "contentUpgradeBytes": upgraded["downloadedBytes"],
        "contentVersionBefore": older["Version"],
        "contentVersionAfter": upgraded_status["installed"],
        "contentEnableStatePreserved": True,
        "offlineStartupReachedGameSeconds": 60,
        "gameErrors": max(errors),
    }
    (proof / "results.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
