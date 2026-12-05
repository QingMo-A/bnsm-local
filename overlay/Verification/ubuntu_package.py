"""Create Unix-mode-correct archives without depending on Windows file attributes."""
import gzip
from pathlib import Path
import tarfile


def archive(stage: Path, destination: Path, prefix: str):
    with destination.open('wb') as raw, gzip.GzipFile(fileobj=raw, mode='wb', mtime=0) as gz:
        with tarfile.open(fileobj=gz, mode='w|', format=tarfile.PAX_FORMAT) as output:
            for path in sorted(stage.rglob('*')):
                if path.is_symlink():
                    raise ValueError('Unexpected archive symlink: ' + str(path))
                relative = path.relative_to(stage).as_posix()
                if relative == 'ServerData' or relative.startswith('ServerData/'):
                    raise ValueError('Never publish player data')
                if not path.is_file():
                    continue
                info = tarfile.TarInfo(prefix + '/' + relative)
                info.size = path.stat().st_size
                info.mode = 0o755 if path.suffix in ('.sh', '.py', '.so') or relative == 'Server/Bnsm.LocalServer' else 0o644
                info.uid = info.gid = 0
                info.mtime = 0
                with path.open('rb') as stream:
                    output.addfile(info, stream)
