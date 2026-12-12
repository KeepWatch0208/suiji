# 随记 v0.3.0

本次同时提供 Windows 版与 Ubuntu GNOME 预览版，使用兼容的单文件 HTML 保存图文随记。

| 下载文件 | 平台 | 应用版本 |
| --- | --- | --- |
| suiji-Windows-0.2.1.zip | Windows 10 / 11 x64 | 0.2.1 |
| suiji_0.3.0_all.deb | Ubuntu 24.04 GNOME 为主要适配目标 | 0.3.0 预览版 |

## 功能

- 全局快捷键呼出轻量浮窗，粘贴文字、链接和图片。
- 截图时隐藏输入框，完成后插入本次随记。
- 关闭时按呼出时间追加保存，图片嵌入 HTML，无外部图片目录。
- 选择保存文档、自定义快捷键、草稿恢复、开机自启和静默启动。
- macOS 风格浅色界面、圆角文档选择菜单与 SJ 字母图标。

## Windows

解压后运行 `随记.exe`，请保留同目录的 `随记.exe.config`。需要 .NET Framework 4.8。

默认快捷键：`Ctrl+Alt+N` 呼出，`Esc` 保存并收起，`Ctrl+Shift+S` 截图。更新前请从托盘退出旧版，再替换程序文件。开启自启时应保持程序所在目录固定。

## Ubuntu

在下载目录运行：

```sh
sudo apt install ./suiji_0.3.0_all.deb
```

安装后从应用列表打开“随记”。依赖由 Ubuntu 软件仓库安装；GNOME 快捷键通过系统自定义快捷键接入，截图通过桌面 Screenshot Portal 接入。非 GNOME 桌面需要手动绑定 `suiji --toggle`。

## 验证范围

Windows 版已验证全局快捷键、真实区域截图、关闭保存、托盘及草稿恢复；本次界面更新也完成了窗口预览和保存回归检查。

Ubuntu 版完成了 30 项自动检查、Qt 窗口流程、单实例通信及 Debian 包结构校验，其中 GNOME 配置和截图响应使用受控测试替身。**尚未在 Ubuntu 实机验证 apt 安装、截图授权和 Wayland 窗口聚焦。** Linux 版属于预览版本。

`SHA256SUMS.txt` 提供两个安装包的 SHA-256 校验值。完整源码及构建方式见仓库 README。
