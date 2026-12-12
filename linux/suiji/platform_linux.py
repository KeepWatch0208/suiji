# SPDX-License-Identifier: GPL-3.0-or-later
"""GNOME shortcut, XDG autostart and asynchronous screenshot portal adapters."""
import ast
import os
from pathlib import Path
import re
import shlex
import subprocess
import uuid

from .core import atomic_write


def command_argv(data_dir=None):
    args = ['/usr/bin/suiji']
    if data_dir is not None:
        args += ['--data-dir', str(data_dir)]
    return args


def shortcut_binding(sequence):
    if not sequence or ',' in sequence:
        raise ValueError('请输入单组快捷键，例如 Ctrl+Alt+N。')
    fields = sequence.split('+')
    modifiers = {'ctrl': '<Control>', 'control': '<Control>', 'alt': '<Alt>', 'shift': '<Shift>', 'meta': '<Super>', 'super': '<Super>', 'win': '<Super>'}
    prefix = ''
    for value in fields[:-1]:
        if value.lower() not in modifiers:
            raise ValueError('快捷键修饰键无效。')
        prefix += modifiers[value.lower()]
    key = fields[-1]
    if not key:
        raise ValueError('快捷键缺少按键。')
    key = {'esc': 'Escape', 'space': 'space', 'enter': 'Return', 'return': 'Return', 'tab': 'Tab', 'backspace': 'BackSpace', 'delete': 'Delete'}.get(key.lower(), key)
    if len(key) == 1:
        key = key.lower()
    return prefix + key


def canonical_binding(value):
    modifiers = re.findall(r'<([^>]+)>', value.lower())
    alias = {'primary': 'control', 'ctrl': 'control', 'meta': 'super'}
    return tuple(sorted(alias.get(x, x) for x in modifiers)), re.sub(r'<[^>]+>', '', value).lower()


class GnomeShortcut:
    schema = 'org.gnome.settings-daemon.plugins.media-keys'
    custom_schema = schema + '.custom-keybinding'
    path = '/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/suiji/'

    def __init__(self, data_dir=None, runner=None, desktop=None):
        self.data_dir = data_dir
        self.runner = runner or self._run
        self.desktop = os.environ.get('XDG_CURRENT_DESKTOP', '') if desktop is None else desktop

    @staticmethod
    def _run(args):
        result = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=5)
        if result.returncode:
            raise RuntimeError(result.stderr.strip() or '系统快捷键配置失败。')
        return result.stdout.strip()

    def _get(self, schema, key):
        return self.runner(['gsettings', 'get', schema, key])

    def _set(self, schema, key, value):
        self.runner(['gsettings', 'set', schema, key, value])

    def _paths(self):
        value = self._get(self.schema, 'custom-keybindings')
        if value.startswith('@as '):
            value = value[4:]
        paths = ast.literal_eval(value)
        if not isinstance(paths, list) or not all(isinstance(p, str) for p in paths):
            raise RuntimeError('系统快捷键列表格式异常。')
        return paths

    def _ensure_gnome(self):
        if 'gnome' not in self.desktop.lower() and 'ubuntu' not in self.desktop.lower():
            command = ' '.join(shlex.quote(x) for x in command_argv(self.data_dir) + ['--toggle'])
            raise RuntimeError('请在系统键盘设置中添加快捷键，命令为：' + command)

    def snapshot(self):
        self._ensure_gnome()
        schema = self.custom_schema + ':' + self.path
        return {'present': self.path in self._paths(), 'values': {key: self._get(schema, key) for key in ('name', 'command', 'binding')}}

    def restore(self, state):
        schema = self.custom_schema + ':' + self.path
        for key, value in state['values'].items():
            self._set(schema, key, value)
        paths = self._paths()
        if state['present'] and self.path not in paths:
            paths.append(self.path)
        elif not state['present']:
            paths = [p for p in paths if p != self.path]
        self._set(self.schema, 'custom-keybindings', repr(paths))

    def install(self, sequence):
        self._ensure_gnome()
        binding = shortcut_binding(sequence)
        if '<' not in binding:
            raise ValueError('全局唤起快捷键至少需要一个修饰键。')
        for path in self._paths():
            if path == self.path:
                continue
            current = ast.literal_eval(self._get(self.custom_schema + ':' + path, 'binding'))
            if canonical_binding(current) == canonical_binding(binding):
                raise ValueError('这个快捷键已被系统中的其他自定义快捷键使用。')
        # Also avoid replacing an existing GNOME built-in binding.
        for schema in (self.schema, 'org.gnome.desktop.wm.keybindings'):
            listing = self.runner(['gsettings', 'list-recursively', schema])
            for row in listing.splitlines():
                fields = row.split(None, 2)
                if len(fields) != 3 or fields[1] == 'custom-keybindings':
                    continue
                try:
                    value = ast.literal_eval(fields[2].removeprefix('@as ') if hasattr(str, 'removeprefix') else fields[2].replace('@as ', '', 1))
                except (SyntaxError, ValueError, TypeError):
                    continue
                values = value if isinstance(value, list) else [value]
                if any(isinstance(v, str) and canonical_binding(v) == canonical_binding(binding) for v in values):
                    raise ValueError('这个组合已被 Ubuntu 系统快捷键占用，请换一个组合。')
        old = self.snapshot()
        schema = self.custom_schema + ':' + self.path
        command = ' '.join(shlex.quote(x) for x in command_argv(self.data_dir) + ['--toggle'])
        try:
            for key, value in (('name', '随记'), ('command', command), ('binding', binding)):
                self._set(schema, key, repr(value))
            paths = self._paths()
            if self.path not in paths:
                paths.append(self.path)
                self._set(self.schema, 'custom-keybindings', repr(paths))
        except Exception:
            self.restore(old)
            raise
        return old


class Autostart:
    def __init__(self, config_home=None, data_dir=None):
        self.path = Path(config_home or os.environ.get('XDG_CONFIG_HOME', str(Path.home() / '.config'))) / 'autostart' / 'suiji.desktop'
        self.data_dir = data_dir

    def snapshot(self):
        return self.path.read_bytes() if self.path.exists() else None

    def restore(self, content):
        if content is None:
            if self.path.exists():
                self.path.unlink()
        else:
            atomic_write(self.path, content)

    def enabled(self):
        value = self.snapshot()
        return value is not None and b'Hidden=true' not in value and b'X-GNOME-Autostart-enabled=false' not in value

    def set_enabled(self, enabled):
        if not enabled:
            self.restore(None)
            return
        def quote(value):
            # Desktop Entry Exec is not a shell command; expand neither variables nor substitutions.
            escaped = value.replace('%', '%%').replace('\\', '\\\\').replace('"', '\\"').replace('`', '\\`').replace('$', '\\$')
            return '"' + escaped.replace('\\', '\\\\') + '"'
        args = command_argv(self.data_dir) + ['--autostart']
        command = ' '.join(quote(x) for x in args)
        content = ('[Desktop Entry]\nType=Application\nName=随记\nComment=随手记录，关闭即保存\nExec=' + command +
                   '\nIcon=suiji\nTerminal=false\nStartupNotify=false\nX-GNOME-Autostart-enabled=true\n')
        atomic_write(self.path, content.encode('utf-8'))


class ScreenshotPortal:
    """Uses the session bus with a Qt-integrated event loop, never polls clipboard."""
    def __init__(self):
        import dbus
        from dbus.mainloop.pyqt5 import DBusQtMainLoop
        DBusQtMainLoop(set_as_default=True)
        self.dbus = dbus
        self.bus = dbus.SessionBus()
        self.receiver = None
        self.request_path = None
        self.callback = None

    def start(self, callback):
        dbus = self.dbus
        if self.callback is not None:
            raise RuntimeError('截图已经在进行中。')
        self.callback = callback
        token = 'suiji_' + uuid.uuid4().hex
        sender = self.bus.get_unique_name().lstrip(':').replace('.', '_')
        self.request_path = '/org/freedesktop/portal/desktop/request/{}/{}'.format(sender, token)
        self.receiver = self.bus.add_signal_receiver(self._response, signal_name='Response', dbus_interface='org.freedesktop.portal.Request',
                                                     bus_name='org.freedesktop.portal.Desktop', path=self.request_path)
        try:
            proxy = self.bus.get_object('org.freedesktop.portal.Desktop', '/org/freedesktop/portal/desktop', introspect=False)
            interface = dbus.Interface(proxy, 'org.freedesktop.portal.Screenshot')
            interface.Screenshot('', dbus.Dictionary({'handle_token': dbus.String(token), 'interactive': dbus.Boolean(True), 'modal': dbus.Boolean(True)}, signature='sv'),
                                 reply_handler=lambda path: None, error_handler=self._error)
        except Exception as error:
            self._error(error)

    def _finish(self, uri=None, error=None):
        callback, self.callback = self.callback, None
        if self.receiver is not None:
            self.receiver.remove()
            self.receiver = None
        self.request_path = None
        if callback is not None:
            callback(uri, error)

    def _response(self, response, results):
        if int(response) == 0 and results.get('uri'):
            self._finish(str(results['uri']), None)
        elif int(response) == 1:
            self._finish()
        else:
            self._finish(error='桌面截图请求失败，请检查系统截图服务是否可用。')

    def _error(self, error):
        self._finish(error='无法启动系统截图：' + str(error))

    def cancel(self):
        if self.request_path:
            try:
                request = self.bus.get_object('org.freedesktop.portal.Desktop', self.request_path, introspect=False)
                self.dbus.Interface(request, 'org.freedesktop.portal.Request').Close(reply_handler=lambda: None, error_handler=lambda e: None)
            finally:
                self._finish()
