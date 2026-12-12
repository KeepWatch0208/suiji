# 随记 · Ubuntu 版 0.3.0

适用于 Ubuntu 24.04 LTS 的 GNOME 桌面；同时面向 Ubuntu 22.04 LTS。包内是 Python 源码与桌面资源，架构为 `all`，可由对应架构的系统依赖运行，不包含 Windows 程序或 Windows 运行时。

## 安装

将 deb 文件放入当前终端目录后运行：

```sh
sudo apt install ./suiji_0.3.0_all.deb
```

请使用 apt 安装本地包，让系统同时安装依赖。依赖来自 Ubuntu 官方仓库的 universe 分区；如系统未启用 universe，可先执行 `sudo add-apt-repository universe` 和 `sudo apt update`。

安装后在应用列表找到“随记”，或运行 `suiji`。

## 使用

- 全局默认 Ctrl+Alt+N：呼出浮窗；已激活时再次按下，保存并收起。
- 输入文字、链接，Ctrl+V 粘贴图片，或拖入图片文件。文字与图片可以混排。
- 点击截图 / Ctrl+Shift+S：隐藏浮窗，打开系统截图界面，完成后自动插入。取消则恢复原草稿。
- Escape、Ctrl+Enter、红色关闭按钮、黄色收起按钮、系统关闭操作：追加到文档并收起。空内容不创建记录。
- 左上角选择或新建随记 HTML；默认是系统“文档”目录中的“随记/随记.html”。
- HTML 与 Windows 版的文档标记和记录格式兼容，可以互相复制并继续追加。图片以 PNG 内嵌，无图片附件目录。
- SJ 托盘菜单提供打开、设置和“保存并退出”。齿轮可修改快捷键、开机自启、静默启动。
- 开机自启与静默启动默认关闭；勾选并保存后生效。自启使用当前用户的 XDG autostart 文件，不需要管理员权限。
- 草稿和设置位于 `$XDG_DATA_HOME/suiji/`，未设置时为 `~/.local/share/suiji/`。输入暂停约 650 毫秒后暂存草稿；正式写入前再次暂存。
- 文档内容逻辑追加，实际采用同目录临时文件与原子替换，重试不会重复追加同一条记录。

## Ubuntu 桌面适配

Ubuntu GNOME 下，全局快捷键通过 GNOME 自定义快捷键配置，因此 X11 和 Wayland 使用同一个入口 `/usr/bin/suiji --toggle`。首次启动配置随记自己的快捷键项，保存设置时更新，不删除其他自定义快捷键。若组合已被占用，会显示提示，可更换组合。

截图使用 `org.freedesktop.portal.Screenshot`，会出现桌面系统提供的截图/权限界面。区域、窗口、整屏等选项以当前桌面实际提供的界面为准；Ubuntu 24.04 的接口不强制指定新版 portal 才有的 target 参数。

Ubuntu 默认的 AppIndicator 扩展提供系统托盘。包推荐安装 `gnome-shell-extension-appindicator`；其他 GNOME 环境若托盘不显示，需要在扩展应用中启用 Ubuntu AppIndicators。无法检测到托盘时，静默启动会显示窗口以便操作。

非 GNOME 桌面可使用编辑、保存和托盘功能，但不自动配置其快捷键；请在系统键盘设置添加命令 `suiji --toggle`。Wayland 的窗口置顶、定位和聚焦最终由桌面合成器决定。

## 卸载

```sh
sudo apt remove suiji
```

卸载保留用户 HTML、草稿和设置。若曾开启自启，可先在设置中关闭。也可删除用户自启文件 `~/.config/autostart/suiji.desktop`。系统自定义快捷键中的“随记”项也可在 Ubuntu 键盘设置中移除。

## 构建与检查

在仓库根目录运行 `python3 linux/build_deb.py`，不需要管理员权限或额外打包库。安装包携带完整运行源码，许可证见 `/usr/share/doc/suiji/copyright`。

```sh
PYTHONPATH=linux python3 -m unittest discover -s linux/tests -v
PYTHONPATH=linux python3 -m suiji.app --preview artifacts/linux-preview
dpkg-deb --info dist/suiji_0.3.0_all.deb
dpkg-deb --contents dist/suiji_0.3.0_all.deb
```

发布验证范围详见随包交付的验证说明。当前开发主机为 Windows；包结构、纯 Python 保存逻辑及 Qt 窗口流程可在这里验证，Ubuntu GNOME 的真实 D-Bus、Wayland 权限和安装后启动还需要在 Ubuntu 桌面实测。
