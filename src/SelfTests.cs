using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Suiji
{
    internal static class SelfTests
    {
        private static readonly List<string> results = new List<string>();
        private static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception(description); results.Add("PASS " + description);
        }
        private static void Throws(Action action, string description)
        {
            bool threw = false; try { action(); } catch { threw = true; } Check(threw, description);
        }
        internal static BitmapSource TestImage()
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(231, 237, 222)), null, new Rect(0, 0, 800, 320), 14, 14);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(181, 196, 157)), null, new Point(650, 90), 80, 80);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(203, 214, 184)), null, new Point(110, 320), 150, 150);
                var text = new FormattedText("把灵感留在此刻", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 32, new SolidColorBrush(Color.FromRgb(70, 88, 56)), 1.0);
                dc.DrawText(text, new Point(50, 98));
                var sub = new FormattedText("SUIJI  /  随记", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 14, new SolidColorBrush(Color.FromRgb(115, 133, 101)), 1.0);
                dc.DrawText(sub, new Point(52, 167));
            }
            var image = new RenderTargetBitmap(800, 320, 96, 96, PixelFormats.Pbgra32); image.Render(visual); image.Freeze(); return image;
        }
        internal static int Run(string directory)
        {
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, "图文测试-" + Guid.NewGuid().ToString("N") + ".html");
                var note = new Note { TriggeredAt = new DateTimeOffset(2026, 12, 12, 14, 35, 0, TimeSpan.FromHours(8)) };
                note.Parts.Add(ContentPart.Text("中文 <script>alert('x')</script>\nhttps://example.com?q=1&n=2。\n"));
                note.Parts.Add(ContentPart.Image(EditorContent.ToPng(TestImage())));
                note.Parts.Add(ContentPart.Text("\n图片之后的文字"));
                Check(HtmlStore.Append(path, note), "first entry creates an HTML document");
                string first = File.ReadAllText(path);
                Check(first.Contains("2026/12/12 14:35"), "trigger time displayed to minute");
                Check(first.Contains("&lt;script&gt;") && !first.Contains("<script>"), "pasted markup remains escaped text");
                Check(first.Contains("href=\"https://example.com?q=1&amp;n=2\""), "URLs become escaped clickable links");
                Check(first.Contains("data:image/png;base64,"), "PNG is embedded in the single HTML file");
                Check(first.IndexOf("图片之后") > first.IndexOf("data:image/png"), "mixed text and image ordering is preserved");
                Check(!HtmlStore.Append(path, note) && File.ReadAllText(path) == first, "retrying the same entry cannot duplicate it");
                var second = new Note(); second.Parts.Add(ContentPart.Text("第二条")); HtmlStore.Append(path, second);
                string two = File.ReadAllText(path);
                Check(two.Contains("第二条") && two.IndexOf(note.Id) < two.IndexOf(second.Id), "next entry is appended after previous content");
                var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(delegate
                {
                    var concurrent = new Note(); concurrent.Parts.Add(ContentPart.Text("concurrent-" + i)); HtmlStore.Append(path, concurrent);
                })).ToArray();
                Task.WaitAll(tasks);
                string concurrentHtml = File.ReadAllText(path);
                Check(Enumerable.Range(0, 8).All(i => concurrentHtml.Contains("concurrent-" + i)), "concurrent saves do not lose entries");
                string alien = Path.Combine(directory, "other-" + Guid.NewGuid().ToString("N") + ".html"); File.WriteAllText(alien, "<html>other document</html>");
                Throws(delegate { HtmlStore.Append(alien, note); }, "unrecognized HTML is rejected");
                Check(File.ReadAllText(alien) == "<html>other document</html>", "unrecognized document remains untouched");
                Throws(delegate { HtmlStore.Append(path + ".txt", note); }, "non HTML destination is rejected");
                var empty = new Note(); empty.Parts.Add(ContentPart.Text(" \n"));
                Check(!HtmlStore.Append(path, empty), "empty notes do not create entries");
                string json = Path.Combine(directory, "draft.json"); note.DocumentPath = path; JsonFile.Write(json, note);
                var restored = JsonFile.Read<Note>(json);
                Check(restored.Id == note.Id && restored.TriggeredAt == note.TriggeredAt && restored.Parts[1].Value == note.Parts[1].Value && restored.DocumentPath == path, "draft restores identity, time, destination, and image");
                JsonFile.Write(json, second); Check(JsonFile.Read<Note>(json).Id == second.Id, "atomic replacement updates existing draft");
                var editor = new RichTextBox { Document = EditorContent.NewDocument() };
                EditorContent.Restore(editor, note.Parts);
                var roundTrip = EditorContent.Read(editor.Document);
                Check(roundTrip.Count(p => p.Kind == "image") == 1 && String.Concat(roundTrip.Where(p => p.Kind == "text").Select(p => p.Value)).Contains("图片之后"), "editor restores mixed image and text without dropping content");
                Check(roundTrip[0].Value == note.Parts[0].Value && roundTrip.Last().Value == note.Parts.Last().Value, "editor roundtrip preserves line breaks and content order");
                Check(Shortcut.Parse("Ctrl+Alt+N", true).Modifiers == 3, "global shortcut modifiers parse correctly");
                Check(Shortcut.Parse("Esc", false).Key == System.Windows.Input.Key.Escape, "Escape close shortcut is supported");
                Throws(delegate { Shortcut.Parse("N", true); }, "unmodified global key is rejected");
                Throws(delegate { Shortcut.Parse("Ctrl+Banana", true); }, "invalid shortcut is rejected");
                Int32Rect pixels = CaptureSession.PixelRect(new Rect(10, 20, 100, 80), 960, 540, 1920, 1080);
                Check(pixels.X == 20 && pixels.Y == 40 && pixels.Width == 200 && pixels.Height == 160, "screenshot crop maps logical to physical pixels");
                Check(CaptureSession.PixelRect(new Rect(0, 0, 960, 540), 960, 540, 1920, 1080).Width == 1920, "full monitor screenshot crop stays in bounds");
                results.Add("ALL " + results.Count + " CHECKS PASSED");
                File.WriteAllLines(Path.Combine(directory, "results.txt"), results, Encoding.UTF8); return 0;
            }
            catch (Exception error) { results.Add("FAIL " + error); File.WriteAllLines(Path.Combine(directory, "results.txt"), results, Encoding.UTF8); return 1; }
        }
    }

    internal static class UiTests
    {
        internal static void Render(Window window, string path)
        {
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        internal static int Preview(string path)
        {
            path = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(path));
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var app = new DesktopApp(Path.Combine(Path.GetDirectoryName(path), "preview-data"), true);
            app.Window.Loaded += async delegate
            {
                try
                {
                    await Task.Delay(250); Render(app.Window, path);
                    var menu = app.ShowDocumentMenu(); await Task.Delay(140);
                    RenderMenu(app.Window, menu, Path.Combine(Path.GetDirectoryName(path), "preview-document-menu.png")); menu.IsOpen = false;
                    app.Prefs.RecentDocuments.Add(app.Prefs.DocumentPath);
                    app.Prefs.RecentDocuments.Add(Path.Combine(app.DataDirectory, "项目灵感.html"));
                    menu = app.ShowDocumentMenu(); await Task.Delay(140);
                    RenderMenu(app.Window, menu, Path.Combine(Path.GetDirectoryName(path), "preview-document-menu-recent.png")); menu.IsOpen = false;
                    EditorContent.InsertText(app.Editor, "把零散的想法，慢慢收集起来。\n\n");
                    EditorContent.InsertImage(app.Editor, SelfTests.TestImage());
                    EditorContent.InsertText(app.Editor, "\nhttps://example.com/inspiration");
                    await Task.Delay(200); Render(app.Window, Path.Combine(Path.GetDirectoryName(path), "preview-content.png"));
                    var settings = new SettingsWindow(app.Window, app.Prefs); settings.Show();
                    await Task.Delay(150); Render(settings, Path.Combine(Path.GetDirectoryName(path), "preview-settings.png")); settings.Close();
                    app.ForceCloseForTest(); application.Shutdown(0);
                }
                catch (Exception error) { File.WriteAllText(path + ".error.txt", error.ToString()); app.ForceCloseForTest(); application.Shutdown(1); }
            };
            return application.Run(app.Window);
        }
        private static void RenderMenu(Window owner, ContextMenu menu, string path)
        {
            owner.UpdateLayout(); menu.UpdateLayout();
            var windowImage = new RenderTargetBitmap((int)Math.Ceiling(owner.ActualWidth), (int)Math.Ceiling(owner.ActualHeight), 96, 96, PixelFormats.Pbgra32); windowImage.Render(owner);
            var menuImage = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32); menuImage.Render(menu);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(windowImage, new Rect(0, 0, owner.ActualWidth, owner.ActualHeight));
                Point position = owner.PointFromScreen(menu.PointToScreen(new Point(0, 0)));
                dc.DrawImage(menuImage, new Rect(position.X, position.Y, menu.ActualWidth, menu.ActualHeight));
            }
            var result = new RenderTargetBitmap(windowImage.PixelWidth, windowImage.PixelHeight, 96, 96, PixelFormats.Pbgra32); result.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(result));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        internal static int Smoke(string directory)
        {
            directory = Path.GetFullPath(directory); Directory.CreateDirectory(directory);
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var app = new DesktopApp(Path.Combine(directory, "app-data"), true);
            string path = Path.Combine(directory, "实际窗口保存-" + Guid.NewGuid().ToString("N") + ".html");
            app.Prefs.DocumentPath = path;
            app.Window.Loaded += async delegate
            {
                var log = new List<string>();
                try
                {
                    await Task.Delay(200);
                    app.CreateTray(); log.Add("PASS application icon and system tray initialize successfully");
                    EditorContent.InsertText(app.Editor, "来自真实窗口的中文随记\nhttps://example.com\n");
                    EditorContent.InsertImage(app.Editor, SelfTests.TestImage());
                    app.PersistDraft();
                    if (!File.Exists(Path.Combine(app.DataDirectory, "draft.json"))) throw new Exception("draft did not persist");
                    log.Add("PASS live window edits persist a recoverable draft");
                    Render(app.Window, Path.Combine(directory, "window-before-save.png"));
                    if (!await app.SaveAndHide()) throw new Exception("window save failed");
                    if (app.Window.IsVisible || !File.ReadAllText(path).Contains("data:image/png;base64,")) throw new Exception("save/hide or inline image failed");
                    log.Add("PASS live window saves mixed contents and hides");
                    if (File.Exists(Path.Combine(app.DataDirectory, "draft.json"))) throw new Exception("draft was not cleared after commit");
                    log.Add("PASS committed draft is cleared");
                    app.Show(); await Task.Delay(100);
                    if (app.Current.HasContent) throw new Exception("next session is not empty");
                    log.Add("PASS next trigger opens an empty note");
                    string beforeEmptyClose = File.ReadAllText(path);
                    await app.SaveAndHide();
                    if (File.ReadAllText(path) != beforeEmptyClose) throw new Exception("empty close added entry");
                    log.Add("PASS closing an empty window does not append a record");
                    app.Show(); EditorContent.InsertText(app.Editor, "关闭按钮保存验证");
                    app.Window.Close(); await Task.Delay(350);
                    if (app.Window.IsVisible || !File.ReadAllText(path).Contains("关闭按钮保存验证")) throw new Exception("native closing event did not save");
                    log.Add("PASS native window close appends contents and hides");
                    app.ForceCloseForTest();
                    string recoveryRoot = Path.Combine(directory, "recovery-data"); Directory.CreateDirectory(recoveryRoot);
                    var recoveryNote = new Note { DocumentPath = path, TriggeredAt = new DateTimeOffset(2026, 12, 12, 16, 20, 0, TimeSpan.FromHours(8)) };
                    recoveryNote.Parts.Add(ContentPart.Text("重启后恢复的草稿\n"));
                    recoveryNote.Parts.Add(ContentPart.Image(EditorContent.ToPng(SelfTests.TestImage())));
                    JsonFile.Write(Path.Combine(recoveryRoot, "draft.json"), recoveryNote);
                    app = new DesktopApp(recoveryRoot, true); app.Window.Show(); await Task.Delay(120);
                    if (app.Current.Id != recoveryNote.Id || app.Current.TriggeredAt != recoveryNote.TriggeredAt || !EditorContent.Read(app.Editor.Document).Any(p => p.Kind == "image")) throw new Exception("restart did not restore mixed draft");
                    log.Add("PASS app restart restores pending text, image, destination, and original trigger time");
                    app.ForceCloseForTest();
                    HtmlStore.Append(path, recoveryNote);
                    app = new DesktopApp(recoveryRoot, true); app.Window.Show(); await Task.Delay(120);
                    if (app.Current.Id == recoveryNote.Id || EditorContent.HasContent(app.Editor.Document)) throw new Exception("already committed draft was restored");
                    log.Add("PASS restart ignores stale draft already committed to HTML");
                    File.WriteAllLines(Path.Combine(directory, "results.txt"), log); app.ForceCloseForTest(); application.Shutdown(0);
                }
                catch (Exception error) { log.Add("FAIL " + error); File.WriteAllLines(Path.Combine(directory, "results.txt"), log); app.ForceCloseForTest(); application.Shutdown(1); }
            };
            return application.Run(app.Window);
        }
    }
}
