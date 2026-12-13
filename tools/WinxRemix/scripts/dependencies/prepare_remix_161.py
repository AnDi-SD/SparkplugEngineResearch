"""Stage the WinxRemix 1.6.1 SDK and generated inputs outside tracked sources."""

from pathlib import Path
import argparse
import json
import subprocess
from tempfile import NamedTemporaryFile, TemporaryDirectory
import urllib.request

import prepare_dependencies as legacy
from prepare_dependencies import HERE, ROOT, adapt_light, sha


LOCK = HERE / 'dependencies-1.6.1.json'
REFERENCE = ROOT / 'local-data/rtx-remix/upstream/dxvk-remix-1.6.1'
OUTPUT = ROOT / 'local-data/rtx-remix/dependencies-1.6.1/include'
API_HEADER = 'public/include/remix/remix_c.h'
XXHASH_HEADER = 'third-party/xxhash.h'


def fetch_reference(remix):
    REFERENCE.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix='dxvk-remix-1.6.1-', dir=REFERENCE.parent) as directory:
        checkout = Path(directory) / 'checkout'
        subprocess.run(['git', 'init', '-q', str(checkout)], check=True)
        git = ['git', '-C', str(checkout)]
        subprocess.run([*git, 'remote', 'add', 'origin', remix['repository']], check=True)
        subprocess.run([*git, 'remote', 'set-url', '--push',
                        'origin', 'DISABLED_READ_ONLY_REFERENCE'], check=True)
        subprocess.run([*git, 'fetch', '-q', '--depth=1', 'origin', remix['revision']], check=True)
        subprocess.run([*git, '-c', 'core.autocrlf=false',
                        'checkout', '-q', '--detach', remix['revision']], check=True)
        checkout.rename(REFERENCE)


def read_xxhash(pin, offline):
    for path in (OUTPUT / XXHASH_HEADER, legacy.OUTPUT / XXHASH_HEADER):
        if path.exists():
            data = path.read_bytes()
            break
    else:
        if offline:
            raise RuntimeError('Missing xxHash input for 1.6.1. Run Prepare-Dependencies without -Offline')
        with urllib.request.urlopen(pin['url'], timeout=30) as response:
            data = response.read(2 * 1024 * 1024)
    if sha(data) != pin['sha256']:
        raise RuntimeError('xxHash checksum mismatch')
    return data


def stage_file(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.is_file() and path.read_bytes() == data:
        return
    with NamedTemporaryFile(dir=path.parent, delete=False) as stream:
        temporary = Path(stream.name)
        try:
            stream.write(data)
            stream.close()
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)


def prepare(offline, source):
    lock_bytes = LOCK.read_bytes()
    lock = json.loads(lock_bytes)
    remix = lock['remix']
    reference = (ROOT / source).resolve() if source else REFERENCE
    if not reference.is_dir():
        if offline or source is not None:
            raise RuntimeError(f'Missing 1.6.1 reference: {reference}')
        fetch_reference(remix)
    head = subprocess.check_output(
        ['git', '-C', str(reference), 'rev-parse', 'HEAD'], text=True).strip()
    if head != remix['revision']:
        raise RuntimeError(f'Remix 1.6.1 reference must be at {remix["revision"]}: {reference}')

    inputs = {}
    for relative, digest in remix['inputsLfSha256'].items():
        data = (reference / relative).read_bytes().replace(b'\r\n', b'\n')
        if sha(data) != digest:
            raise RuntimeError(f'Pinned 1.6.1 input changed: {relative}')
        inputs[relative] = data
    light = adapt_light(inputs[remix['lightSource']].decode('utf-8'))
    if sha(light) != lock['generatedLightLfSha256']:
        raise RuntimeError('1.6.1 light conversion differs from the pinned CPU adaptation')
    xxhash = read_xxhash(lock['xxhash'], offline)
    api = inputs[API_HEADER]
    metadata = {
        'schema': 1,
        'remixRevision': head,
        'generatorSha256': sha(Path(__file__).read_bytes()),
        'lightAdapterGeneratorSha256': sha(Path(legacy.__file__).read_bytes()),
        'lockSha256': sha(lock_bytes),
        'apiHeaderLfSha256': sha(api),
        'generatedLightLfSha256': sha(light),
        'xxhashSha256': sha(xxhash),
    }
    stage_file(OUTPUT / 'remix/remix_c.h', api)
    stage_file(OUTPUT / XXHASH_HEADER, xxhash)
    stage_file(OUTPUT / 'third-party/remix_light_conversion.h', light)
    stage_file(OUTPUT / 'third-party/dependencies.json', (json.dumps(metadata, indent=2) + '\n').encode())
    return OUTPUT


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--offline', action='store_true')
    parser.add_argument('--source', type=Path, help='Existing checkout of the pinned 1.6.1 revision')
    args = parser.parse_args()
    print(prepare(args.offline, args.source))
