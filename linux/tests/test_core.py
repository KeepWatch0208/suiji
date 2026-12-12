import base64
import copy
import datetime as dt
import os
from pathlib import Path
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import patch

from suiji import core

PNG = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aN2kAAAAASUVORK5CYII='


class CoreTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.cache = patch.dict(os.environ, {'XDG_CACHE_HOME': str(self.root / 'cache')}); self.cache.start()
        self.path = self.root / '随记.html'
        self.note = core.new_note(self.path)
        self.note['triggered_at'] = '2026-12-12T14:35:20+08:00'
        self.note['parts'] = [{'kind': 'text', 'value': '图前文字\nhttps://example.com?q=1&x=2。\n'},
                              {'kind': 'image', 'value': PNG}, {'kind': 'text', 'value': '\n图后文字 <script>alert(1)</script>'}]

    def tearDown(self):
        self.cache.stop(); self.temporary.cleanup()

    def test_html_has_inline_png_timestamp_order_and_safe_links(self):
        self.assertTrue(core.append_note(self.path, self.note))
        content = self.path.read_text(encoding='utf-8')
        self.assertIn('2026/12/12 14:35', content)
        self.assertIn('data:image/png;base64,' + PNG, content)
        self.assertLess(content.index('图前文字'), content.index('data:image/png'))
        self.assertLess(content.index('data:image/png'), content.index('图后文字'))
        self.assertIn('href="https://example.com?q=1&amp;x=2"', content)
        self.assertIn('&lt;script&gt;', content)
        self.assertNotIn('<script>', content)

    def test_append_preserves_old_entries_and_retry_is_idempotent(self):
        core.append_note(self.path, self.note)
        before = self.path.read_bytes()
        self.assertFalse(core.append_note(self.path, self.note))
        self.assertEqual(before, self.path.read_bytes())
        second = core.new_note(self.path); second['parts'] = [{'kind': 'text', 'value': '第二条'}]
        core.append_note(self.path, second)
        content = self.path.read_text(encoding='utf-8')
        self.assertLess(content.index(self.note['id']), content.index(second['id']))
        self.assertEqual(content.count('data-suiji-id='), 2)

    def test_foreign_html_is_untouched(self):
        self.path.write_text('<html>other file</html>', encoding='utf-8')
        with self.assertRaises(ValueError):
            core.append_note(self.path, self.note)
        self.assertEqual(self.path.read_text(), '<html>other file</html>')

    def test_modified_marker_is_untouched(self):
        self.path.write_text(core.create_document('test') + core.END, encoding='utf-8')
        before = self.path.read_bytes()
        with self.assertRaises(ValueError):
            core.append_note(self.path, self.note)
        self.assertEqual(before, self.path.read_bytes())

    def test_empty_note_does_not_create_file(self):
        empty = core.new_note(self.path); empty['parts'] = [{'kind': 'text', 'value': ' \n'}]
        self.assertFalse(core.append_note(self.path, empty)); self.assertFalse(self.path.exists())

    def test_invalid_images_and_identifiers_are_rejected(self):
        for key, value in (('id', '"><script>'), ('parts', [{'kind': 'image', 'value': base64.b64encode(b'not png').decode()}])):
            note = copy.deepcopy(self.note); note[key] = value
            with self.assertRaises(ValueError):
                core.append_note(self.path, note)
        self.assertFalse(self.path.exists())

    def test_read_only_document_is_not_replaced(self):
        core.append_note(self.path, self.note)
        self.path.chmod(0o444); before = self.path.read_bytes()
        try:
            note = core.new_note(self.path); note['parts'] = [{'kind': 'text', 'value': 'no write'}]
            with self.assertRaises(PermissionError):
                core.append_note(self.path, note)
            self.assertEqual(before, self.path.read_bytes())
        finally:
            self.path.chmod(0o644)

    def test_atomic_failure_preserves_original_and_removes_temporary(self):
        path = self.root / 'draft.json'; core.write_json(path, self.note)
        before = path.read_bytes()
        with patch('suiji.core.os.replace', side_effect=OSError('test disk failure')):
            with self.assertRaises(OSError):
                core.write_json(path, {})
        self.assertEqual(path.read_bytes(), before)
        self.assertFalse(list(self.root.glob('.draft.json.*')))

    def test_draft_roundtrip_preserves_identity_time_and_images(self):
        path = self.root / 'draft.json'; core.write_json(path, self.note)
        self.assertEqual(core.validate_note(core.read_json(path)), self.note)
        self.assertEqual(core.png_bytes(core.read_json(path)['parts'][1]['value']), base64.b64decode(PNG))

    def test_concurrent_append_does_not_lose_entries(self):
        def save(index):
            note = core.new_note(self.path); note['parts'] = [{'kind': 'text', 'value': 'entry-' + str(index)}]
            core.append_note(self.path, note)
        with ThreadPoolExecutor(max_workers=4) as pool:
            list(pool.map(save, range(12)))
        content = self.path.read_text(encoding='utf-8')
        self.assertEqual(content.count('data-suiji-id='), 12)
        for i in range(12):
            self.assertIn('entry-' + str(i), content)

    def test_windows_document_fixture_can_be_extended(self):
        fixture = Path(__file__).parent / 'fixtures' / 'windows-note.html'
        if not fixture.exists():
            self.skipTest('Windows-generated fixture not installed')
        self.path.write_bytes(fixture.read_bytes())
        before = self.path.read_text(encoding='utf-8-sig')
        core.append_note(self.path, self.note)
        content = self.path.read_text(encoding='utf-8')
        self.assertTrue(content.startswith(before.split(core.END)[0]))
        self.assertIn('data-suiji-id="' + self.note['id'] + '"', content)
