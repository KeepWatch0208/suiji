# SPDX-License-Identifier: GPL-3.0-or-later
import base64
import copy
import os
from pathlib import Path
import uuid

from PyQt5.QtCore import Qt, QTimer, QUrl, QByteArray, QBuffer, QIODevice, QPointF, pyqtSignal
from PyQt5.QtGui import (QColor, QFont, QIcon, QImage, QKeySequence, QPainter, QPainterPath,
                         QPen, QPixmap, QTextCursor, QTextDocument, QTextImageFormat)
from PyQt5.QtWidgets import (QApplication, QCheckBox, QDialog, QFileDialog, QFrame, QGraphicsDropShadowEffect,
    QHBoxLayout, QLabel, QKeySequenceEdit, QMenu, QMessageBox, QPushButton, QShortcut, QSizePolicy,
    QSystemTrayIcon, QTextEdit, QToolButton, QVBoxLayout, QWidget)

from . import core
from .platform_linux import Autostart, GnomeShortcut, ScreenshotPortal

STYLE = '''
QWidget { font-family: "Noto Sans CJK SC", "Microsoft YaHei UI", sans-serif; font-size: 12px; color: #424d38; }
QFrame#card { background: #fcfcfa; border: 1px solid #e5e6e0; border-radius: 16px; }
QPushButton, QToolButton { border: none; border-radius: 8px; background: transparent; padding: 8px 10px; }
QPushButton:hover, QToolButton:hover { background: #edf1e7; }
QPushButton:pressed, QToolButton:pressed { background: #e2e9d8; }
QPushButton#save { background: #3d4b34; color: #fafcf6; padding: 10px 16px; }
QPushButton#save:hover { background: #506344; }
QPushButton#document { background: #f0f2eb; text-align: left; }
QPushButton#document:hover { background: #e5ecdc; }
QPushButton#capture { background: #f0f2eb; }
QLabel#status { color: #9aa38d; font-size: 10px; }
QLabel#muted { color: #9aa38d; font-size: 10px; }
QTextEdit { background: transparent; border: none; selection-background-color: #b9c9a8; color: #30382d; font-size: 14px; }
QKeySequenceEdit { background: #fff; border: 1px solid #dde3d5; border-radius: 5px; padding: 5px; }
QCheckBox { spacing: 8px; }
QCheckBox::indicator { width: 14px; height: 14px; }
QCheckBox::indicator:unchecked { border: 1px solid #aab79d; background: white; border-radius: 4px; }
QCheckBox::indicator:checked { border: 1px solid #637b50; background: #71875e; border-radius: 4px; }
QMenu { background: #fdfefb; border: 1px solid #e0e5d9; border-radius: 10px; padding: 6px; }
QMenu::item { padding: 10px 26px 10px 12px; margin: 1px 2px; border-radius: 6px; }
QMenu::item:selected { background: #e8eede; color: #424d38; }
QMenu::separator { height: 1px; background: #e8ecdf; margin: 6px 8px; }
QMenu::item:disabled { color: #9aa58c; }
QScrollBar:vertical { width: 7px; background: transparent; margin: 0; }
QScrollBar::handle:vertical { background: #dfe5d7; min-height: 26px; border-radius: 3px; }
QScrollBar::add-line:vertical, QScrollBar::sub-line:vertical { height: 0; }
QScrollBar::add-page:vertical, QScrollBar::sub-page:vertical { background: transparent; }
'''


def asset_path():
    installed = Path('/usr/share/icons/hicolor/256x256/apps/suiji.png')
    if installed.exists():
        return installed
    return Path(__file__).resolve().parents[2] / 'assets' / 'suiji.png'


def symbol_icon(kind):
    pixmap = QPixmap(16, 16)
    pixmap.fill(Qt.transparent)
    painter = QPainter(pixmap)
    painter.setRenderHint(QPainter.Antialiasing)
    painter.setPen(QPen(QColor('#859477'), 1.2))
    path = QPainterPath()
    if kind == 'folder':
        path.moveTo(1, 5); path.lineTo(1, 2); path.lineTo(6, 2); path.lineTo(8, 4); path.lineTo(14, 4); path.lineTo(14, 6)
        path.moveTo(1, 6); path.lineTo(15, 6); path.lineTo(12, 14); path.lineTo(1, 14); path.closeSubpath()
    elif kind == 'capture':
        for x, y, a, b in ((1, 5, 1, 1), (1, 1, 5, 1), (10, 1, 14, 1), (14, 1, 14, 5),
                           (14, 10, 14, 14), (14, 14, 10, 14), (5, 14, 1, 14), (1, 14, 1, 10)):
            path.moveTo(x, y); path.lineTo(a, b)
    else:
        path.moveTo(3, 1); path.lineTo(9, 1); path.lineTo(13, 5); path.lineTo(13, 15); path.lineTo(3, 15); path.closeSubpath()
        path.moveTo(9, 1); path.lineTo(9, 5); path.lineTo(13, 5)
        path.moveTo(6, 9); path.lineTo(10, 9)
        if kind == 'new':
            path.moveTo(8, 7); path.lineTo(8, 11)
        else:
            path.moveTo(6, 12); path.lineTo(10, 12)
    painter.drawPath(path); painter.end()
    return QIcon(pixmap)


def png_string(image):
    data = QByteArray()
    buffer = QBuffer(data)
    buffer.open(QIODevice.WriteOnly)
    if not image.save(buffer, 'PNG'):
        raise ValueError('图片编码失败。')
    return base64.b64encode(bytes(data)).decode('ascii')


class NotesEdit(QTextEdit):
    problem = pyqtSignal(str)

    def __init__(self, parent=None):
        super().__init__(parent)
        self.images = {}
        self.setAcceptRichText(False)
        self.setHorizontalScrollBarPolicy(Qt.ScrollBarAlwaysOff)
        self.setTabChangesFocus(False)
        self.document().setDocumentMargin(1)
        self.heading = QLabel('此刻，记下一点什么。', self.viewport())
        self.heading.setStyleSheet('font-size: 20px; color: #a4ab9c; background: transparent;')
        self.heading.move(2, 8)
        self.caption = QLabel('文字、链接，或直接粘贴一张图片', self.viewport())
        self.caption.setStyleSheet('font-size: 12px; color: #b3b9ac; background: transparent;')
        self.caption.move(3, 49)
        for label in (self.heading, self.caption):
            label.setAttribute(Qt.WA_TransparentForMouseEvents)
            label.adjustSize()
        self.textChanged.connect(self.update_placeholder)

    def update_placeholder(self):
        empty = not self.toPlainText().strip()
        self.heading.setVisible(empty); self.caption.setVisible(empty)

    def canInsertFromMimeData(self, source):
        return source.hasImage() or source.hasText() or source.hasUrls()

    def insertFromMimeData(self, source):
        try:
            if source.hasImage():
                self.insert_image(QImage(source.imageData()))
            elif source.hasUrls():
                for url in source.urls():
                    if url.isLocalFile():
                        image = QImage(url.toLocalFile())
                        if image.isNull():
                            raise ValueError('只支持拖入图片文件。')
                        self.insert_image(image)
                    else:
                        self.insertPlainText(url.toString() + '\n')
            elif source.hasText():
                self.insertPlainText(source.text())
        except Exception as error:
            self.problem.emit('粘贴失败：' + str(error))

    def insert_image(self, image):
        if image.isNull():
            raise ValueError('图片无法读取。')
        if image.width() * image.height() > 80000000:
            raise ValueError('图片超过 8000 万像素，请先缩小。')
        name = 'suiji:' + uuid.uuid4().hex
        self.images[name] = png_string(image)
        self.document().addResource(QTextDocument.ImageResource, QUrl(name), image)
        fmt = QTextImageFormat()
        fmt.setName(name)
        width = min(400, image.width())
        fmt.setWidth(width); fmt.setHeight(image.height() * width / image.width())
        self.textCursor().insertImage(fmt)

    def parts(self):
        parts = []
        def text(value):
            if not value:
                return
            if parts and parts[-1]['kind'] == 'text':
                parts[-1]['value'] += value
            else:
                parts.append({'kind': 'text', 'value': value})
        block = self.document().begin()
        while block.isValid():
            iterator = block.begin()
            while not iterator.atEnd():
                fragment = iterator.fragment()
                if fragment.isValid():
                    fmt = fragment.charFormat()
                    if fmt.isImageFormat():
                        name = fmt.toImageFormat().name()
                        value = self.images.get(name)
                        if value is None:
                            image = self.document().resource(QTextDocument.ImageResource, QUrl(name))
                            if isinstance(image, QPixmap):
                                image = image.toImage()
                            if not isinstance(image, QImage) or image.isNull():
                                raise ValueError('有一张图片无法保存，内容仍留在输入框中。')
                            value = png_string(image)
                        # Adjacent images may be coalesced into one fragment by QTextDocument.
                        for _ in range(max(1, fragment.text().count('\ufffc'))):
                            parts.append({'kind': 'image', 'value': value})
                    else:
                        text(fragment.text().replace('\u2028', '\n'))
                iterator += 1
            if block.next().isValid():
                text('\n')
            block = block.next()
        return parts

    def restore(self, parts):
        self.clear(); self.images.clear()
        for part in parts:
            if part['kind'] == 'text':
                self.insertPlainText(part['value'])
            else:
                image = QImage.fromData(core.png_bytes(part['value']), 'PNG')
                self.insert_image(image)
        self.update_placeholder()


class DragBar(QWidget):
    def __init__(self, window, title='随记', close=None, expand=None):
        super().__init__()
        self.window = window
        self.anchor = None
        layout = QHBoxLayout(self); layout.setContentsMargins(0, 0, 0, 0)
        for color, callback, tip in (('#ff6058', close, '保存并关闭'), ('#ffbd2e', close, '保存并收起'), ('#28c840', expand, '切换窗口大小')):
            if callback is None:
                continue
            button = QPushButton(); button.setFixedSize(13, 13); button.setToolTip(tip)
            button.setStyleSheet('QPushButton { background: %s; border: none; border-radius: 6px; padding: 0; } QPushButton:hover { border: 1px solid #84917a; }' % color)
            button.clicked.connect(callback); layout.addWidget(button)
        layout.addStretch()
        label = QLabel(title); label.setStyleSheet('color: #7c8574; font-size: 11px;'); layout.addWidget(label)
        layout.addStretch()
        brand = QLabel('SUIJI'); brand.setStyleSheet('color: #a5ad9b; font-size: 9px;'); layout.addWidget(brand)

    def mousePressEvent(self, event):
        if event.button() == Qt.LeftButton:
            self.anchor = event.globalPos() - self.window.frameGeometry().topLeft()

    def mouseMoveEvent(self, event):
        if self.anchor is not None and event.buttons() & Qt.LeftButton:
            self.window.move(event.globalPos() - self.anchor)

    def mouseReleaseEvent(self, event):
        self.anchor = None


def make_card(window):
    window.setAttribute(Qt.WA_TranslucentBackground)
    outer = QVBoxLayout(window); outer.setContentsMargins(18, 18, 18, 18)
    card = QFrame(); card.setObjectName('card'); outer.addWidget(card)
    shadow = QGraphicsDropShadowEffect(card)
    shadow.setBlurRadius(24); shadow.setOffset(0, 5); shadow.setColor(QColor(52, 64, 42, 45)); card.setGraphicsEffect(shadow)
    return card


class SettingsDialog(QDialog):
    def __init__(self, owner):
        super().__init__(owner, Qt.Dialog | Qt.FramelessWindowHint)
        self.setWindowTitle('随记 · 设置'); self.setFixedWidth(440); self.setStyleSheet(STYLE)
        card = make_card(self)
        layout = QVBoxLayout(card); layout.setContentsMargins(24, 16, 24, 24); layout.setSpacing(12)
        bar = DragBar(self, '随记设置', close=self.reject); layout.addWidget(bar)
        title = QLabel('让记录更顺手'); title.setStyleSheet('font-size: 20px; color: #3d4b34; margin-top: 10px;'); layout.addWidget(title)
        self.fields = []
        for label, key in (('全局唤起 / 保存并收起', 'show_shortcut'), ('关闭浮窗并保存', 'close_shortcut'), ('区域截图', 'capture_shortcut')):
            caption = QLabel(label); caption.setObjectName('muted'); layout.addWidget(caption)
            field = QKeySequenceEdit(QKeySequence(owner.preferences[key])); self.fields.append(field); layout.addWidget(field)
        self.start_at_login = QCheckBox('开机自启'); self.start_at_login.setChecked(owner.autostart.enabled()); layout.addWidget(self.start_at_login)
        tip = QLabel('登录 Ubuntu 后自动运行随记'); tip.setObjectName('muted'); layout.addWidget(tip)
        self.silent_startup = QCheckBox('静默启动'); self.silent_startup.setChecked(owner.preferences['silent_startup']); layout.addWidget(self.silent_startup)
        tip = QLabel('启动后仅驻留托盘，通过快捷键呼出'); tip.setObjectName('muted'); layout.addWidget(tip)
        self.error = QLabel(''); self.error.setWordWrap(True); self.error.setStyleSheet('color: #b35e50; font-size: 11px;'); layout.addWidget(self.error)
        save = QPushButton('保存设置'); save.setObjectName('save'); save.clicked.connect(self.save)
        buttons = QHBoxLayout(); buttons.addStretch(); buttons.addWidget(save); layout.addLayout(buttons)

    def save(self):
        try:
            values = [field.keySequence().toString(QKeySequence.PortableText) for field in self.fields]
            self.parent().apply_settings(values, self.start_at_login.isChecked(), self.silent_startup.isChecked())
            self.accept()
        except Exception as error:
            self.error.setText(str(error))


class MainWindow(QWidget):
    def __init__(self, data_dir, custom_dir=None, integrations=True, shortcut_backend=None, autostart_backend=None, portal_factory=None):
        super().__init__(None, Qt.Window | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint)
        self.setWindowTitle('随记'); self.setWindowIcon(QIcon.fromTheme('suiji', QIcon(str(asset_path())))); self.setStyleSheet(STYLE)
        self.data_dir = Path(data_dir); self.data_dir.mkdir(parents=True, exist_ok=True)
        self.settings_path = self.data_dir / 'settings.json'; self.draft_path = self.data_dir / 'draft.json'
        self.integrations = integrations
        self.shortcut_backend = shortcut_backend or GnomeShortcut(custom_dir)
        self.autostart = autostart_backend or Autostart(data_dir=custom_dir)
        self.portal_factory = portal_factory or ScreenshotPortal
        self.portal = None; self.capturing = False; self.busy = False; self.quitting = False; self.loading = True
        self.needs_trigger_time = False; self.shortcut_handles = []; self.expanded = False; self.tray = None
        self.default_document = self._documents_path() / '随记' / '随记.html'
        self.preferences = core.default_preferences(self.default_document)
        self.initial_warning = ''
        try:
            values = core.read_json(self.settings_path, {})
            if not isinstance(values, dict):
                raise ValueError('设置结构无效。')
            self.preferences.update({k: v for k, v in values.items() if k in self.preferences})
        except Exception as error:
            self._backup_bad_file(self.settings_path)
            self.initial_warning = '设置读取失败，已保留备份：' + str(error)
        self.current = core.new_note(self.preferences['document'])
        self.resize(540, 456); self.setMinimumSize(520, 360)
        card = make_card(self)
        layout = QVBoxLayout(card); layout.setContentsMargins(22, 17, 22, 14); layout.setSpacing(12)
        layout.addWidget(DragBar(self, close=self.save_and_hide, expand=self.expand))
        document_row = QHBoxLayout()
        self.document_button = QPushButton(); self.document_button.setObjectName('document'); self.document_button.setIcon(symbol_icon('file'))
        self.document_button.clicked.connect(self.open_document_menu); document_row.addWidget(self.document_button); document_row.addStretch()
        open_button = QPushButton('打开文档 ↗'); open_button.setStyleSheet('color: #8f9788;'); open_button.clicked.connect(self.open_document); document_row.addWidget(open_button)
        layout.addLayout(document_row)
        self.editor = NotesEdit(); self.editor.setSizePolicy(QSizePolicy.Expanding, QSizePolicy.Expanding); layout.addWidget(self.editor, 1)
        self.status = QLabel('关闭窗口时，自动保存本次随记'); self.status.setObjectName('status'); self.status.setMinimumHeight(19); layout.addWidget(self.status)
        divider = QFrame(); divider.setFixedHeight(1); divider.setStyleSheet('background: #ecede7;'); layout.addWidget(divider)
        footer = QHBoxLayout()
        self.capture_button = QPushButton('截图'); self.capture_button.setObjectName('capture'); self.capture_button.setIcon(symbol_icon('capture')); self.capture_button.clicked.connect(self.capture); footer.addWidget(self.capture_button)
        settings = QPushButton('⚙'); settings.setToolTip('设置'); settings.setStyleSheet('font-size: 18px; color: #909b84;'); settings.clicked.connect(self.show_settings); footer.addWidget(settings)
        footer.addStretch()
        save = QPushButton('保存并关闭    Ctrl ↵'); save.setObjectName('save'); save.clicked.connect(self.save_and_hide); footer.addWidget(save); layout.addLayout(footer)
        self.draft_timer = QTimer(self); self.draft_timer.setSingleShot(True); self.draft_timer.setInterval(650); self.draft_timer.timeout.connect(self.persist_draft)
        self.capture_timer = QTimer(self); self.capture_timer.setSingleShot(True); self.capture_timer.setInterval(300000); self.capture_timer.timeout.connect(self.capture_timeout)
        self.editor.textChanged.connect(self.changed); self.editor.problem.connect(lambda text: self.set_status(text, True))
        self.update_document(); self._restore_draft(); self.loading = False
        try:
            self.bind_local_shortcuts()
        except ValueError:
            defaults = core.default_preferences(self.default_document)
            for key in ('show_shortcut', 'close_shortcut', 'capture_shortcut'):
                self.preferences[key] = defaults[key]
            self.bind_local_shortcuts()
        screen = QApplication.primaryScreen()
        if screen:
            self.move(screen.availableGeometry().center() - self.rect().center())

    @staticmethod
    def _documents_path():
        from PyQt5.QtCore import QStandardPaths
        value = QStandardPaths.writableLocation(QStandardPaths.DocumentsLocation)
        return Path(value) if value else Path.home() / 'Documents'

    def _backup_bad_file(self, path):
        if path.exists():
            backup = path.with_name(path.name + '.broken-' + uuid.uuid4().hex[:8])
            core.atomic_write(backup, path.read_bytes())

    def _restore_draft(self):
        try:
            draft = core.read_json(self.draft_path)
            if draft is not None:
                core.validate_note(draft)
                if core.contains_entry(draft['document'], draft['id']):
                    self.draft_path.unlink()
                elif core.has_content(draft):
                    self.current = draft; self.preferences['document'] = draft['document']
                    self.editor.restore(draft['parts']); self.update_document(); self.set_status('已恢复上次未保存的草稿')
        except Exception as error:
            self._backup_bad_file(self.draft_path)
            self.initial_warning = '草稿读取失败，原文件已保留备份：' + str(error)

    def create_tray(self):
        if self.tray is not None:
            return
        self.tray = QSystemTrayIcon(self.windowIcon(), self); self.tray.setToolTip('随记 · ' + self.preferences['show_shortcut'])
        menu = QMenu(); menu.setStyleSheet(STYLE)
        menu.addAction('写一条随记', self.show_note); menu.addAction('打开保存文档', self.open_document); menu.addAction('设置', self.show_settings)
        menu.addSeparator(); menu.addAction('保存并退出随记', self.quit_app)
        self.tray.setContextMenu(menu); self.tray.activated.connect(self.tray_activated); self.tray.show()

    def tray_activated(self, reason):
        if reason in (QSystemTrayIcon.Trigger, QSystemTrayIcon.DoubleClick):
            self.show_note()

    def start(self, silent=False, no_tray=False):
        if not no_tray:
            self.create_tray()
        if self.integrations:
            try:
                self.shortcut_backend.install(self.preferences['show_shortcut'])
            except Exception as error:
                self.initial_warning = str(error)
        if silent:
            self.needs_trigger_time = not core.has_content(self.current)
            if not no_tray and not QSystemTrayIcon.isSystemTrayAvailable():
                self.show_note(); self.set_status('系统未提供托盘，已显示窗口；可安装 AppIndicator 扩展。', True)
        else:
            self.show_note()

    def show_note(self):
        if self.capturing or self.busy:
            return
        if self.needs_trigger_time:
            self.current['triggered_at'] = core.now(); self.needs_trigger_time = False
        self.showNormal(); self.raise_(); self.activateWindow(); self.editor.setFocus()
        if self.initial_warning:
            self.set_status(self.initial_warning, True); self.initial_warning = ''

    def toggle(self):
        if self.isVisible() and self.isActiveWindow():
            self.save_and_hide()
        else:
            self.show_note()

    def changed(self):
        if not self.loading:
            self.draft_timer.start(); self.set_status('关闭窗口时，自动保存本次随记')

    def set_status(self, text, error=False):
        self.status.setText(text); self.status.setToolTip(text)
        self.status.setStyleSheet('color: %s; font-size: 10px;' % ('#b35e50' if error else '#9aa38d'))

    def snapshot(self):
        self.current['document'] = self.preferences['document']; self.current['parts'] = self.editor.parts()
        return copy.deepcopy(self.current)

    def persist_draft(self):
        if self.loading or self.busy:
            return
        try:
            note = self.snapshot()
            if core.has_content(note):
                core.write_json(self.draft_path, note)
            elif self.draft_path.exists():
                self.draft_path.unlink()
        except Exception as error:
            self.set_status('草稿暂存失败：' + str(error), True)

    def save_and_hide(self):
        if self.busy or self.capturing or self.is_modal_open():
            return False
        self.draft_timer.stop()
        try:
            note = self.snapshot()
            self.busy = True
            if core.has_content(note):
                core.write_json(self.draft_path, note)
                core.append_note(note['document'], note)
            if self.draft_path.exists():
                try:
                    self.draft_path.unlink()
                except OSError:
                    # The committed identity is checked on restart; editing a committed identity would lose later edits.
                    self.initial_warning = '上条随记已保存，旧草稿暂时无法清理。'
            self.hide(); self.loading = True; self.editor.clear(); self.editor.images.clear(); self.loading = False
            self.current = core.new_note(self.preferences['document']); self.needs_trigger_time = True
            self.set_status('关闭窗口时，自动保存本次随记')
            return True
        except Exception as error:
            self.set_status('保存失败，内容已保留：' + str(error), True)
            QMessageBox.warning(self, '暂时无法保存', '本次内容仍保留在输入框中。\n\n' + str(error) + '\n\n可在左上角选择其他保存位置后重试。')
            return False
        finally:
            self.busy = False

    def closeEvent(self, event):
        if self.quitting:
            event.accept()
        else:
            event.ignore(); self.save_and_hide()

    def quit_app(self):
        if self.save_and_hide():
            self.quitting = True
            if self.tray:
                self.tray.hide()
            QApplication.instance().quit()

    def flush_on_shutdown(self):
        try:
            note = self.snapshot()
            if core.has_content(note):
                core.write_json(self.draft_path, note); core.append_note(note['document'], note)
                if self.draft_path.exists():
                    self.draft_path.unlink()
        except Exception as error:
            with (self.data_dir / 'error.log').open('a', encoding='utf-8') as stream:
                stream.write(core.now() + ' ' + repr(error) + '\n')

    def expand(self):
        self.expanded = not self.expanded; self.resize(720 if self.expanded else 540, 620 if self.expanded else 456)

    def update_document(self):
        path = Path(self.preferences['document'])
        name = path.name if len(path.name) <= 23 else path.name[:20] + '…'
        self.document_button.setText(name + '  ⌄'); self.document_button.setToolTip(str(path))
        self.capture_button.setToolTip('区域截图（' + self.preferences['capture_shortcut'] + '）')

    def open_document_menu(self):
        if self.busy or self.capturing:
            return
        menu = QMenu(self); menu.setStyleSheet(STYLE); menu.setMinimumWidth(260)
        menu.addAction(symbol_icon('new'), '新建随记文档…', lambda: self.choose_document(True))
        menu.addAction(symbol_icon('folder'), '选择已有文档…', lambda: self.choose_document(False))
        recent = self.preferences.get('recent', [])
        if recent:
            menu.addSeparator(); section = menu.addAction('最近使用'); section.setEnabled(False)
        for path in recent[:8]:
            action = menu.addAction(Path(path).name)
            action.setToolTip(path); action.setCheckable(True); action.setChecked(path == self.preferences['document'])
            action.triggered.connect(lambda checked=False, selected=path: self.select_document(selected))
        menu.popup(self.document_button.mapToGlobal(self.document_button.rect().bottomLeft()))
        self.document_menu = menu
        return menu

    def choose_document(self, create):
        picker = QFileDialog.getSaveFileName if create else QFileDialog.getOpenFileName
        path, _ = picker(self, '新建随记文档' if create else '选择随记文档', self.preferences['document'], '随记 HTML 文档 (*.html)')
        if path:
            if create and not Path(path).suffix:
                path += '.html'
            try:
                self.select_document(path)
            except Exception as error:
                QMessageBox.warning(self, '无法选择文档', str(error))

    def select_document(self, path):
        path = str(Path(path).expanduser().absolute())
        if Path(path).suffix.lower() != '.html':
            raise ValueError('请选择 .html 文件。')
        if Path(path).exists():
            core.validate_document(Path(path).read_text(encoding='utf-8-sig'))
        previous = copy.deepcopy(self.preferences)
        self.preferences['document'] = path
        self.preferences['recent'] = [path] + [p for p in self.preferences['recent'] if p != path][:7]
        try:
            core.write_json(self.settings_path, self.preferences)
        except Exception:
            self.preferences = previous
            raise
        self.update_document(); self.persist_draft(); self.set_status('本次随记将保存到：' + Path(path).name)

    def open_document(self):
        from PyQt5.QtGui import QDesktopServices
        path = Path(self.preferences['document'])
        if path.is_file():
            if not QDesktopServices.openUrl(QUrl.fromLocalFile(str(path))):
                self.set_status('无法打开默认浏览器。', True)
        else:
            self.set_status('保存第一条随记后，即可打开文档')

    def is_modal_open(self):
        return QApplication.activeModalWidget() is not None

    @staticmethod
    def validate_shortcuts(values):
        keys = [QKeySequence(value) for value in values]
        if any(key.isEmpty() or key.count() != 1 for key in keys):
            raise ValueError('每项请输入单组有效快捷键。')
        normalized = [key.toString(QKeySequence.PortableText) for key in keys]
        if len(set(normalized)) != 3 or any(x in ('Ctrl+Return', 'Ctrl+Enter') for x in normalized):
            raise ValueError('各项快捷键不能重复，Ctrl+Enter 保留用于保存。')
        from .platform_linux import shortcut_binding
        if '<' not in shortcut_binding(normalized[0]):
            raise ValueError('全局快捷键至少需要一个修饰键。')
        return normalized

    def bind_local_shortcuts(self):
        values = self.validate_shortcuts([self.preferences[k] for k in ('show_shortcut', 'close_shortcut', 'capture_shortcut')])
        for handle in self.shortcut_handles:
            handle.setEnabled(False); handle.deleteLater()
        self.shortcut_handles = []
        for sequence, callback in ((values[1], self.save_and_hide), (values[2], self.capture), ('Ctrl+Return', self.save_and_hide), ('Ctrl+Enter', self.save_and_hide)):
            handle = QShortcut(QKeySequence(sequence), self); handle.setContext(Qt.WindowShortcut); handle.setAutoRepeat(False); handle.activated.connect(callback)
            self.shortcut_handles.append(handle)

    def show_settings(self):
        if self.capturing or self.busy or self.is_modal_open():
            return
        self.show_note(); SettingsDialog(self).exec_(); self.editor.setFocus()

    def apply_settings(self, values, start_at_login, silent_startup):
        values = self.validate_shortcuts(values)
        previous = copy.deepcopy(self.preferences); previous_startup = self.autostart.snapshot(); old_shortcut = None
        try:
            if self.integrations:
                old_shortcut = self.shortcut_backend.install(values[0])
            self.autostart.set_enabled(start_at_login)
            self.preferences.update(dict(zip(('show_shortcut', 'close_shortcut', 'capture_shortcut'), values)))
            self.preferences.update(start_at_login=start_at_login, silent_startup=silent_startup)
            core.write_json(self.settings_path, self.preferences)
        except Exception as error:
            self.preferences = previous
            failures = []
            try:
                self.autostart.restore(previous_startup)
            except Exception as rollback:
                failures.append(str(rollback))
            if old_shortcut is not None:
                try:
                    self.shortcut_backend.restore(old_shortcut)
                except Exception as rollback:
                    failures.append(str(rollback))
            if failures:
                raise RuntimeError('设置保存失败，部分系统设置未能还原：' + '; '.join(failures)) from error
            raise
        self.bind_local_shortcuts(); self.update_document()
        if self.tray:
            self.tray.setToolTip('随记 · ' + self.preferences['show_shortcut'])

    def capture(self):
        if self.busy or self.capturing or self.is_modal_open():
            return
        self.persist_draft(); self.capture_cursor = QTextCursor(self.editor.textCursor()); self.capturing = True; self.hide()
        QTimer.singleShot(220, self._request_capture)

    def _request_capture(self):
        try:
            if self.portal is None:
                self.portal = self.portal_factory()
            self.capture_timer.start(); self.portal.start(self.capture_finished)
        except Exception as error:
            self.capture_finished(None, str(error))

    def capture_finished(self, uri=None, error=None):
        self.capture_timer.stop(); self.capturing = False; self.show_note()
        try:
            if error:
                raise ValueError(error)
            if uri:
                url = QUrl(uri)
                if not url.isLocalFile() or url.host() not in ('', 'localhost'):
                    raise ValueError('系统返回了无法读取的截图位置。')
                image = QImage(url.toLocalFile())
                self.editor.setTextCursor(self.capture_cursor); self.editor.insert_image(image); self.persist_draft()
                self.set_status('截图已插入 · 关闭窗口即可保存')
            else:
                self.set_status('已取消截图')
        except Exception as failure:
            self.set_status('截图失败：' + str(failure), True)

    def capture_timeout(self):
        if self.portal:
            self.portal.cancel()
        self.set_status('截图请求已超时，请重试。', True)
