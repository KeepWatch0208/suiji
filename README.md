# 随记

Windows 与 Ubuntu 的轻量图文随记：全局快捷键呼出，粘贴文字、链接或图片，关闭时追加保存到单文件 HTML。

[下载 Windows / Ubuntu 安装包](https://github.com/KeepWatch0208/suiji-/releases/latest) · [Ubuntu 安装说明](linux/README.md)

| 平台 | 当前版本 | 下载文件 |
| --- | --- | --- |
| Windows 10 / 11 x64 | 0.2.1 | `suiji-Windows-0.2.1.zip` |
| Ubuntu GNOME（主要面向 24.04） | 0.3.0 预览版 | `suiji_0.3.0_all.deb` |

Ubuntu 版已完成代码、Qt 窗口流程和包结构检查，尚未在 Ubuntu 实机验证安装、截图授权与 Wayland 聚焦。详细验证范围见 [Release 说明](RELEASE_NOTES.md)。

## Windows 版

Ubuntu 版现位于 `linux/`，安装包是 `dist/suiji_0.3.0_all.deb`。安装与 Ubuntu 桌面适配说明见 [linux/README.md](linux/README.md)。

macOS 风格的小浮窗，随手收集文字、链接和图片，关闭时自动追加到单文件 HTML 文档。

0.2.1 更新：文档选择菜单改为圆角弹层，支持最近文档路径提示和选中标记；程序与系统托盘使用新的 SJ 字母图标。图标包含 16、20、24、32、40、48、64、128、256 像素版本，托盘直接读取内嵌图标。

## 运行

打开 `dist/随记.exe`。`随记.exe.config` 请与程序放在同一目录。

- 支持 Windows 10 / 11 x64，需要 .NET Framework 4.8；没有 Node、Rust、浏览器服务或第三方包依赖。
- 默认全局快捷键：**Ctrl+Alt+N**。窗口已经激活时，再按一次会保存并收起。
- **Escape**、红色关闭按钮、黄色收起按钮、**Alt+F4**、**Ctrl+Enter**和“保存并关闭”都会追加保存并隐藏浮窗。
- Enter 换行，Ctrl+V 粘贴文字、链接和图片，也支持拖入图片文件。图片以 PNG 内嵌保存，动图只保存静态帧。
- **Ctrl+Shift+S** 或“截图”进入区域截图。浮窗先隐藏，截图完成后恢复并插入到光标处。Esc / 右键取消截图。
- 点击左上角文档名称选择已有随记文档或新建文档。切换文档会更改当前未保存内容的目标文件，不会提前提交。
- 绿色按钮切换两种窗口大小；顶部空白处可拖动窗口。
- 齿轮设置唤起、关闭和截图快捷键。只有唤起键全局注册，其余快捷键在浮窗内生效。全局注册冲突时可从托盘打开设置。
- 设置中的“开机自启”在登录当前 Windows 用户后自动运行随记；“静默启动”让程序启动时仅驻留托盘，不弹出浮窗。两个选项分别保存，默认关闭；同时勾选即可开机后安静待命。
- 静默启动后仍可用全局快捷键或托盘图标打开随记；恢复的草稿也会保留到主动呼出。再次手动运行程序会唤起已有实例，自启重复启动不会弹窗。
- 点击系统托盘图标可重新打开；托盘菜单“保存并退出随记”会保存本次内容并结束进程。

默认文档是系统“文档”目录下的 `随记/随记.html`，第一次保存有内容的记录时才创建。HTML 可直接在 Windows 或 Ubuntu 的浏览器中离线打开、复制和分享。

## 数据与保存行为

- 每次呼出开始一条记录，以呼出时间 `yyyy/MM/dd HH:mm` 分隔；取消截图、窗口重新聚焦不会改变本次记录的时间。
- 文字、换行和图片的顺序保留；HTTP/HTTPS 链接在文档中可点击。粘贴网页时使用纯文字与剪贴板提供的图片，不保留任意网页排版或脚本。
- 图片直接内嵌 HTML，无外部图片目录，不会主动下载链接和远程图片。
- 从不覆盖其他来源的 HTML，仅向带有随记标记的文档追加记录；同一条记录重试保存不会重复追加。
- “追加”指文档内容在末尾新增。实现上先在同目录写临时文件并刷盘，再原子替换，因此每次需要写整个 HTML。大量图片会使文档变大，可自行按主题或月份切换文档。
- 输入停止约 650 毫秒后保存草稿。正式保存前也会先保存草稿。强制断电可能损失尚未暂存的最后几次输入。
- 设置和草稿存放于 `%LOCALAPPDATA%/Suiji/`。HTML 保存失败时窗口保留内容并提示更换目标；意外退出后的未提交草稿下次启动会恢复。
- 支持单实例，不需要管理员权限。仅在保存启动设置时更新当前用户的 `HKCU/Software/Microsoft/Windows/CurrentVersion/Run` 中的 `Suiji` 项；取消勾选后移除该项，其他程序的自启设置不受影响。
- 程序是便携版，启用自启前请将可执行文件放在固定位置。若移动了程序，需从新位置重新保存“开机自启”设置。Windows 自身的启动应用设置或组织策略仍可能禁止自启。

## 构建与检查

在项目目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

构建脚本使用 Windows 自带的 .NET Framework C# 编译器，不需要下载包。也可用 Visual Studio 的 .NET Framework 4.8 开发工具打开 `Suiji.Windows.csproj`。

```powershell
# 在 artifacts 目录生成真实 WPF 界面预览
.\dist\随记.exe --preview "$PWD\artifacts\preview-empty.png"
# 在隔离目录运行真实窗口保存、关闭与草稿检查
.\dist\随记.exe --smoke-test "$PWD\artifacts\smoke"
# 在普通桌面权限下测试真实全局快捷键、框选截图与取消（会临时移动鼠标）
.\dist\随记.exe --interaction-test "$PWD\artifacts\interaction"
# 启动设置、无闪现静默启动及保存失败回滚检查（不修改系统自启）
.\dist\随记.exe --startup-test "$PWD\artifacts\startup"
# 使用临时 HKCU 测试键验证注册表读写与删除，不接触真实 Run 键
.\dist\随记.exe --startup-registry-test "$PWD\artifacts\startup"
# 启动时将所有设置、草稿和默认文档限制在指定目录
.\dist\随记.exe --data-dir "$PWD\artifacts\manual"
# 本次启动临时静默，独立于保存的静默启动选项
.\dist\随记.exe --silent
```

测试入口是 GUI 程序，命令行调用会立即返回；如需等待结果，请使用 PowerShell `Start-Process -Wait -PassThru`。

## 平台边界

Windows 构建为 **Windows x64**。WPF 界面和 Win32 快捷键、截图实现只适用于 Windows，Windows 可执行文件不能在 Ubuntu 原生运行。Ubuntu 请使用独立的 `.deb` 构建。

Ubuntu 版使用 Python / Qt 5，已实现独立界面、托盘、图文输入、GNOME 快捷键配置与截图 Portal 适配，沿用 Windows 的 HTML 标记与图文记录格式。当前已在开发主机上验证保存逻辑、Qt 窗口流程、单实例通信与包结构；Ubuntu GNOME 的真实 D-Bus、Wayland 权限和安装后启动尚需实机验证。

当前截图支持在任意单个显示器内框选；暂不支持一次跨越不同显示器框选。缩放比例映射已做自动检查，混合 DPI 多显示器仍需在真实硬件上进一步验证。
