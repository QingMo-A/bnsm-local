"""Keep Gradle/native incremental outputs across a refreshed Unity export."""
from pathlib import Path
import shutil, sys
root=Path('Z:/BnsmModernBuildCache').resolve()
export=root/'IntegratedAndroid/GradleExport'
saved=root/'LoginBranding/AndroidIncrementalCache'
pairs=[(export/'unityLibrary/build',saved/'unityLibrary-build'),
       (export/'launcher/build',saved/'launcher-build'),(export/'.gradle',saved/'gradle')]
restore=sys.argv[1:] == ['restore']
for current,backup in pairs:
    source,target=(backup,current) if restore else (current,backup)
    for path in (source,target):
        assert path.resolve().is_relative_to(root) and not path.is_symlink() and not path.is_junction(),path
    if not source.exists(): continue
    assert not target.exists(),target
    target.parent.mkdir(parents=True,exist_ok=True)
    shutil.move(str(source),str(target))
print('Restored incremental cache' if restore else 'Preserved incremental cache')
