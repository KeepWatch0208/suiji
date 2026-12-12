import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from PyQt5.QtCore import Qt, QMimeData, QUrl
from PyQt5.QtGui import QImage, QColor, QTextCursor
from PyQt5.QtTest import QTest
from PyQt5.QtWidgets import QApplication, QMessageBox

from suiji import core
from suiji.platform_linux import Autostart
from suiji.ui import MainWindow, NotesEdit, SettingsDialog
from test_platform import SettingsRunner
from suiji.platform_linux import GnomeShortcut


APPLICATION = QApplication.instance() or QApplication(['suiji-tests'])
APPLICATION.setQuitOnLastWindowClosed(False)


class FakePortal:
    def __init__(self):
        self.callback = None
    def start(self, callback):
        self.callback = callback
    def cancel(self):
        self.callback(None, None)


class UITests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(); self.root = Path(self.temporary.name)
        self.env = patch.dict(os.environ, {'XDG_CACHE_HOME': str(self.root / 'cache')}); self.env.start()
        self.portal = FakePortal()
        self.autostart = Autostart(self.root / 'config')
        self.runner = SettingsRunner(); self.shortcuts = GnomeShortcut(runner=self.runner, desktop='GNOME')
        self.window = MainWindow(self.root / 'data', integrations=False, autostart_backend=self.autostart, shortcut_backend=self.shortcuts, portal_factory=lambda: self.portal)
        self.window.preferences['document'] = str(self.root / 'notes.html')
        self.window.show_note(); QTest.qWait(30)
        self.image = QImage(120, 70, QImage.Format_ARGB32); self.image.fill(QColor('#408a74'))

    def tearDown(self):
        self.window.draft_timer.stop(); self.window.capture_timer.stop(); self.window.quitting = True; self.window.close()
        if self.window.tray:
            self.window.tray.hide()
        APPLICATION.processEvents(); self.env.stop(); self.temporary.cleanup()

    def insert_mixed(self):
        text = QMimeData(); text.setText('图前文字\nhttps://example.com\n'); self.window.editor.insertFromMimeData(text)
        image = QMimeData(); image.setImageData(self.image); self.window.editor.insertFromMimeData(image)
        self.window.editor.insertPlainText('\n图后文字')

    def test_text_image_paste_order_and_roundtrip(self):
        self.insert_mixed(); parts = self.window.editor.parts()
        self.assertEqual([p['kind'] for p in parts], ['text', 'image', 'text'])
        self.assertTrue(parts[0]['value'].startswith('图前文字'))
        self.assertEqual(parts[2]['value'], '\n图后文字')
        self.window.editor.restore(parts)
        self.assertEqual(self.window.editor.parts(), parts)

    def test_close_saves_single_embedded_document(self):
        self.insert_mixed(); identity = self.window.current['id']
        self.window.close(); QTest.qWait(30)
        self.assertFalse(self.window.isVisible())
        content = (self.root / 'notes.html').read_text(encoding='utf-8')
        self.assertIn('data:image/png;base64,', content); self.assertIn(identity, content)
        self.assertFalse(self.window.draft_path.exists())
        self.assertFalse(self.window.editor.toPlainText())
        self.window.show_note(); self.assertNotEqual(self.window.current['id'], identity)

    def test_empty_close_creates_no_file(self):
        self.assertTrue(self.window.save_and_hide()); self.assertFalse((self.root / 'notes.html').exists())

    def test_failed_write_preserves_window_and_recoverable_draft(self):
        self.window.editor.insertPlainText('不可丢失的内容')
        with patch('suiji.core.append_note', side_effect=PermissionError('read-only destination')), patch.object(QMessageBox, 'warning', return_value=QMessageBox.Ok):
            self.assertFalse(self.window.save_and_hide())
        self.assertTrue(self.window.isVisible()); self.assertEqual(self.window.editor.toPlainText(), '不可丢失的内容')
        self.assertTrue(self.window.draft_path.exists())

    def test_draft_restores_with_image_and_original_trigger_time(self):
        self.insert_mixed(); note = self.window.snapshot(); self.window.persist_draft()
        restored = MainWindow(self.root / 'data', integrations=False, autostart_backend=self.autostart)
        try:
            self.assertEqual(restored.current['id'], note['id']); self.assertEqual(restored.current['triggered_at'], note['triggered_at'])
            self.assertEqual(restored.editor.parts(), note['parts'])
        finally:
            restored.quitting = True; restored.close()

    def test_silent_start_is_hidden_and_recovered_draft_not_lost(self):
        self.window.hide(); self.window.start(silent=True, no_tray=True)
        self.assertFalse(self.window.isVisible()); self.assertTrue(self.window.needs_trigger_time)
        self.window.show_note(); self.assertTrue(self.window.isVisible()); self.assertFalse(self.window.needs_trigger_time)

    def test_capture_hides_then_inserts_at_original_cursor(self):
        self.window.editor.insertPlainText('前后')
        cursor = self.window.editor.textCursor(); cursor.setPosition(1); self.window.editor.setTextCursor(cursor)
        identity = self.window.current['id']; timestamp = self.window.current['triggered_at']
        self.window.capture(); self.assertFalse(self.window.isVisible()); QTest.qWait(270)
        image_path = self.root / 'shot.png'; self.image.save(str(image_path))
        self.portal.callback(QUrl.fromLocalFile(str(image_path)).toString(), None)
        self.assertTrue(self.window.isVisible()); self.assertEqual(self.window.current['id'], identity); self.assertEqual(self.window.current['triggered_at'], timestamp)
        parts = self.window.editor.parts()
        self.assertEqual([p['kind'] for p in parts], ['text', 'image', 'text'])
        self.assertEqual(parts[0]['value'], '前'); self.assertEqual(parts[2]['value'], '后')

    def test_capture_cancel_preserves_note(self):
        self.insert_mixed(); before = self.window.snapshot()
        self.window.capture(); QTest.qWait(270); self.portal.callback(None, None)
        self.assertTrue(self.window.isVisible()); self.assertEqual(self.window.snapshot(), before)

    def test_settings_persist_and_file_failure_rolls_back_system_changes(self):
        self.window.integrations = True
        values = ['Ctrl+Alt+N', 'Esc', 'Ctrl+Shift+S']
        self.window.apply_settings(values, True, True)
        self.assertTrue(self.autostart.enabled()); self.assertTrue(core.read_json(self.window.settings_path)['silent_startup'])
        old_binding = self.shortcuts.snapshot(); old_autostart = self.autostart.snapshot()
        with patch('suiji.ui.core.write_json', side_effect=OSError('disk full')):
            with self.assertRaises(OSError):
                self.window.apply_settings(['Ctrl+Alt+M', 'Esc', 'Ctrl+Shift+S'], False, False)
        self.assertEqual(self.shortcuts.snapshot(), old_binding); self.assertEqual(self.autostart.snapshot(), old_autostart)
        self.assertTrue(self.window.preferences['silent_startup'])

    def test_document_menu_and_settings_are_constructed(self):
        menu = self.window.open_document_menu(); QTest.qWait(30)
        self.assertEqual(len(menu.actions()), 2); self.assertTrue(menu.isVisible()); menu.hide()
        dialog = SettingsDialog(self.window); dialog.show(); QTest.qWait(20)
        self.assertFalse(dialog.start_at_login.isChecked()); self.assertFalse(dialog.silent_startup.isChecked()); dialog.reject()

    def test_invalid_shortcuts_are_rejected_before_system_mutation(self):
        self.window.integrations = True
        with self.assertRaises(ValueError):
            self.window.apply_settings(['Ctrl+Alt+N', 'Esc', 'Esc'], True, True)
        self.assertFalse(self.autostart.enabled()); self.assertNotIn(self.shortcuts.path, self.runner.paths)
