"""Record the active MSVC toolchain immediately before compiling the probe."""

from datetime import datetime, timezone
from pathlib import Path
import ctypes
import hashlib
import json
import os
import shutil
import sys


def file_row(path):
    resolved = Path(path).resolve(strict=True)
    return {
        'path': str(resolved),
        'sha256': hashlib.sha256(resolved.read_bytes()).hexdigest(),
        'bytes': resolved.stat().st_size,
    }


def main():
    platform, vcvars = sys.argv[1:]
    names = ('VCToolsVersion', 'VCToolsInstallDir', 'WindowsSDKVersion', 'WindowsSdkDir',
             'UniversalCRTSdkDir', 'VSCMD_ARG_TGT_ARCH')
    environment = {name: os.environ[name] for name in names}
    if environment['VSCMD_ARG_TGT_ARCH'] != platform:
        raise RuntimeError(f'vcvars did not select {platform}')
    print(json.dumps({
        'schema': 1,
        'target': platform,
        'recordedAtBuild': True,
        'capturedUtc': datetime.now(timezone.utc).isoformat(),
        'environment': environment,
        'systemOemCodePage': ctypes.windll.kernel32.GetOEMCP(),
        'compiler': file_row(shutil.which('cl.exe')),
        'linker': file_row(shutil.which('link.exe')),
        'vcvars': file_row(vcvars),
    }, indent=2))


if __name__ == '__main__':
    main()
