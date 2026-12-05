"""Reproduce the portable core, isolated model and local Unity probe inputs."""
from pathlib import Path
import os,subprocess,sys
root=Path(__file__).resolve().parents[2]
commands=[
    [sys.executable,'Research/AndroidInProcess/prepare_portable.py'],
    ['dotnet','run','--project','Research/AndroidInProcess/AssemblyIsolation/AssemblyIsolation.csproj','-c','Release','--',str(root),'--bootstrap'],
    ['dotnet','build','Research/AndroidInProcess/Compatibility/UnityPortable.csproj','-c','Release','--nologo','-v','quiet'],
    ['dotnet','run','--project','Research/AndroidInProcess/AssemblyIsolation/AssemblyIsolation.csproj','-c','Release','--',str(root)],
    ['dotnet','run','--project','Research/AndroidInProcess/DesktopProbe/DesktopProbe.csproj','-c','Release','--',str(root)],
    [sys.executable,'Research/AndroidInProcess/prepare_unity_probe.py'],
]
for i,command in enumerate(commands,1):
    print('Research preparation phase '+str(i)+'/'+str(len(commands)),flush=True)
    with (root/('Verification/android-inprocess-prepare-'+str(i)+'.log')).open('wb') as log:
        result=subprocess.run(command,cwd=root,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    if result.returncode:raise SystemExit(result.returncode)
print('Inputs ready. Build the generated Unity project with ProbeBuild.Android.',flush=True)
