import ast
import os
from pathlib import Path
import tempfile
import unittest

from suiji.platform_linux import Autostart, GnomeShortcut, ScreenshotPortal, canonical_binding, shortcut_binding


class SettingsRunner:
    def __init__(self):
        self.paths = ['/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/other/']
        self.values = {}
        self.builtins = 'schema volume-up [\'XF86AudioRaiseVolume\']\nschema media-key true\nschema max-length uint32 0'
        self.fail_next_set = False

    def __call__(self, args):
        action, schema = args[1:3]
        if action == 'list-recursively':
            return self.builtins
        key = args[3]
        if action == 'get':
            if key == 'custom-keybindings':
                return repr(self.paths)
            default = "'<Control><Alt>x'" if schema.endswith('/other/') and key == 'binding' else "''"
            return self.values.get((schema, key), default)
        if self.fail_next_set:
            self.fail_next_set = False
            raise RuntimeError('simulated gsettings failure')
        if key == 'custom-keybindings':
            self.paths = ast.literal_eval(args[4])
        else:
            self.values[schema, key] = args[4]
        return ''


class PlatformTests(unittest.TestCase):
    def test_shortcut_aliases_and_canonical_comparison(self):
        self.assertEqual(shortcut_binding('Ctrl+Alt+N'), '<Control><Alt>n')
        self.assertEqual(shortcut_binding('Ctrl+Shift+S'), '<Control><Shift>s')
        self.assertEqual(canonical_binding('<Primary><Alt>N'), canonical_binding('<Alt><Control>n'))
        with self.assertRaises(ValueError):
            shortcut_binding('Ctrl+K, Ctrl+C')

    def test_gnome_binding_preserves_other_custom_shortcuts(self):
        runner = SettingsRunner(); backend = GnomeShortcut(runner=runner, desktop='ubuntu:GNOME')
        old = backend.install('Ctrl+Alt+N')
        self.assertIn(backend.path, runner.paths)
        self.assertEqual(len(runner.paths), 2)
        command = ast.literal_eval(runner.values[backend.custom_schema + ':' + backend.path, 'command'])
        self.assertEqual(command, '/usr/bin/suiji --toggle')
        backend.restore(old)
        self.assertEqual(runner.paths, ['/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/other/'])

    def test_conflicting_custom_binding_is_rejected_without_mutation(self):
        runner = SettingsRunner(); backend = GnomeShortcut(runner=runner, desktop='GNOME')
        with self.assertRaises(ValueError):
            backend.install('Ctrl+Alt+X')
        self.assertFalse(runner.values)

    def test_builtin_conflict_is_rejected(self):
        runner = SettingsRunner(); runner.builtins = "schema existing ['<Primary><Alt>n']"
        backend = GnomeShortcut(runner=runner, desktop='GNOME')
        with self.assertRaises(ValueError):
            backend.install('Ctrl+Alt+N')

    def test_failed_gsettings_write_rolls_back_own_binding(self):
        runner = SettingsRunner(); backend = GnomeShortcut(runner=runner, desktop='GNOME')
        before = backend.snapshot(); runner.fail_next_set = True
        with self.assertRaises(RuntimeError):
            backend.install('Ctrl+Alt+N')
        self.assertEqual(backend.snapshot(), before)

    def test_non_gnome_has_explicit_manual_command(self):
        with self.assertRaisesRegex(RuntimeError, 'suiji --toggle'):
            GnomeShortcut(desktop='KDE').install('Ctrl+Alt+N')

    def test_autostart_only_manages_own_desktop_file(self):
        with tempfile.TemporaryDirectory() as root:
            backend = Autostart(root)
            backend.path.parent.mkdir(parents=True)
            other = backend.path.parent / 'other.desktop'; other.write_text('keep')
            self.assertFalse(backend.enabled())
            backend.set_enabled(True)
            self.assertTrue(backend.enabled())
            content = backend.snapshot()
            self.assertIn(b'Exec="/usr/bin/suiji" "--autostart"', content)
            backend.set_enabled(False); backend.set_enabled(False)
            self.assertFalse(backend.path.exists()); self.assertEqual(other.read_text(), 'keep')
            backend.restore(content); self.assertTrue(backend.enabled())

    def test_screenshot_response_success_cancel_and_error(self):
        for response, results, expected_uri, has_error in ((0, {'uri': 'file:///tmp/shot.png'}, 'file:///tmp/shot.png', False), (1, {}, None, False), (2, {}, None, True)):
            portal = ScreenshotPortal.__new__(ScreenshotPortal)
            class Receiver:
                removed = False
                def remove(self):
                    self.removed = True
            receiver = Receiver(); portal.receiver = receiver; portal.request_path = '/request/test'
            events = []; portal.callback = lambda uri, error: events.append((uri, error))
            portal._response(response, results)
            self.assertTrue(receiver.removed); self.assertIsNone(portal.callback)
            self.assertEqual(events[0][0], expected_uri); self.assertEqual(bool(events[0][1]), has_error)
