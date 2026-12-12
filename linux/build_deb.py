#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Reproducible, root-free Debian package assembly on Linux or Windows."""
import argparse
import gzip
import hashlib
import io
from pathlib import Path
import struct
import tarfile


ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parent


def tar_bytes(files):
    memory = io.BytesIO()
    directories = set()
    for path, _, _ in files:
        parent = Path(path).parent
        while str(parent) != '.':
            directories.add(parent.as_posix()); parent = parent.parent
    with tarfile.open(fileobj=memory, mode='w', format=tarfile.USTAR_FORMAT) as archive:
        for directory in sorted(directories):
            item = tarfile.TarInfo('./' + directory + '/'); item.type = tarfile.DIRTYPE; item.mode = 0o755
            item.uid = item.gid = item.mtime = 0; item.uname = item.gname = 'root'; archive.addfile(item)
        for path, content, mode in sorted(files):
            item = tarfile.TarInfo('./' + path); item.size = len(content); item.mode = mode
            item.uid = item.gid = item.mtime = 0; item.uname = item.gname = 'root'
            archive.addfile(item, io.BytesIO(content))
    compressed = io.BytesIO()
    with gzip.GzipFile(fileobj=compressed, mode='wb', compresslevel=9, mtime=0) as stream:
        stream.write(memory.getvalue())
    return compressed.getvalue()


def ar_bytes(members):
    output = io.BytesIO(); output.write(b'!<arch>\n')
    for name, content in members:
        header = '{:<16}{:<12}{:<6}{:<6}{:<8o}{:<10}`\n'.format(name + '/', 0, 0, 0, 0o100644, len(content)).encode('ascii')
        assert len(header) == 60
        output.write(header); output.write(content)
        if len(content) % 2:
            output.write(b'\n')
    return output.getvalue()


def png_icons():
    data = (PROJECT / 'assets' / 'suiji.ico').read_bytes()
    count = struct.unpack_from('<H', data, 4)[0]
    result = {}
    for i in range(count):
        width, height, _, _, _, _, length, offset = struct.unpack_from('<BBBBHHII', data, 6 + i * 16)
        width, height = width or 256, height or 256
        image = data[offset:offset + length]
        if width == height and image.startswith(b'\x89PNG\r\n\x1a\n'):
            result[width] = image
    if 16 not in result or 256 not in result:
        raise RuntimeError('SJ icon is missing required PNG resolutions')
    return result


def text(path):
    return Path(path).read_bytes().replace(b'\r\n', b'\n')


def build(output):
    files = []
    for source in sorted((ROOT / 'suiji').glob('*.py')):
        files.append(('usr/share/suiji/suiji/' + source.name, text(source), 0o644))
    files += [('usr/bin/suiji', text(ROOT / 'packaging' / 'suiji'), 0o755),
              ('usr/share/applications/io.github.suiji.desktop', text(ROOT / 'packaging' / 'io.github.suiji.desktop'), 0o644),
              ('usr/share/doc/suiji/copyright', text(ROOT / 'packaging' / 'copyright'), 0o644),
              ('usr/share/doc/suiji/VALIDATION', text(ROOT / 'packaging' / 'VALIDATION.txt'), 0o644),
              ('usr/share/doc/suiji/README', text(ROOT / 'README.md'), 0o644)]
    for size, content in png_icons().items():
        files.append(('usr/share/icons/hicolor/{0}x{0}/apps/suiji.png'.format(size), content, 0o644))
    control = text(ROOT / 'packaging' / 'control').rstrip(b'\n') + b'\n'
    control += ('Installed-Size: {}\n'.format((sum(len(data) for _, data, _ in files) + 1023) // 1024)).encode('ascii')
    checksums = ''.join('{}  {}\n'.format(hashlib.md5(data).hexdigest(), name) for name, data, _ in sorted(files)).encode('ascii')
    control_archive = tar_bytes([('control', control, 0o644), ('md5sums', checksums, 0o644)])
    package = ar_bytes([('debian-binary', b'2.0\n'), ('control.tar.gz', control_archive), ('data.tar.gz', tar_bytes(files))])
    output = Path(output); output.parent.mkdir(parents=True, exist_ok=True); output.write_bytes(package)
    verify(output)
    print('Built {} ({} bytes, SHA256 {})'.format(output, len(package), hashlib.sha256(package).hexdigest()))
    return output


def read_ar(path):
    data = Path(path).read_bytes()
    if not data.startswith(b'!<arch>\n'):
        raise ValueError('Invalid ar signature')
    offset, members = 8, {}
    while offset < len(data):
        header = data[offset:offset + 60]
        if len(header) != 60 or header[58:60] != b'`\n':
            raise ValueError('Invalid ar header')
        name = header[:16].decode('ascii').strip().rstrip('/')
        size = int(header[48:58]); offset += 60
        members[name] = data[offset:offset + size]
        if len(members[name]) != size:
            raise ValueError('Truncated ar member')
        offset += size + size % 2
    return members


def verify(path):
    members = read_ar(path)
    assert set(members) == {'debian-binary', 'control.tar.gz', 'data.tar.gz'}
    assert members['debian-binary'] == b'2.0\n'
    with tarfile.open(fileobj=io.BytesIO(members['control.tar.gz']), mode='r:gz') as archive:
        control = archive.extractfile('./control').read().decode('utf-8')
        assert 'Architecture: all\n' in control and 'Version: 0.3.0\n' in control
        expected = dict(line.split('  ', 1)[::-1] for line in archive.extractfile('./md5sums').read().decode('ascii').splitlines())
    found = set()
    with tarfile.open(fileobj=io.BytesIO(members['data.tar.gz']), mode='r:gz') as archive:
        for item in archive.getmembers():
            assert not item.name.startswith('/') and '..' not in Path(item.name).parts
            assert item.uid == 0 and item.gid == 0
            if item.isfile():
                name = item.name.removeprefix('./') if hasattr(str, 'removeprefix') else item.name[2:]
                data = archive.extractfile(item).read()
                assert hashlib.md5(data).hexdigest() == expected[name]
                found.add(name)
                if name == 'usr/bin/suiji':
                    assert item.mode == 0o755 and data.startswith(b'#!/usr/bin/python3\n') and b'\r' not in data
    assert found == set(expected)
    assert 'usr/share/suiji/suiji/app.py' in found
    print('Verified Debian archive, root ownership, executable mode, file checksums and launcher.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(); parser.add_argument('--output', type=Path, default=PROJECT / 'dist' / 'suiji_0.3.0_all.deb')
    arguments = parser.parse_args(); build(arguments.output)
