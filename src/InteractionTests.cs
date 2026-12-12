using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Suiji
{
    // These tests send input only to our own focused test windows. The system clipboard is not modified.
    internal static class InteractionTests
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        private static async Task Press(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero); await Task.Delay(35); keybd_event(key, 0, 2, UIntPtr.Zero);
        }
        private static async Task Chord(byte key)
        {
            keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 0, UIntPtr.Zero);
            await Press(key);
            keybd_event(0x12, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }
        private static void Check(bool value, string message, List<string> log)
        {
            if (!value) throw new Exception(message); log.Add("PASS " + message);
        }
        internal static int Run(string directory)
        {
            directory = Path.GetFullPath(directory); Directory.CreateDirectory(directory);
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var app = new DesktopApp(Path.Combine(directory, "app-data"), true);
            var log = new List<string>();
            string document = Path.Combine(directory, "交互验证-" + Guid.NewGuid().ToString("N") + ".html");
            app.Prefs.DocumentPath = document;
            Window target = null;
            Native.NativePoint originalCursor; Native.GetCursorPos(out originalCursor);
            application.Startup += async delegate
            {
                int exit = 0;
                try
                {
                    app.Prefs.SilentStartup = true;
                    int visibleTransitions = 0;
                    app.Window.IsVisibleChanged += delegate { if (app.Window.IsVisible) visibleTransitions++; };
                    app.Start(false); await Task.Delay(120);
                    Check(!app.Window.IsVisible && visibleTransitions == 0, "silent launch keeps note hidden before global hotkey registration", log);
                    IntPtr hwnd = new WindowInteropHelper(app.Window).Handle;
                    byte key = 0x79; // F10, with Ctrl+Alt. Try another function key if already occupied.
                    bool registered = false;
                    for (; key <= 0x7B; key++)
                        if (Native.RegisterHotKey(hwnd, Native.HotkeyId, 3 | 0x4000, key)) { registered = true; break; }
                    if (!registered) log.Add("Hotkey Win32 error=" + Marshal.GetLastWin32Error() + ", hwnd=" + hwnd.ToInt64());
                    Check(registered, "native global hotkey registers successfully", log);
                    await app.SaveAndHide();
                    await Chord(key); await Task.Delay(250);
                    Check(app.Window.IsVisible, "global keypress opens hidden window", log);
                    var text = new DataObject(DataFormats.UnicodeText, "粘贴文字与链接\nhttps://example.com\n");
                    app.Editor.RaiseEvent(new DataObjectPastingEventArgs(text, false, DataFormats.UnicodeText));
                    var image = new DataObject(DataFormats.Bitmap, SelfTests.TestImage());
                    app.Editor.RaiseEvent(new DataObjectPastingEventArgs(image, false, DataFormats.Bitmap));
                    Check(EditorContent.Read(app.Editor.Document).Any(p => p.Kind == "image") && EditorContent.Read(app.Editor.Document).Any(p => p.Value.Contains("粘贴文字")), "paste route inserts mixed text, links, and image", log);
                    await Chord(key); await Task.Delay(350);
                    Check(!app.Window.IsVisible && File.ReadAllText(document).Contains("粘贴文字"), "global keypress saves and hides active window", log);
                    await Chord(key); await Task.Delay(250);
                    EditorContent.InsertText(app.Editor, "截图前的文字\n");
                    string noteId = app.Current.Id;
                    DateTimeOffset triggeredAt = app.Current.TriggeredAt;
                    // A solid test window makes the selected pixels deterministic and keeps unrelated desktop content out of artifacts.
                    var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    target = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 400, Height = 240, Left = bounds.Left + 100, Top = bounds.Top + 100,
                        Background = new SolidColorBrush(Color.FromRgb(64, 138, 116)), Topmost = true, ShowInTaskbar = false };
                    target.Show();
                    Native.SetWindowPos(new WindowInteropHelper(target).Handle, new IntPtr(-1), bounds.Left + 100, bounds.Top + 100, 400, 240, 0x0040);
                    await Task.Delay(120);
                    Task captureTask = app.Capture();
                    await Task.Delay(550);
                    Check(!app.Window.IsVisible && application.Windows.OfType<CaptureWindow>().Any(), "capture hides note window and presents monitor overlays", log);
                    int x = bounds.Left + 140, y = bounds.Top + 150;
                    SetCursorPos(x, y); await Task.Delay(70);
                    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); await Task.Delay(70);
                    SetCursorPos(x + 200, y + 100); await Task.Delay(90);
                    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                    Task completed = await Task.WhenAny(captureTask, Task.Delay(2500));
                    if (completed != captureTask) { await Press(0x1B); throw new Exception("capture selection did not complete"); }
                    await captureTask;
                    Check(app.Window.IsVisible && app.Current.Id == noteId && app.Current.TriggeredAt == triggeredAt, "capture restores the same note and trigger time", log);
                    var parts = EditorContent.Read(app.Editor.Document);
                    var captured = EditorContent.FromPng(parts.First(p => p.Kind == "image").Value);
                    Check(captured.PixelWidth == 200 && captured.PixelHeight == 100, "physical region selection returns a 200 by 100 image", log);
                    var rgba = new FormatConvertedBitmap(captured, PixelFormats.Bgra32, null, 0);
                    var pixel = new byte[4]; rgba.CopyPixels(new Int32Rect(100, 50, 1, 1), pixel, 4, 0);
                    Check(Math.Abs(pixel[0] - 116) <= 1 && Math.Abs(pixel[1] - 138) <= 1 && Math.Abs(pixel[2] - 64) <= 1, "capture contains original screen pixels without dark selection overlay", log);
                    using (var stream = File.Create(Path.Combine(directory, "captured-region.png")))
                    { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(captured)); encoder.Save(stream); }
                    int partCount = parts.Count;
                    Task canceledCapture = app.Capture(); await Task.Delay(550); await Press(0x1B);
                    if (await Task.WhenAny(canceledCapture, Task.Delay(2000)) != canceledCapture) throw new Exception("Escape did not cancel screenshot");
                    await canceledCapture;
                    Check(app.Window.IsVisible && EditorContent.Read(app.Editor.Document).Count == partCount && app.Current.Id == noteId, "Escape cancels screenshot and preserves draft", log);
                    target.Close(); target = null;
                    await Press(0x1B); await Task.Delay(350);
                    Check(!app.Window.IsVisible && File.ReadAllText(document).Contains("截图前的文字"), "configured Escape shortcut saves and hides note", log);
                }
                catch (Exception error) { log.Add("FAIL " + error); exit = 1; }
                finally
                {
                    // Always release synthetic modifier/button state, even on a failed assertion.
                    keybd_event(0x12, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero);
                    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); SetCursorPos(originalCursor.X, originalCursor.Y);
                    foreach (var overlay in application.Windows.OfType<CaptureWindow>().ToArray()) overlay.Close();
                    if (target != null) target.Close();
                    File.WriteAllLines(Path.Combine(directory, "results.txt"), log);
                    app.ForceCloseForTest(); application.Shutdown(exit);
                }
            };
            return application.Run();
        }
    }
}
