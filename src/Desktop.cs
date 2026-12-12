using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Suiji
{
    public sealed class Shortcut
    {
        public uint Modifiers;
        public Key Key;
        public static Shortcut Parse(string text, bool global)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 48) throw new FormatException("请输入不超过 48 个字符的快捷键组合。");
            var result = new Shortcut();
            string[] parts = text.Replace(" ", "").Split('+');
            if (parts.Length == 0) throw new FormatException("快捷键不能为空。");
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].ToLowerInvariant())
                {
                    case "ctrl": case "control": result.Modifiers |= 2; break;
                    case "alt": result.Modifiers |= 1; break;
                    case "shift": result.Modifiers |= 4; break;
                    case "win": result.Modifiers |= 8; break;
                    default: throw new FormatException("修饰键支持 Ctrl、Alt、Shift、Win。");
                }
            }
            string name = parts[parts.Length - 1];
            if (name.Equals("esc", StringComparison.OrdinalIgnoreCase)) name = "Escape";
            if (name.Length == 1 && Char.IsDigit(name[0])) name = "D" + name;
            Key key;
            if (!Enum.TryParse<Key>(name, true, out key) || !Enum.IsDefined(typeof(Key), key) || key == Key.None || key == Key.System ||
                key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
                throw new FormatException("请输入有效按键，例如 Ctrl+Alt+N 或 Escape。");
            if (global && result.Modifiers == 0) throw new FormatException("全局唤起快捷键至少需要一个修饰键。");
            result.Key = key;
            return result;
        }
        public bool Matches(KeyEventArgs args)
        {
            var mods = Keyboard.Modifiers;
            uint value = ((mods & ModifierKeys.Alt) != 0 ? 1u : 0u) | ((mods & ModifierKeys.Control) != 0 ? 2u : 0u) |
                ((mods & ModifierKeys.Shift) != 0 ? 4u : 0u) | ((mods & ModifierKeys.Windows) != 0 ? 8u : 0u);
            return value == Modifiers && (args.Key == Key.System ? args.SystemKey : args.Key) == Key;
        }
        public bool SameAs(Shortcut other) { return Modifiers == other.Modifiers && Key == other.Key; }
    }

    internal static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out NativePoint point);
        [DllImport("gdi32.dll", EntryPoint = "DeleteObject")] internal static extern bool DeleteGdiObject(IntPtr obj);
        internal struct NativePoint { public int X; public int Y; }
        internal const int HotkeyId = 0x51A1;
        internal const int ShowMessage = 0x8001;
    }

    public static class EditorContent
    {
        public static bool HasContent(FlowDocument document)
        {
            if (!String.IsNullOrWhiteSpace(new TextRange(document.ContentStart, document.ContentEnd).Text)) return true;
            return HasImage(document.Blocks);
        }
        private static bool HasImage(BlockCollection blocks)
        {
            foreach (Block block in blocks)
            {
                var p = block as Paragraph;
                var section = block as Section;
                var container = block as BlockUIContainer;
                if (p != null && HasImage(p.Inlines)) return true;
                if (section != null && HasImage(section.Blocks)) return true;
                if (container != null && container.Child is Image) return true;
            }
            return false;
        }
        private static bool HasImage(InlineCollection inlines)
        {
            foreach (Inline inline in inlines)
            {
                var container = inline as InlineUIContainer;
                var span = inline as Span;
                if (container != null && container.Child is Image) return true;
                if (span != null && HasImage(span.Inlines)) return true;
            }
            return false;
        }
        public static List<ContentPart> Read(FlowDocument doc)
        {
            var parts = new List<ContentPart>();
            ReadBlocks(doc.Blocks, parts);
            if (parts.Count > 0 && parts[parts.Count - 1].Kind == "text") parts[parts.Count - 1].Value = parts[parts.Count - 1].Value.TrimEnd('\r', '\n');
            return parts;
        }
        private static void Text(List<ContentPart> parts, string value)
        {
            if (parts.Count > 0 && parts[parts.Count - 1].Kind == "text") parts[parts.Count - 1].Value += value;
            else parts.Add(ContentPart.Text(value));
        }
        private static void ReadBlocks(BlockCollection blocks, List<ContentPart> parts)
        {
            foreach (Block block in blocks)
            {
                var p = block as Paragraph;
                var section = block as Section;
                var container = block as BlockUIContainer;
                var list = block as System.Windows.Documents.List;
                if (p != null) { ReadInlines(p.Inlines, parts); Text(parts, "\n"); }
                else if (section != null) ReadBlocks(section.Blocks, parts);
                else if (container != null) { ReadImage(container.Child as Image, parts); Text(parts, "\n"); }
                else if (list != null) foreach (ListItem item in list.ListItems) ReadBlocks(item.Blocks, parts);
            }
        }
        private static void ReadInlines(InlineCollection inlines, List<ContentPart> parts)
        {
            foreach (Inline inline in inlines)
            {
                var run = inline as Run;
                var span = inline as Span;
                var container = inline as InlineUIContainer;
                if (run != null) Text(parts, run.Text);
                else if (inline is LineBreak) Text(parts, "\n");
                else if (span != null) ReadInlines(span.Inlines, parts);
                else if (container != null) ReadImage(container.Child as Image, parts);
            }
        }
        private static void ReadImage(Image image, List<ContentPart> parts)
        {
            if (image == null || !(image.Source is BitmapSource)) return;
            parts.Add(ContentPart.Image(ToPng(image.Source as BitmapSource)));
        }
        public static string ToPng(BitmapSource source)
        {
            using (var stream = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                encoder.Save(stream);
                return Convert.ToBase64String(stream.ToArray());
            }
        }
        public static BitmapSource FromPng(string value)
        {
            using (var stream = new MemoryStream(Convert.FromBase64String(value)))
            {
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
                return image;
            }
        }
        public static void InsertImage(RichTextBox editor, BitmapSource source)
        {
            if (source.PixelWidth > 20000 || source.PixelHeight > 20000 || (long)source.PixelWidth * source.PixelHeight > 80000000)
                throw new InvalidDataException("图片过大，请选择不超过 8000 万像素的图片。");
            editor.Selection.Text = "";
            TextPointer position = editor.CaretPosition.GetInsertionPosition(LogicalDirection.Forward);
            if (position == null || position.Paragraph == null)
            {
                var paragraph = new Paragraph(); editor.Document.Blocks.Add(paragraph); position = paragraph.ContentStart;
            }
            var image = new Image { Source = source, Width = Math.Min(416, source.Width), Stretch = Stretch.Uniform, Margin = new Thickness(0, 8, 0, 8) };
            var inline = new InlineUIContainer(image, position) { BaselineAlignment = BaselineAlignment.Center };
            editor.CaretPosition = inline.ElementEnd;
            editor.Focus();
        }
        public static void Restore(RichTextBox editor, List<ContentPart> parts)
        {
            editor.Document = NewDocument(); editor.CaretPosition = editor.Document.ContentStart;
            foreach (var part in parts)
            {
                if (part.Kind == "image") InsertImage(editor, FromPng(part.Value));
                else InsertText(editor, part.Value);
            }
        }
        public static void InsertText(RichTextBox editor, string text)
        {
            editor.Selection.Text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            editor.CaretPosition = editor.Selection.End;
        }
        public static FlowDocument NewDocument()
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 14, LineHeight = 25 };
            doc.Blocks.Add(new Paragraph { Margin = new Thickness(0, 0, 0, 6) });
            return doc;
        }
    }
}
