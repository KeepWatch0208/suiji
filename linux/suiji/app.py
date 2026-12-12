# SPDX-License-Identifier: GPL-3.0-or-later
import argparse
import hashlib
import json
import os
from pathlib import Path
import sys

from . import __version__


def main(argv=None):
    parser = argparse.ArgumentParser(description='随记：随手记录，关闭即保存。')
    parser.add_argument('--version', action='version', version='Suiji ' + __version__)
    parser.add_argument('--data-dir', type=Path)
    parser.add_argument('--silent', action='store_true', help='本次启动仅驻留托盘')
    parser.add_argument('--autostart', action='store_true', help=argparse.SUPPRESS)
    parser.add_argument('--toggle', action='store_true', help='呼出随记，已激活时保存并收起')
    parser.add_argument('--quit', action='store_true', help='保存并退出已有实例')
    parser.add_argument('--no-integrations', action='store_true', help='诊断模式，不配置系统快捷键')
    parser.add_argument('--preview', type=Path, help=argparse.SUPPRESS)
    args = parser.parse_args(argv)

    from PyQt5.QtCore import Qt, QLockFile, QTimer
    from PyQt5.QtNetwork import QLocalServer, QLocalSocket
    from PyQt5.QtWidgets import QApplication, QMessageBox
    from .ui import MainWindow

    QApplication.setAttribute(Qt.AA_EnableHighDpiScaling, True)
    QApplication.setAttribute(Qt.AA_UseHighDpiPixmaps, True)
    application = QApplication(['suiji'])
    application.setApplicationName('suiji'); application.setApplicationDisplayName('随记')
    application.setDesktopFileName('io.github.suiji')
    application.setQuitOnLastWindowClosed(False)
    if args.preview:
        return preview(application, args.preview)
    default_dir = Path(os.environ.get('XDG_DATA_HOME', str(Path.home() / '.local' / 'share'))) / 'suiji'
    data_dir = (args.data_dir or default_dir).expanduser().absolute()
    data_dir.mkdir(parents=True, exist_ok=True)
    lock = QLockFile(str(data_dir / 'instance.lock')); lock.setStaleLockTime(0)
    name = 'suiji-' + hashlib.sha256(str(data_dir).encode('utf-8')).hexdigest()[:24]
    if not lock.tryLock(100):
        if lock.error() != QLockFile.LockFailedError:
            message = '无法锁定随记数据目录，请确认具有写入权限：' + str(data_dir)
            print(message, file=sys.stderr)
            QMessageBox.critical(None, '随记', message)
            return 1
        if args.autostart or args.silent:
            return 0
        socket = QLocalSocket(); socket.connectToServer(name)
        if not socket.waitForConnected(2500):
            QMessageBox.warning(None, '随记', '已有随记实例尚未就绪，请稍后重试。')
            return 1
        mode = 'quit' if args.quit else ('toggle' if args.toggle else 'show')
        payload = {'mode': mode, 'startup_id': os.environ.get('DESKTOP_STARTUP_ID', ''), 'activation_token': os.environ.get('XDG_ACTIVATION_TOKEN', '')}
        socket.write((json.dumps(payload) + '\n').encode('utf-8')); socket.flush(); socket.waitForBytesWritten(1000); socket.disconnectFromServer()
        return 0
    if args.quit:
        lock.unlock()
        return 0
    QLocalServer.removeServer(name)
    server = QLocalServer(); server.setSocketOptions(QLocalServer.UserAccessOption)
    if not server.listen(name):
        lock.unlock(); QMessageBox.critical(None, '随记', '无法创建随记通信端点：' + server.errorString())
        return 1
    window = MainWindow(data_dir, custom_dir=data_dir if args.data_dir else None, integrations=not args.no_integrations)
    clients = set()

    def accept():
        client = server.nextPendingConnection()
        clients.add(client); client.buffered = b''

        def receive():
            client.buffered += bytes(client.readAll())
            if len(client.buffered) > 8192:
                client.abort()
                return
            if b'\n' not in client.buffered:
                return
            try:
                message = json.loads(client.buffered.split(b'\n', 1)[0].decode('utf-8'))
                # Preserve compositor activation information when a GNOME keybinding launches the helper instance.
                for key, env in (('startup_id', 'DESKTOP_STARTUP_ID'), ('activation_token', 'XDG_ACTIVATION_TOKEN')):
                    if message.get(key):
                        os.environ[env] = message[key]
                mode = message.get('mode')
                if mode == 'toggle':
                    window.toggle()
                elif mode == 'quit':
                    window.quit_app()
                elif mode == 'show':
                    window.show_note()
            except (ValueError, UnicodeError, TypeError):
                pass
            client.disconnectFromServer()

        client.readyRead.connect(receive)
        client.disconnected.connect(lambda: (clients.discard(client), client.deleteLater()))
        if client.bytesAvailable():
            receive()

    server.newConnection.connect(accept)
    application.aboutToQuit.connect(window.flush_on_shutdown)
    def handle_error(kind, value, tb):
        import traceback
        window.persist_draft()
        with (data_dir / 'error.log').open('a', encoding='utf-8') as stream:
            traceback.print_exception(kind, value, tb, file=stream)
        window.set_status('出现错误，内容已尽量保留到草稿：' + str(value), True)
    sys.excepthook = handle_error
    QTimer.singleShot(0, lambda: window.start(silent=args.silent or (window.preferences['silent_startup'] and not args.toggle)))
    try:
        return application.exec_()
    finally:
        server.close(); QLocalServer.removeServer(name); lock.unlock()


def preview(application, directory):
    from PyQt5.QtCore import QTimer
    from PyQt5.QtGui import QImage, QColor, QPainter, QFont
    from PyQt5.QtWidgets import QApplication
    from .ui import MainWindow, SettingsDialog
    from .platform_linux import Autostart
    directory = directory.absolute(); directory.mkdir(parents=True, exist_ok=True)
    window = MainWindow(directory / 'data', integrations=False, autostart_backend=Autostart(directory / 'config'))
    window.start(no_tray=True)

    def capture_menu():
        window.open_document_menu()
        QTimer.singleShot(150, capture_menu_image)

    def capture_menu_image():
        pixmap = window.grab()
        painter = QPainter(pixmap)
        menu = window.document_menu
        painter.drawPixmap(window.mapFromGlobal(menu.pos()), menu.grab()); painter.end()
        pixmap.save(str(directory / 'document-menu.png')); menu.hide()
        window.editor.insertPlainText('把零散的想法，慢慢收集起来。\n\n')
        image = QImage(800, 260, QImage.Format_ARGB32); image.fill(QColor('#e7edde'))
        painter = QPainter(image); painter.setPen(QColor('#465838')); painter.setFont(QFont('Microsoft YaHei UI', 22)); painter.drawText(42, 132, '把灵感留在此刻'); painter.end()
        window.editor.insert_image(image); window.editor.insertPlainText('\nhttps://example.com/inspiration')
        QTimer.singleShot(100, finish)

    def finish():
        window.grab().save(str(directory / 'content.png'))
        settings = SettingsDialog(window); settings.show(); settings.adjustSize(); QApplication.processEvents()
        settings.grab().save(str(directory / 'settings.png')); settings.reject()
        window.quitting = True; window.close(); application.quit()

    def begin():
        window.grab().save(str(directory / 'empty.png')); capture_menu()
    QTimer.singleShot(220, begin)
    return application.exec_()


if __name__ == '__main__':
    sys.exit(main())
