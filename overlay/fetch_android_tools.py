"""Download and verify official Unity installers without accepting licenses.

Range requests also work around CDN/proxy failures seen with whole-file GETs.
This never installs software or changes the legacy game project.
"""
import argparse
import base64
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import json
from pathlib import Path
import time
import urllib.request


def fetch(item, destination, workers):
    url = item['url']
    if not url.startswith(('https://download.unity3d.com/', 'https://dl.google.com/android/repository/')):
        raise ValueError('Only official Unity and Google Android CDN downloads are supported')
    size = int(item['downloadSize']['value'])
    algorithm, encoded = item['integrity'].split('-', 1)
    expected = base64.b64decode(encoded).hex()
    target = destination / url.rsplit('/', 1)[1]
    if target.is_file() and target.stat().st_size == size:
        with target.open('rb') as stream:
            if hashlib.file_digest(stream, algorithm).hexdigest() == expected:
                print(f'Already verified: {target.name}', flush=True)
                return
    parts = destination / (target.name + '.parts')
    parts.mkdir(exist_ok=True)
    block = 16 * 1024 * 1024
    ranges = [(index, start, min(start + block, size) - 1)
              for index, start in enumerate(range(0, size, block))]

    def chunk(value):
        index, start, end = value
        path = parts / f'{index:05d}'
        count = end - start + 1
        if path.exists() and path.stat().st_size == count:
            return count
        error = None
        for attempt in range(4):
            try:
                request = urllib.request.Request(url, headers={
                    'Range': f'bytes={start}-{end}', 'User-Agent': 'UnityHub/3.22.5'})
                with urllib.request.urlopen(request, timeout=45) as response:
                    if response.status != 206 or not response.headers.get('Content-Range', '').startswith(f'bytes {start}-{end}/'):
                        raise RuntimeError('CDN did not return the requested byte range')
                    with path.open('wb') as output:
                        remaining = count
                        while remaining:
                            data = response.read(min(1024 * 1024, remaining))
                            if not data:
                                raise RuntimeError('Truncated installer download')
                            output.write(data)
                            remaining -= len(data)
                return count
            except Exception as failure:
                error = failure
                time.sleep(1 + attempt)
        raise RuntimeError(f'Chunk {index} failed: {error}')

    start_time = last_report = time.monotonic()
    completed = 0
    print(f'Downloading {target.name}: {size / 1e9:.2f} GB', flush=True)
    with ThreadPoolExecutor(max_workers=workers) as pool:
        jobs = [pool.submit(chunk, value) for value in ranges]
        for job in as_completed(jobs):
            completed += job.result()
            now = time.monotonic()
            if now - last_report >= 25:
                print(f'{target.name}: {completed / size:.1%}, {completed / (now - start_time) / 1e6:.1f} MB/s', flush=True)
                last_report = now
    staging = target.with_suffix(target.suffix + '.staging')
    digest = hashlib.new(algorithm)
    with staging.open('wb') as output:
        for index, _, _ in ranges:
            with (parts / f'{index:05d}').open('rb') as source:
                while data := source.read(1024 * 1024):
                    digest.update(data)
                    output.write(data)
    if staging.stat().st_size != size or digest.hexdigest() != expected:
        raise RuntimeError('Official installer integrity verification failed')
    staging.replace(target)
    for index, _, _ in ranges:
        (parts / f'{index:05d}').unlink()
    parts.rmdir()
    print(f'Verified {target.name}: {algorithm} {expected}', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--manifest', type=Path, required=True)
    parser.add_argument('--destination', type=Path, required=True)
    parser.add_argument('--module', choices=['editor', 'android', 'windows-il2cpp'], nargs='+', default=['editor', 'android'])
    parser.add_argument('--workers', type=int, default=6)
    args = parser.parse_args()
    release = json.loads(args.manifest.read_text(encoding='utf-8-sig'))['results'][0]
    windows = next(item for item in release['downloads']
                   if item['platform'] == 'WINDOWS' and item['architecture'] == 'X86_64')
    args.destination.mkdir(parents=True, exist_ok=True)
    for module in args.module:
        item = windows if module == 'editor' else next(item for item in windows['modules'] if item['id'] == module)
        fetch(item, args.destination, args.workers)
