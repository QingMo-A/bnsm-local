#!/usr/bin/env python3
"""Compile the exported real-device Xcode project on macOS. No account or upload is implicit."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys


def run(args):
    subprocess.run([str(x) for x in args], check=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--project', type=Path, default=Path(__file__).resolve().parent / 'Xcode')
    parser.add_argument('--output', type=Path, default=Path(__file__).resolve().parent / 'Output')
    parser.add_argument('--team', default=os.environ.get('BNSM_TEAM_ID'))
    parser.add_argument('--method', choices=['debugging', 'release-testing'], default='debugging')
    args = parser.parse_args()
    if sys.platform != 'darwin' or not shutil.which('xcodebuild'):
        parser.exit(2, 'Requires macOS with full Xcode selected by xcode-select. This script cannot compile an IPA on Windows.\n')
    project, output = args.project.resolve(), args.output.resolve()
    if not (project / 'Unity-iPhone.xcodeproj/project.pbxproj').is_file():
        parser.error('Missing full Unity Xcode export')
    output.mkdir(parents=True, exist_ok=True)
    archive = output / 'BnsmLocal.xcarchive'
    command = ['xcodebuild', '-project', project / 'Unity-iPhone.xcodeproj', '-scheme', 'Unity-iPhone',
               '-configuration', 'Release', '-destination', 'generic/platform=iOS', '-archivePath', archive, 'archive']
    if args.team:
        # Uses the user's configured Xcode account. Never sends credentials to the project or uploads an app.
        command += ['-allowProvisioningUpdates', 'CODE_SIGN_STYLE=Automatic', 'DEVELOPMENT_TEAM=' + args.team]
    else:
        command += ['CODE_SIGNING_ALLOWED=NO', 'CODE_SIGNING_REQUIRED=NO', 'CODE_SIGN_IDENTITY=']
    run(command)
    apps = list((archive / 'Products/Applications').glob('*.app'))
    if len(apps) != 1:
        raise RuntimeError('Expected exactly one compiled application')
    app = apps[0]
    info = plistlib.loads((app / 'Info.plist').read_bytes())
    executable = app / info['CFBundleExecutable']
    run(['xcrun', 'lipo', executable, '-verify_arch', 'arm64'])
    if args.team:
        options = output / 'ExportOptions.plist'
        options.write_bytes(plistlib.dumps(dict(method=args.method, signingStyle='automatic',
                                               teamID=args.team, destination='export', stripSwiftSymbols=True)))
        signed = output / 'Signed'
        run(['xcodebuild', '-exportArchive', '-archivePath', archive, '-exportPath', signed,
             '-exportOptionsPlist', options, '-allowProvisioningUpdates'])
        packages = list(signed.glob('*.ipa'))
        if len(packages) != 1:
            raise RuntimeError('Expected exactly one signed IPA')
        ipa = packages[0]
    else:
        payload = output / 'Unsigned/Payload'
        if payload.exists():
            raise RuntimeError('Unsigned staging already exists; use a fresh --output directory')
        payload.mkdir(parents=True)
        run(['ditto', app, payload / app.name])
        ipa = output / 'BnsmLocal-iOS-unsigned.ipa'
        # Only a genuinely compiled .app reaches this packaging step.
        run(['ditto', '-c', '-k', '--norsrc', '--keepParent', payload, ipa])
    digest = hashlib.sha256()
    with ipa.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    report = dict(nativeCompiled=True, signed=bool(args.team), deviceVerified=False,
                  package=str(ipa), bytes=ipa.stat().st_size,
                  sha256=digest.hexdigest())
    (output / 'package-report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2))
    if not args.team:
        print('Compiled unsigned IPA: must be signed for the intended device before installation.')


if __name__ == '__main__':
    main()
