"""Bind story and treasure regressions to the current Windows and portable cores."""
import argparse
import hashlib
import json
import os
import re
import subprocess
from pathlib import Path

root = Path(__file__).resolve().parents[1]
verification = root / "Verification"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--windows-fixture", type=Path, default=verification / "BotWorldTests/bin/Release/net10.0")
options = parser.parse_args()
results = {}
story_checks, hong_checks, maknae_checks = set(), set(), set()
for platform, project, core in (
    ("windows", "BotWorldTests", "Bnsm.ServerCore.dll"),
    ("android", "EmbeddedServerTests", "Bnsm.EmbeddedServer.dll"),
):
    binaries = options.windows_fixture.resolve() if platform == "windows" else verification / project / "bin/Release/net10.0"
    for case, args, marker in (
        ("legacy", ["--story-test", "--legacy-hong"], "STORY_CHAPTERS_PASSED"),
        ("story", ["--story-test"], "HONG_CONTENT_PACK_PASSED"),
        ("maknae", ["--story-test"], "MAKNAE_PREVIEW_PASSED"),
        ("gacha", ["--gacha-test"], "PASS: 96 mixed gacha"),
    ):
        env = os.environ.copy()
        for key in ("BNSM_MAKNAE_ACT_ONE_PREVIEW", "BNSM_CHAPTER53_PREVIEW", "BNSM_STORY_PREVIEW_FOCUS"):
            env.pop(key, None)
        if case in ("legacy", "story"):
            env["BNSM_MAKNAE_ACT_ONE_PREVIEW"] = "0"
        if case == "legacy":
            env["BNSM_CHAPTER53_PREVIEW"] = "0"
        process = subprocess.run(
            ["dotnet", str(binaries / "Bnsm.LocalServer.dll"), *args],
            cwd=root, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=120,
        )
        log = verification / f"story-{platform}-{case}.log"
        log.write_bytes(process.stdout)
        if process.returncode or marker.encode() not in process.stdout:
            raise RuntimeError(f"{platform} {case} regression failed. See {log}")
        if case != "gacha":
            count = int(re.search(re.escape(marker.encode()) + rb" (\d+)", process.stdout)[1])
            if case == "legacy":
                assert count >= 86
                story_checks.add(count)
            elif case == "maknae":
                assert count >= 40
                maknae_checks.add(count)
            else:
                assert count >= 33
                hong_checks.add(count)
            print(f"{platform}: {count} {case} story checks passed", flush=True)
    results[platform] = hashlib.sha256((binaries / core).read_bytes()).hexdigest()
    print(f"{platform}: 96 gacha checks passed", flush=True)

assert len(story_checks) == len(hong_checks) == len(maknae_checks) == 1
(verification / "story-protocol-latest.json").write_text(
    json.dumps({"passed": True, "storyChecks": story_checks.pop(), "hongPackChecks": hong_checks.pop(),
                "maknaePublicChecks": maknae_checks.pop(), "gachaChecks": 96, "coreSha256": results}, indent=2), encoding="utf-8",
)
