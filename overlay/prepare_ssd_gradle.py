"""Copy Unity's completed native Gradle export to SSD without stale build outputs."""
from pathlib import Path
import shutil
import time

source=Path('I:/BnsmModernWork/Project/Library/Bee/Android/Prj/IL2CPP/Gradle')
destination=Path('C:/BnsmModernBuildCache/GradleProject')
cache_source=Path('I:/BnsmModernWork/GradleHome/caches/modules-2')
cache_target=Path('C:/BnsmModernBuildCache/GradleHome/caches/modules-2')
assert source.is_dir() and not source.is_symlink()
assert not destination.exists(), 'Do not overwrite an existing export'
started=time.monotonic()
def copy_file(a,b):
    size=Path(a).stat().st_size
    if size>100_000_000:print('Copying large build input: '+str(Path(a).name)+' '+str(size),flush=True)
    return shutil.copy2(a,b)
shutil.copytree(source,destination,ignore=shutil.ignore_patterns('build','.gradle'),copy_function=copy_file)
if cache_source.is_dir():
    shutil.copytree(cache_source,cache_target,ignore=shutil.ignore_patterns('*.lock'),copy_function=copy_file)
properties=Path('C:/BnsmModernBuildCache/GradleHome/gradle.properties')
properties.write_text('org.gradle.daemon=false\norg.gradle.workers.max=2\nsystemProp.http.nonProxyHosts=*\nsystemProp.https.nonProxyHosts=*\nsystemProp.org.gradle.internal.http.connectionTimeout=15000\nsystemProp.org.gradle.internal.http.socketTimeout=30000\n',encoding='utf8')
print('SSD_GRADLE_READY '+str(destination)+'; seconds='+str(round(time.monotonic()-started,2)),flush=True)
