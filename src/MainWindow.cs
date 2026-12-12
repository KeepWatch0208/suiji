using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Suiji
{
    public sealed class DesktopApp
    {
        internal Window Window;
        internal RichTextBox Editor;
        internal Preferences Prefs;
        internal Note Current;
        internal string DataDirectory;
        private string settingsPath, draftPath;
        private TextBlock documentLabel, status;
        private FrameworkElement placeholder;
        private Brush documentButtonBackground;
        private DispatcherTimer draftTimer;
        private Forms.NotifyIcon tray;
        private System.Drawing.Icon trayIcon;
        private HwndSource source;
        private bool loading, busy, capturing, quitting, expanded, ready;
        private bool hotkeyRegistered;
        private int hotkeyError;
        private Shortcut showShortcut, closeShortcut, captureShortcut;
        private CaptureSession capture;
        private readonly bool testMode;
        private readonly IStartupRegistration startupRegistration;
        private string startupWarning;

        public DesktopApp(string dataDirectory, bool testing) : this(dataDirectory, testing, null) { }
        internal DesktopApp(string dataDirectory, bool testing, IStartupRegistration registration)
        {
            DataDirectory = dataDirectory; testMode = testing;
            startupRegistration = registration ?? (testing ? null : new StartupRegistration());
            Directory.CreateDirectory(dataDirectory);
            settingsPath = Path.Combine(dataDirectory, "settings.json"); draftPath = Path.Combine(dataDirectory, "draft.json");
            try { Prefs = JsonFile.Read<Preferences>(settingsPath); }
            catch (Exception e) { startupWarning = "设置文件读取失败，已使用默认设置。原文件仍然保留。\n" + e.Message; }
            if (Prefs == null) Prefs = new Preferences();
            if (startupRegistration != null)
            {
                try { Prefs.StartAtLogin = startupRegistration.ReadCommand() != null; }
                catch (Exception e) { startupWarning = "无法读取开机自启状态：" + e.Message; }
            }
            if (Prefs.RecentDocuments == null) Prefs.RecentDocuments = new List<string>();
            if (String.IsNullOrWhiteSpace(Prefs.DocumentPath))
                Prefs.DocumentPath = Path.Combine(testing ? dataDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "随记", "随记.html");
            try { showShortcut = Shortcut.Parse(Prefs.ShowShortcut, true); closeShortcut = Shortcut.Parse(Prefs.CloseShortcut, false); captureShortcut = Shortcut.Parse(Prefs.CaptureShortcut, false); }
            catch { Prefs.ShowShortcut = "Ctrl+Alt+N"; Prefs.CloseShortcut = "Escape"; Prefs.CaptureShortcut = "Ctrl+Shift+S";
                showShortcut = Shortcut.Parse(Prefs.ShowShortcut, true); closeShortcut = Shortcut.Parse(Prefs.CloseShortcut, false); captureShortcut = Shortcut.Parse(Prefs.CaptureShortcut, false); }
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Suiji.MainWindow.xaml")) Window = (Window)XamlReader.Load(stream);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Suiji.AppIcon.ico"))
                Window.Icon = new System.Windows.Media.Imaging.IconBitmapDecoder(stream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.Last();
            Editor = Find<RichTextBox>("Editor"); placeholder = Find<FrameworkElement>("Placeholder");
            documentLabel = Find<TextBlock>("DocumentLabel"); status = Find<TextBlock>("StatusLabel");
            documentButtonBackground = Find<Button>("DocumentButton").Background;
            loading = true; Editor.Document = EditorContent.NewDocument();
            Current = new Note { DocumentPath = Prefs.DocumentPath };
            try
            {
                Note draft = JsonFile.Read<Note>(draftPath);
                if (draft != null && draft.HasContent)
                {
                    if (!String.IsNullOrEmpty(draft.DocumentPath) && HtmlStore.ContainsEntry(draft.DocumentPath, draft.Id))
                    {
                        try { File.Delete(draftPath); } catch { startupWarning = "上次内容已经写入文档，旧草稿暂时无法清理。"; }
                    }
                    else
                    {
                        Current = draft; EditorContent.Restore(Editor, draft.Parts);
                        if (!String.IsNullOrEmpty(draft.DocumentPath)) Prefs.DocumentPath = draft.DocumentPath;
                        SetStatus("已恢复上次未保存的草稿", false);
                    }
                }
            }
            catch (Exception e) { startupWarning = "草稿无法恢复，原文件已保留。请先备份：\n" + draftPath + "\n" + e.Message; }
            loading = false;
            UpdateDocumentLabel(); UpdatePlaceholder();
            draftTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            draftTimer.Tick += delegate { draftTimer.Stop(); PersistDraft(); };
            Editor.TextChanged += delegate { UpdatePlaceholder(); if (!loading) { draftTimer.Stop(); draftTimer.Start(); SetStatus("关闭窗口时，自动保存本次随记", false); } };
            DataObject.AddPastingHandler(Editor, Paste);
            Editor.PreviewDragOver += delegate(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Editor.PreviewDrop += Drop;
            Find<Button>("CloseDot").Click += async delegate { await SaveAndHide(); };
            Find<Button>("HideDot").Click += async delegate { await SaveAndHide(); };
            Find<Button>("SaveButton").Click += async delegate { await SaveAndHide(); };
            Find<Button>("CaptureButton").Click += async delegate { await Capture(); };
            Find<Button>("SettingsButton").Click += delegate { ShowSettings(); };
            Find<Button>("DocumentButton").Click += delegate { ShowDocumentMenu(); };
            Find<Button>("OpenDocumentButton").Click += delegate { OpenDocument(); };
            Find<Button>("ExpandDot").Click += delegate { expanded = !expanded; Window.Width = expanded ? 720 : 540; Window.Height = expanded ? 620 : 456; KeepOnScreen(); };
            Find<FrameworkElement>("DragArea").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is System.Windows.Shapes.Shape || e.OriginalSource is Border) return;
                if (e.ButtonState == MouseButtonState.Pressed) { try { Window.DragMove(); } catch (InvalidOperationException) { } }
            };
            Window.PreviewKeyDown += KeyDown;
            Window.Closing += Closing;
            Window.SourceInitialized += delegate
            {
                source = HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle); source.AddHook(MessageHook);
                if (!testMode) { hotkeyRegistered = Register(showShortcut); if (!hotkeyRegistered) startupWarning = HotkeyFailure() + "\n仍可通过托盘图标打开随记，并在设置中更换快捷键。"; }
            };
            Window.Loaded += delegate
            {
                if (ready) return; ready = true; KeepOnScreen(); Editor.Focus();
                if (!testMode) CreateTray();
                if (!String.IsNullOrEmpty(startupWarning)) Window.Dispatcher.BeginInvoke(new Action(delegate { MessageBox.Show(Window, startupWarning, "随记", MessageBoxButton.OK, MessageBoxImage.Information); }));
            };
            Window.Closed += delegate { Cleanup(); };
            Window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Application.Current.SessionEnding += delegate(object sender, SessionEndingCancelEventArgs e) { if (!SaveForShutdown()) e.Cancel = true; };
        }
        private T Find<T>(string name) where T : class { return Window.FindName(name) as T; }
        internal void Start(bool forceSilent)
        {
            // Create the HWND without showing the WPF window, so hotkeys work even before the first Show().
            new WindowInteropHelper(Window).EnsureHandle();
            CreateTray();
            if (forceSilent || Prefs.SilentStartup)
            {
                if (!Current.HasContent) { Window.IsVisibleChanged -= NextShow; Window.IsVisibleChanged += NextShow; }
            }
            else Window.Show();
        }
        private bool Register(Shortcut value)
        {
            bool result = Native.RegisterHotKey(new WindowInteropHelper(Window).Handle, Native.HotkeyId, value.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(value.Key));
            hotkeyError = result ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error(); return result;
        }
        private string HotkeyFailure()
        {
            return hotkeyError == 1409 ? "唤起快捷键已被其他程序占用。" : "系统无法注册全局快捷键：" + new Win32Exception(hotkeyError).Message;
        }
        private IntPtr MessageHook(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (message == 0x0312 && wparam.ToInt32() == Native.HotkeyId)
            {
                handled = true; if (!capturing && !busy) { if (Window.IsVisible && Window.IsActive && Window.OwnedWindows.Count == 0) { var task = SaveAndHide(); } else Show(); }
            }
            if (message == Native.ShowMessage) { Show(); handled = true; }
            return IntPtr.Zero;
        }
        internal void CreateTray()
        {
            if (tray != null) return;
            tray = new Forms.NotifyIcon { Text = "随记 · " + Prefs.ShowShortcut, Visible = true };
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Suiji.AppIcon.ico"))
                trayIcon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            tray.Icon = trayIcon;
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("写一条随记", null, delegate { Window.Dispatcher.Invoke(new Action(Show)); });
            menu.Items.Add("打开保存文档", null, delegate { Window.Dispatcher.Invoke(new Action(OpenDocument)); });
            menu.Items.Add("设置", null, delegate { Window.Dispatcher.Invoke(new Action(delegate { Show(); ShowSettings(); })); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("保存并退出随记", null, delegate { Window.Dispatcher.Invoke(new Action(async delegate { await Quit(); })); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Window.Dispatcher.Invoke(new Action(Show)); };
        }
        public void Show()
        {
            if (capturing || busy || Window.OwnedWindows.Count > 0) return;
            if (!Window.IsVisible) { Window.Show(); KeepOnScreen(); }
            Window.WindowState = WindowState.Normal; Window.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(Window).Handle);
            Window.Dispatcher.BeginInvoke(new Action(delegate { Editor.Focus(); Keyboard.Focus(Editor); }), DispatcherPriority.Input);
        }
        private void KeepOnScreen()
        {
            var bounds = SystemParameters.WorkArea;
            Window.Left = Math.Max(bounds.Left - 12, Math.Min(Window.Left, bounds.Right - Window.Width + 12));
            Window.Top = Math.Max(bounds.Top - 12, Math.Min(Window.Top, bounds.Bottom - Window.Height + 12));
        }
        private void UpdateDocumentLabel()
        {
            documentLabel.Text = Path.GetFileName(Prefs.DocumentPath);
            Find<Button>("DocumentButton").ToolTip = Prefs.DocumentPath;
            Find<Button>("CaptureButton").ToolTip = "区域截图（" + Prefs.CaptureShortcut + "）";
            Find<Button>("CloseDot").ToolTip = "保存并关闭（" + Prefs.CloseShortcut + "）";
        }
        private void UpdatePlaceholder()
        {
            placeholder.Visibility = EditorContent.HasContent(Editor.Document) ? Visibility.Collapsed : Visibility.Visible;
        }
        private void SetStatus(string text, bool error)
        {
            status.Text = text; status.ToolTip = text;
            status.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(error ? "#B35E50" : "#9AA38D"));
        }
        private Note Snapshot()
        {
            Current.DocumentPath = Prefs.DocumentPath; Current.Parts = EditorContent.Read(Editor.Document); return Current;
        }
        internal void PersistDraft()
        {
            if (loading || busy) return;
            try
            {
                var note = Snapshot();
                if (note.HasContent) JsonFile.Write(draftPath, note);
                else if (File.Exists(draftPath)) File.Delete(draftPath);
            }
            catch (Exception error) { SetStatus("草稿暂存失败：" + error.Message, true); }
        }
        internal async Task<bool> SaveAndHide()
        {
            if (busy || capturing || Window.OwnedWindows.Count > 0) return false;
            draftTimer.Stop();
            Note note = Snapshot();
            if (!note.HasContent) { if (!ClearDraft()) return false; Window.Hide(); ResetNote(); return true; }
            busy = true; Editor.IsReadOnly = true; SetStatus("正在保存…", false);
            try
            {
                // Durably save the draft before attempting to commit the HTML.
                JsonFile.Write(draftPath, note);
                await Task.Run(delegate { HtmlStore.Append(note.DocumentPath, note); });
                ClearDraft();
                Window.Hide(); ResetNote(); return true;
            }
            catch (Exception error)
            {
                SetStatus("保存失败，内容已保留：" + error.Message, true);
                MessageBox.Show(Window, "本次内容仍在输入框中。\n\n" + error.Message + "\n\n可在左上角选择其他保存位置后重试。", "暂时无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            finally { busy = false; Editor.IsReadOnly = false; }
        }
        private bool ClearDraft()
        {
            try { if (File.Exists(draftPath)) File.Delete(draftPath); return true; }
            catch (Exception error) { SetStatus("草稿清理失败：" + error.Message, true); return false; }
        }
        private void ResetNote()
        {
            loading = true; Current = new Note { DocumentPath = Prefs.DocumentPath };
            Editor.Document = EditorContent.NewDocument(); loading = false;
            UpdatePlaceholder(); SetStatus("关闭窗口时，自动保存本次随记", false);
            // The trigger time is set when the next hidden window is shown.
            Window.IsVisibleChanged -= NextShow; Window.IsVisibleChanged += NextShow;
        }
        private void NextShow(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (Window.IsVisible) { Current.TriggeredAt = DateTimeOffset.Now; Window.IsVisibleChanged -= NextShow; }
        }
        private void Closing(object sender, CancelEventArgs e)
        {
            if (quitting) return;
            e.Cancel = true;
            Window.Dispatcher.BeginInvoke(new Action(async delegate { await SaveAndHide(); }));
        }
        internal async Task Quit()
        {
            if (capturing) return;
            if (await SaveAndHide()) { quitting = true; Window.Close(); Application.Current.Shutdown(); }
        }
        private bool SaveForShutdown()
        {
            if (busy) return false;
            try
            {
                var note = Snapshot(); if (note.HasContent) { JsonFile.Write(draftPath, note); HtmlStore.Append(note.DocumentPath, note); ClearDraft(); }
                return true;
            }
            catch { PersistDraft(); return false; }
        }
        private void Cleanup()
        {
            if (capture != null) capture.Cancel();
            draftTimer.Stop();
            if (source != null) { Native.UnregisterHotKey(source.Handle, Native.HotkeyId); source.RemoveHook(MessageHook); }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (trayIcon != null) trayIcon.Dispose();
        }
        private async void KeyDown(object sender, KeyEventArgs e)
        {
            if (Window.OwnedWindows.Count > 0) return;
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; await SaveAndHide(); }
            else if (closeShortcut.Matches(e)) { e.Handled = true; await SaveAndHide(); }
            else if (captureShortcut.Matches(e)) { e.Handled = true; await Capture(); }
        }
        private void Paste(object sender, DataObjectPastingEventArgs e)
        {
            e.CancelCommand();
            if (busy || capturing) return;
            try
            {
                if (e.DataObject.GetDataPresent(DataFormats.Bitmap))
                {
                    var image = e.DataObject.GetData(DataFormats.Bitmap) as System.Windows.Media.Imaging.BitmapSource;
                    if (image == null) image = Clipboard.GetImage();
                    if (image != null) EditorContent.InsertImage(Editor, image);
                }
                else if (e.DataObject.GetDataPresent(DataFormats.FileDrop)) InsertFiles((string[])e.DataObject.GetData(DataFormats.FileDrop));
                else if (e.DataObject.GetDataPresent(DataFormats.UnicodeText)) EditorContent.InsertText(Editor, (string)e.DataObject.GetData(DataFormats.UnicodeText));
                else if (e.DataObject.GetDataPresent(DataFormats.Text)) EditorContent.InsertText(Editor, (string)e.DataObject.GetData(DataFormats.Text));
                else SetStatus("请粘贴文字、链接或图片", false);
            }
            catch (Exception error) { SetStatus("粘贴失败，请重试：" + error.Message, true); }
        }
        private void Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (busy || capturing) return;
            try { if (e.Data.GetDataPresent(DataFormats.FileDrop)) InsertFiles((string[])e.Data.GetData(DataFormats.FileDrop)); }
            catch (Exception error) { SetStatus("插入失败：" + error.Message, true); }
        }
        private void InsertFiles(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                if (!new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
                { SetStatus("仅支持图片文件；链接请复制为文字粘贴", true); continue; }
                var image = new System.Windows.Media.Imaging.BitmapImage(); image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; image.UriSource = new Uri(path); image.EndInit(); image.Freeze();
                EditorContent.InsertImage(Editor, image);
            }
        }
        internal async Task Capture()
        {
            if (busy || capturing || Window.OwnedWindows.Count > 0) return;
            capturing = true; PersistDraft(); Window.Hide();
            try
            {
                await Task.Delay(200);
                capture = new CaptureSession();
                var image = await capture.Start();
                Window.Show(); Window.Activate();
                if (image != null) { EditorContent.InsertImage(Editor, image); PersistDraft(); SetStatus("截图已插入 · 关闭窗口即可保存", false); }
                else SetStatus("已取消截图", false);
            }
            catch (Exception error) { Window.Show(); SetStatus("截图失败：" + error.Message, true); }
            finally { capture = null; capturing = false; Editor.Focus(); }
        }
        internal ContextMenu ShowDocumentMenu()
        {
            if (busy || capturing) return null;
            var button = Find<Button>("DocumentButton");
            var menu = new ContextMenu { Style = (Style)Window.Resources["DocumentMenu"], PlacementTarget = button, Placement = PlacementMode.Bottom, HorizontalOffset = -12, VerticalOffset = -5 };
            var create = DocumentMenuItem("新建随记文档…", "M2,0 L8,0 L12,4 L12,14 L2,14 Z M8,0 L8,4 L12,4 M7,7 L7,11 M5,9 L9,9");
            create.Click += delegate { ChooseDocument(true); }; menu.Items.Add(create);
            var open = DocumentMenuItem("选择已有文档…", "M1,4 L1,1 L6,1 L8,3 L14,3 L14,5 M1,5 L15,5 L12,13 L0,13 Z");
            open.Click += delegate { ChooseDocument(false); }; menu.Items.Add(open);
            if (Prefs.RecentDocuments.Count > 0)
            {
                menu.Items.Add(new Separator { Style = (Style)Window.Resources["DocumentMenuDivider"] });
                menu.Items.Add(new Separator { Style = (Style)Window.Resources["DocumentMenuSection"] });
            }
            foreach (string path in Prefs.RecentDocuments)
            {
                string selected = path;
                var item = DocumentMenuItem(Path.GetFileName(path), "M2,0 L8,0 L12,4 L12,14 L2,14 Z M8,0 L8,4 L12,4 M5,8 L9,8 M5,11 L9,11");
                var label = new StackPanel();
                label.Children.Add(new TextBlock { Text = Path.GetFileName(path), MaxWidth = 205, TextTrimming = TextTrimming.CharacterEllipsis });
                label.Children.Add(new TextBlock { Text = Path.GetDirectoryName(path), MaxWidth = 205, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 10, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9DA68F")), Margin = new Thickness(0, 3, 0, 0) });
                item.Header = label; item.ToolTip = path; item.IsCheckable = true;
                item.IsChecked = String.Equals(path, Prefs.DocumentPath, StringComparison.OrdinalIgnoreCase);
                item.Click += delegate { SelectDocument(selected); }; menu.Items.Add(item);
            }
            button.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E5ECDC"));
            Find<FrameworkElement>("DocumentChevron").RenderTransform = new RotateTransform(180);
            menu.Closed += delegate
            {
                if (Object.ReferenceEquals(button.ContextMenu, menu))
                { button.Background = documentButtonBackground; Find<FrameworkElement>("DocumentChevron").RenderTransform = Transform.Identity; }
            };
            button.ContextMenu = menu;
            menu.IsOpen = true;
            return menu;
        }
        private MenuItem DocumentMenuItem(string title, string icon)
        {
            return new MenuItem { Header = new TextBlock { Text = title }, Style = (Style)Window.Resources["DocumentMenuItem"], Icon = new System.Windows.Shapes.Path {
                Data = Geometry.Parse(icon), Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#859477")), StrokeThickness = 1.1,
                Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Stretch = Stretch.Uniform } };
        }
        private void ChooseDocument(bool create)
        {
            if (create)
            {
                var picker = new SaveFileDialog { Title = "新建随记文档", Filter = "随记 HTML 文档 (*.html)|*.html", FileName = "随记.html", AddExtension = true, DefaultExt = ".html", OverwritePrompt = true };
                if (picker.ShowDialog(Window) == true)
                {
                    // An existing file is never truncated, even if the picker asks about replacement.
                    SelectDocument(picker.FileName);
                }
            }
            else
            {
                var picker = new OpenFileDialog { Title = "选择已有随记文档", Filter = "随记 HTML 文档 (*.html)|*.html", CheckFileExists = true };
                if (picker.ShowDialog(Window) == true) SelectDocument(picker.FileName);
            }
        }
        private void SelectDocument(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string content = File.ReadAllText(path);
                    if (!content.Contains(HtmlStore.Signature) || !content.Contains(HtmlStore.EndMarker)) throw new InvalidDataException("请选择由随记创建的 HTML 文档，或新建一个文件。");
                }
                string previous = Prefs.DocumentPath;
                var previousRecent = new List<string>(Prefs.RecentDocuments);
                Prefs.Remember(path);
                try { JsonFile.Write(settingsPath, Prefs); }
                catch { Prefs.DocumentPath = previous; Prefs.RecentDocuments = previousRecent; throw; }
                UpdateDocumentLabel(); PersistDraft(); SetStatus("本次随记将保存到：" + Path.GetFileName(path), false);
            }
            catch (Exception error) { MessageBox.Show(Window, error.Message, "无法选择文档", MessageBoxButton.OK, MessageBoxImage.Information); }
        }
        private void OpenDocument()
        {
            try
            {
                if (!File.Exists(Prefs.DocumentPath)) { SetStatus("保存第一条随记后，即可打开文档", false); return; }
                Process.Start(new ProcessStartInfo(Prefs.DocumentPath) { UseShellExecute = true });
            }
            catch (Exception error) { SetStatus("无法打开文档：" + error.Message, true); }
        }
        private void ShowSettings()
        {
            if (busy || capturing || Window.OwnedWindows.Count > 0) return;
            var dialog = new SettingsWindow(Window, Prefs);
            dialog.Apply = ApplySettings;
            dialog.ShowDialog(); Editor.Focus();
        }
        internal void ApplySettings(string show, string close, string screenshot, bool startAtLogin, bool silentStartup)
            {
                Shortcut next = Shortcut.Parse(show, true), closing = Shortcut.Parse(close, false), shot = Shortcut.Parse(screenshot, false);
                var save = Shortcut.Parse("Ctrl+Enter", false);
                if (next.SameAs(closing) || next.SameAs(shot) || closing.SameAs(shot) || closing.SameAs(save) || shot.SameAs(save) || next.SameAs(save))
                    throw new FormatException("各项快捷键不能相同，Ctrl+Enter 保留为保存快捷键。");
                string oldShow = Prefs.ShowShortcut, oldClose = Prefs.CloseShortcut, oldCapture = Prefs.CaptureShortcut;
                bool oldStart = Prefs.StartAtLogin, oldSilent = Prefs.SilentStartup;
                string oldCommand = startupRegistration == null ? null : startupRegistration.ReadCommand();
                string customDirectory = String.Equals(Path.GetFullPath(DataDirectory), Path.GetFullPath(LaunchOptions.DefaultDataDirectory), StringComparison.OrdinalIgnoreCase) ? null : DataDirectory;
                string nextCommand = startAtLogin ? StartupRegistration.BuildCommand(Assembly.GetExecutingAssembly().Location, customDirectory) : null;
                bool startupWritten = false;
                bool wasRegistered = hotkeyRegistered;
                if (!testMode)
                {
                    Native.UnregisterHotKey(new WindowInteropHelper(Window).Handle, Native.HotkeyId);
                    if (!Register(next)) { string reason = HotkeyFailure(); hotkeyRegistered = Register(showShortcut); throw new InvalidOperationException(reason); }
                    hotkeyRegistered = true;
                }
                try
                {
                    if (startupRegistration != null && !String.Equals(oldCommand, nextCommand, StringComparison.Ordinal))
                    { startupRegistration.WriteCommand(nextCommand); startupWritten = true; }
                    Prefs.ShowShortcut = show; Prefs.CloseShortcut = close; Prefs.CaptureShortcut = screenshot;
                    Prefs.StartAtLogin = startAtLogin; Prefs.SilentStartup = silentStartup;
                    JsonFile.Write(settingsPath, Prefs);
                }
                catch (Exception error)
                {
                    Prefs.ShowShortcut = oldShow; Prefs.CloseShortcut = oldClose; Prefs.CaptureShortcut = oldCapture;
                    Prefs.StartAtLogin = oldStart; Prefs.SilentStartup = oldSilent;
                    if (!testMode) { Native.UnregisterHotKey(new WindowInteropHelper(Window).Handle, Native.HotkeyId); hotkeyRegistered = wasRegistered && Register(showShortcut); }
                    if (startupWritten)
                    {
                        try { startupRegistration.WriteCommand(oldCommand); }
                        catch (Exception rollback) { throw new InvalidOperationException("设置保存失败，开机自启状态也未能还原。请重新打开设置确认。\n" + error.Message + "\n" + rollback.Message, error); }
                    }
                    throw;
                }
                showShortcut = next; closeShortcut = closing; captureShortcut = shot;
                if (tray != null) tray.Text = "随记 · " + show;
                UpdateDocumentLabel();
            }
        internal void ForceCloseForTest() { quitting = true; Window.Close(); }
    }
}
