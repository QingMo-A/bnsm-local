"""Exercise external login compatibility against both shipping cores."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import subprocess

VERIFY = Path(__file__).resolve().parent
ROOT = VERIFY.parent


def verify(platform, project, core):
    binaries = VERIFY / project / "bin/Release/net10.0"
    process = subprocess.run(["dotnet", str(binaries / "Bnsm.LocalServer.dll"), "--content-handshake-test"],
                             cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=75)
    logfile = VERIFY / f"mod-handshake-{platform}.log"
    logfile.write_bytes(process.stdout)
    proof = re.search(rb"MOD_HANDSHAKE_PASSED (\d+)", process.stdout)
    if process.returncode or not proof:
        raise RuntimeError(f"{platform} login regression failed. See {logfile}")
    return platform, {"checks": int(proof[1]), "coreSha256": hashlib.sha256((binaries/core).read_bytes()).hexdigest()}


if __name__ == "__main__":
    with ThreadPoolExecutor(2) as pool:
        pending = [
            pool.submit(verify, "windows", "BotWorldTests", "Bnsm.ServerCore.dll"),
            pool.submit(verify, "android", "EmbeddedServerTests", "Bnsm.EmbeddedServer.dll"),
        ]
        result = dict(job.result() for job in pending)
    assert result["windows"]["checks"] == result["android"]["checks"] >= 25
    result["passed"] = True
    (VERIFY / "content-handshake-latest.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result))
