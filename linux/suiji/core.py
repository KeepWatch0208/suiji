# SPDX-License-Identifier: GPL-3.0-or-later
"""Portable note model and Windows-compatible single-file HTML persistence."""
import base64
import contextlib
import datetime as dt
import hashlib
import html
import json
import os
from pathlib import Path
import re
import tempfile
import threading
import uuid

SIGNATURE = '<meta name="generator" content="Suiji/1">'
END = '<!-- suiji:entries:end -->'
PNG_SIGNATURE = b'\x89PNG\r\n\x1a\n'
_lock = threading.RLock()


def atomic_write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, temporary = tempfile.mkstemp(prefix='.' + path.name + '.', dir=str(path.parent))
    try:
        with os.fdopen(fd, 'wb') as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        if path.exists():
            # Do not silently replace read-only files just because the parent is writable.
            if not (path.stat().st_mode & 0o222):
                raise PermissionError('文档是只读文件，请选择其他保存位置。')
            os.chmod(temporary, path.stat().st_mode & 0o777)
        os.replace(temporary, str(path))
        if os.name == 'posix':
            directory_fd = os.open(str(path.parent), os.O_RDONLY | getattr(os, 'O_DIRECTORY', 0))
            try:
                os.fsync(directory_fd)
            finally:
                os.close(directory_fd)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def write_json(path, value):
    atomic_write(path, json.dumps(value, ensure_ascii=False, indent=2).encode('utf-8'))


def read_json(path, default=None):
    path = Path(path)
    if not path.exists():
        return default
    with path.open(encoding='utf-8') as stream:
        return json.load(stream)


def now():
    return dt.datetime.now().astimezone().isoformat()


def new_note(document):
    return {'id': uuid.uuid4().hex, 'triggered_at': now(), 'document': str(document), 'parts': []}


def has_content(note):
    return any(p['kind'] == 'image' or p.get('value', '').strip() for p in note['parts'])


def validate_note(note):
    if not isinstance(note, dict) or not re.fullmatch('[a-f0-9]{32}', str(note.get('id', ''))):
        raise ValueError('草稿记录编号无效。')
    dt.datetime.fromisoformat(note['triggered_at'])
    if not isinstance(note.get('document'), str) or not isinstance(note.get('parts'), list):
        raise ValueError('草稿结构无效。')
    for part in note['parts']:
        if part.get('kind') not in ('text', 'image') or not isinstance(part.get('value'), str):
            raise ValueError('草稿内容无效。')
        if part['kind'] == 'image':
            png_bytes(part['value'])
    return note


def png_bytes(value):
    data = base64.b64decode(value, validate=True)
    if not data.startswith(PNG_SIGNATURE):
        raise ValueError('图片不是有效的 PNG。')
    return data


def render_text(value):
    result, offset = [], 0
    for match in re.finditer(r'''https?://[^\s<>"']+''', value, flags=re.I):
        url = match.group().rstrip('.,;!?)]，。；！）】')
        result.append(html.escape(value[offset:match.start()]))
        safe = html.escape(url, quote=True)
        result.append('<a href="{}" target="_blank" rel="noopener noreferrer">{}</a>'.format(safe, safe))
        offset = match.start() + len(url)
    result.append(html.escape(value[offset:]))
    return ''.join(result)


def render_entry(note):
    validate_note(note)
    timestamp = dt.datetime.fromisoformat(note['triggered_at'])
    parts = []
    for part in note['parts']:
        if part['kind'] == 'text':
            parts.append(render_text(part['value']))
        else:
            png_bytes(part['value'])
            parts.append('<img alt="随记图片" loading="lazy" src="data:image/png;base64,{}">'.format(part['value']))
    return ('<article data-suiji-id="{id}"><header><span class="dot"></span>'
            '<time datetime="{iso}">{time}</time></header><div class="content">{content}</div></article>\n').format(
                id=note['id'], iso=html.escape(timestamp.isoformat()), time=timestamp.strftime('%Y/%m/%d %H:%M'), content=''.join(parts))


def create_document(title):
    safe = html.escape(title)
    return '''<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8">
''' + SIGNATURE + '''
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="referrer" content="no-referrer">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>''' + safe + ''' · 随记</title><style>
*{box-sizing:border-box}body{margin:0;background:#f5f4f1;color:#30332f;font:16px/1.8 -apple-system,BlinkMacSystemFont,'Segoe UI','Noto Sans CJK SC',sans-serif}
main{max-width:820px;margin:60px auto;padding:0 24px 60px}.brand{font-size:12px;letter-spacing:3px;color:#89917e}h1{font-size:30px;font-weight:600;margin:10px 0 36px}
article{background:#fff;border:1px solid #e8e8e1;border-radius:16px;margin:20px 0;padding:24px 28px;break-inside:avoid}
header{display:flex;align-items:center;gap:9px;color:#8c9187;font-size:12px;margin-bottom:16px}.dot{width:6px;height:6px;background:#839376;border-radius:50%}
.content{white-space:pre-wrap;overflow-wrap:anywhere}.content img{display:block;max-width:100%;height:auto;border-radius:8px;margin:12px 0}a{color:#536f50}
@media(max-width:600px){main{margin:28px auto;padding:0 14px}article{padding:18px}}@media print{body{background:white}main{margin:0;max-width:none}article{border-color:#ddd}}
</style></head><body><main><div class="brand">SUIJI / 随记</div><h1>''' + safe + '</h1>\n' + END + '\n</main></body></html>\n'


def validate_document(content):
    if SIGNATURE not in content or content.count(END) != 1:
        raise ValueError('请选择随记创建的 HTML 文档，或新建一个文件。原文件未被修改。')


def contains_entry(path, identity):
    path = Path(path)
    if not path.is_file():
        return False
    content = path.read_text(encoding='utf-8-sig')
    return SIGNATURE in content and 'data-suiji-id="{}"'.format(identity) in content


@contextlib.contextmanager
def document_lock(path):
    with _lock:
        if os.name != 'posix':
            yield
            return
        import fcntl
        cache = Path(os.environ.get('XDG_CACHE_HOME', str(Path.home() / '.cache'))) / 'suiji' / 'locks'
        cache.mkdir(parents=True, exist_ok=True)
        key = hashlib.sha256(str(Path(path).resolve()).encode('utf-8')).hexdigest()
        with (cache / (key + '.lock')).open('a+b') as handle:
            fcntl.flock(handle, fcntl.LOCK_EX)
            try:
                yield
            finally:
                fcntl.flock(handle, fcntl.LOCK_UN)


def append_note(path, note):
    validate_note(note)
    if not has_content(note):
        return False
    path = Path(path).expanduser().absolute()
    if path.suffix.lower() != '.html':
        raise ValueError('保存文件必须使用 .html 扩展名。')
    with document_lock(path):
        content = path.read_text(encoding='utf-8-sig') if path.exists() else create_document(path.stem)
        validate_document(content)
        if 'data-suiji-id="{}"'.format(note['id']) in content:
            return False
        content = content.replace(END, render_entry(note) + END, 1)
        atomic_write(path, content.encode('utf-8'))
    return True


def default_preferences(document):
    return {'document': str(document), 'recent': [], 'show_shortcut': 'Ctrl+Alt+N', 'close_shortcut': 'Esc',
            'capture_shortcut': 'Ctrl+Shift+S', 'start_at_login': False, 'silent_startup': False}
