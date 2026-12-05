"""Archive the native iOS assistant and verify the unsigned device package."""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import subprocess
import sys
import zipfile


def run(*args):
    subprocess.run([str(arg) for arg in args], check=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--group", default="group.local.bnsm.shared")
    args = parser.parse_args()
    if sys.platform != "darwin":
        parser.error("Xcode on macOS is required for the iPhone archive.")
    project = Path(__file__).resolve().parent
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    archive = output / "BnsmAssistant.xcarchive"
    run("xcodebuild", "-project", project / "BnsmAssistant.xcodeproj", "-scheme", "BnsmAssistant",
        "-configuration", "Release", "-destination", "generic/platform=iOS", "-archivePath", archive,
        "archive", "CODE_SIGNING_ALLOWED=NO", "CODE_SIGNING_REQUIRED=NO", "CODE_SIGN_IDENTITY=",
        "BNSM_APP_GROUP=" + args.group)
    app = archive / "Products/Applications/BnsmAssistant.app"
    info = plistlib.loads((app / "Info.plist").read_bytes())
    assert info["CFBundleIdentifier"] == "local.bnsm.iosassistant"
    assert info["BnsmAssistantAppGroup"] == args.group
    assert "iPhoneOS" in info["CFBundleSupportedPlatforms"]
    executable = app / info["CFBundleExecutable"]
    run("xcrun", "lipo", executable, "-verify_arch", "arm64")
    stage = output / "Unsigned/Payload"
    stage.mkdir(parents=True)
    run("ditto", app, stage / app.name)
    ipa = output / "BnsmAssistant-iOS-unsigned.ipa"
    run("ditto", "-c", "-k", "--norsrc", "--keepParent", stage, ipa)
    with zipfile.ZipFile(ipa) as package:
        prefix = f"Payload/{app.name}/"
        files = package.namelist()
        assert package.testzip() is None
        assert prefix + info["CFBundleExecutable"] in files and prefix + "Assets.car" in files
        assert all("UnityFramework" not in path and "/embedded-server.zip" not in path for path in files)
    with ipa.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    proof = dict(nativeCompiled=True, signed=False, deviceVerified=False, architecture="arm64",
                 appGroup=args.group, bundleId=info["CFBundleIdentifier"],
                 version=info["CFBundleShortVersionString"], build=info["CFBundleVersion"],
                 bytes=ipa.stat().st_size, sha256=digest)
    (output / "assistant-package-report.json").write_text(json.dumps(proof, indent=2), encoding="utf-8")
    print(json.dumps(proof, indent=2))


if __name__ == "__main__":
    main()
