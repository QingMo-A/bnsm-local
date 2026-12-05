"""Restore the already verified SDK component from the retained local installer."""
from pathlib import Path
from zipfile import ZipFile
import hashlib,shutil
root=Path(__file__).resolve().parents[2]
archive=root/'Installers/cmake-3.22.1-windows.zip'
sdk=Path('I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer/SDK').resolve()
target=(sdk/'cmake/3.22.1').resolve()
assert target.is_relative_to(sdk) and not target.is_symlink()
assert hashlib.sha1(archive.read_bytes()).hexdigest()=='292778f32a7d5183e1c49c7897b870653f2d2c1b'
with ZipFile(archive) as z:
    assert z.testzip() is None
    for info in z.infolist():
        parts=Path(info.filename).parts
        if not parts:continue
        path=target.joinpath(*parts).resolve();assert path.is_relative_to(target)
        if info.is_dir():path.mkdir(parents=True,exist_ok=True)
        else:
            path.parent.mkdir(parents=True,exist_ok=True)
            if not path.exists():
                with z.open(info) as source,path.open('wb') as output:shutil.copyfileobj(source,output)
assert (target/'bin/cmake.exe').is_file()
print(str(target/'bin/cmake.exe'))
