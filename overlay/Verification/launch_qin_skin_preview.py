"""Launch the Qin Yijue skin in a private Windows preview save."""

import argparse
import hashlib
import json
import os
import subprocess
import time
from pathlib import Path

from launch_chapter53_preview import preview_lease


def main():
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-art", action="store_true")
    parser.add_argument("--build", type=Path, default=root / "WindowsPreview/UnityRebuilt/WindowsBuild-Latest")
    options = parser.parse_args()
    workspace = root / "Verification/qin-skin-preview"
    game = options.build.resolve() / "BnsmLocal.exe"
    fixture = root / "Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll"
    if not game.is_file() or not fixture.is_file():
        raise SystemExit("The Qin skin preview client or server is missing.")
    workspace.mkdir(exist_ok=True)
    endpoint = workspace / "endpoints.json"
    env = {key: value for key, value in os.environ.items() if key.upper() != "BNSM_QIN_SKIN_PREVIEW"}
    with preview_lease(workspace), (workspace / "server.log").open("w", encoding="utf-8") as log:
        endpoint.unlink(missing_ok=True)
        server = subprocess.Popen(["dotnet", str(fixture), "--qin-skin-fixture", str(workspace)], env=env,
                                  stdout=log, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            deadline = time.monotonic() + 40
            while not endpoint.is_file():
                if server.poll() is not None or time.monotonic() >= deadline:
                    raise RuntimeError(f"Preview server failed to start. See {log.name}.")
                time.sleep(.2)
            port = json.loads(endpoint.read_text(encoding="utf-8-sig"))["directoryPort"]
            args = [str(game), f"-bnsm-test-directory-port={port}", "-bnsm-probe", "-bnsm-autoconnect",
                            "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720",
                            "-logFile", str(workspace / "client.log")]
            if options.verify_art:
                output = root / "Verification/qin-layered-art"
                args += ["-bnsm-qin-art-test", f"-bnsm-qin-art-output={output}"]
            subprocess.run(args, cwd=game.parent, env=env, check=True, timeout=120 if options.verify_art else None)
            if options.verify_art:
                result = json.loads((output / "result.json").read_text(encoding="utf-8-sig"))
                data = game.parent / "BnsmLocal_Data"
                inputs = {
                    "clientAssemblySha256": data / "Managed/Assembly-CSharp.dll",
                    "clientAssetBundleSha256": data / "data.unity3d",
                    "serverCoreSha256": fixture.parent / "Bnsm.ServerCore.dll",
                }
                for key, path in inputs.items():
                    with path.open("rb") as stream:
                        result[key] = hashlib.file_digest(stream, "sha256").hexdigest()
                (output / "release-proof.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
                print(json.dumps(result), flush=True)
        finally:
            if server.poll() is None:
                server.terminate()
                server.wait(timeout=10)


if __name__ == "__main__":
    main()
