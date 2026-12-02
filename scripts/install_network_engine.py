#!/usr/bin/env python3
"""Install a pinned official sing-box core; verify archive before extraction."""
import hashlib
import io
from pathlib import Path
import platform
import tarfile
import urllib.request

VERSION = '1.14.4'
DIGEST = '0d8c7f5ed5d587b0f1a5e9772a708ec3bfa4ac4c9329604b01d8d9c2ba406838'
URL = f'https://github.com/SagerNet/sing-box/releases/download/v{VERSION}/sing-box-{VERSION}-darwin-arm64.tar.gz'
ROOT = Path(__file__).resolve().parent.parent
DEST = ROOT / '.tools' / 'sing-box'

if platform.system() != 'Darwin' or platform.machine() != 'arm64':
    raise SystemExit('This pinned artifact is for macOS arm64 only')
archive = Path('/tmp/gozcu-sing-box-1.14.4.tar.gz')
data = archive.read_bytes() if archive.exists() else b''
if hashlib.sha256(data).hexdigest() != DIGEST:
    with urllib.request.urlopen(URL, timeout=60) as response:
        data = response.read(80 * 1024 * 1024)
if hashlib.sha256(data).hexdigest() != DIGEST:
    raise SystemExit('Archive SHA-256 verification failed')
DEST.mkdir(parents=True, exist_ok=True)
with tarfile.open(fileobj=io.BytesIO(data), mode='r:gz') as package:
    for name in ['sing-box', 'LICENSE']:
        matches = [m for m in package.getmembers() if m.isfile() and Path(m.name).name == name]
        if len(matches) != 1 or matches[0].size > 100 * 1024 * 1024:
            raise SystemExit(f'Unexpected archive contents: {name}')
        (DEST / name).write_bytes(package.extractfile(matches[0]).read())
(DEST / 'sing-box').chmod(0o755)
(DEST / 'SOURCE.txt').write_text(f'Official sing-box {VERSION}\n{URL}\nSHA-256 {DIGEST}\nSource: https://github.com/SagerNet/sing-box/tree/v{VERSION}\nLicense: GPL-3.0-or-later, see LICENSE\n')
print(f'Installed verified official core {VERSION}: {DEST}')
