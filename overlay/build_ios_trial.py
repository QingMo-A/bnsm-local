"""Prepare the shared core, export a real iOS Xcode project, verify and package it."""
from pathlib import Path
import argparse
import os
import subprocess
import sys

ROOT=Path(__file__).resolve().parent


def run(command, log=None):
    flags=subprocess.CREATE_NO_WINDOW if os.name=='nt' else 0
    if log:
        with log.open('w',encoding='utf-8') as output:
            subprocess.run([str(x) for x in command],cwd=ROOT,stdout=output,stderr=subprocess.STDOUT,check=True,creationflags=flags)
    else:
        subprocess.run([str(x) for x in command],cwd=ROOT,check=True,creationflags=flags)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--unity',type=Path,default=Path(os.environ.get('UNITY_EDITOR','I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe')))
    parser.add_argument('--export',type=Path)
    parser.add_argument('--local-tools',action='store_true',help='Build the independent iOS local-tools edition.')
    args=parser.parse_args()
    if not args.unity.is_file():parser.error('Specify the Unity 6000.3.27f1 executable with --unity')
    export=(args.export or Path('C:/BnsmModernBuildCache/iOS-LocalTools/Xcode' if args.local_tools else 'C:/BnsmModernBuildCache/iOS/Xcode')).resolve()
    variant=['-bnsm-ios-local-tools'] if args.local_tools else []
    log=ROOT/'Verification'/('ios-local-tools-unity-export.log' if args.local_tools else 'ios-unity-export.log')
    # The core generator preserves one gameplay implementation for both mobile platforms.
    run([sys.executable,ROOT/'prepare_embedded_android.py'],ROOT/'Verification/ios-embedded-prepare.log')
    run(['dotnet','run','--project',ROOT/'Verification/IosSupportTests/IosSupportTests.csproj','-c','Release'])
    run([args.unity,'-batchmode','-nographics','-quit','-job-worker-count','2','-buildTarget','iOS','-projectPath',ROOT/'Project',
         '-executeMethod','LocalIosBuild.Export','-bnsm-release','-bnsm-compact','-bnsm-build-output='+str(export),
         *variant,'-logFile',log])
    run([sys.executable,ROOT/'Verification/verify_ios_export.py','--export',export,'--package',
         *(['--local-tools'] if args.local_tools else [])])


if __name__=='__main__':main()
