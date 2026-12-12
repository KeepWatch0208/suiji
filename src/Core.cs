using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Suiji
{
    [DataContract]
    public sealed class ContentPart
    {
        [DataMember] public string Kind = "text";
        [DataMember] public string Value = "";
        public static ContentPart Text(string value) { return new ContentPart { Value = value }; }
        public static ContentPart Image(string png) { return new ContentPart { Kind = "image", Value = png }; }
    }

    [DataContract]
    public sealed class Note
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public DateTimeOffset TriggeredAt = DateTimeOffset.Now;
        [DataMember] public string DocumentPath = "";
        [DataMember] public List<ContentPart> Parts = new List<ContentPart>();
        public bool HasContent { get { return Parts.Any(p => p.Kind == "image" || !String.IsNullOrWhiteSpace(p.Value)); } }
    }

    [DataContract]
    public sealed class Preferences
    {
        [DataMember] public string DocumentPath = "";
        [DataMember] public List<string> RecentDocuments = new List<string>();
        [DataMember] public string ShowShortcut = "Ctrl+Alt+N";
        [DataMember] public string CloseShortcut = "Escape";
        [DataMember] public string CaptureShortcut = "Ctrl+Shift+S";
        [DataMember] public bool StartAtLogin;
        [DataMember] public bool SilentStartup;
        public void Remember(string path)
        {
            DocumentPath = path;
            RecentDocuments.RemoveAll(p => String.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            RecentDocuments.Insert(0, path);
            if (RecentDocuments.Count > 8) RecentDocuments.RemoveRange(8, RecentDocuments.Count - 8);
        }
    }

    public static class JsonFile
    {
        public static T Read<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            using (var stream = File.OpenRead(path)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
        public static void Write<T>(string path, T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                AtomicFile.Write(path, stream.ToArray());
            }
        }
    }

    public static class AtomicFile
    {
        public static void Write(string path, byte[] bytes)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    // No desktop dependencies here: the same document contract can be used on Linux.
    public static class HtmlStore
    {
        public const string Signature = "<meta name=\"generator\" content=\"Suiji/1\">";
        public const string EndMarker = "<!-- suiji:entries:end -->";
        public static string Escape(string value)
        {
            return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }
        public static string RenderText(string text)
        {
            var result = new StringBuilder();
            int offset = 0;
            foreach (Match match in Regex.Matches(text, @"https?://[^\s<>""']+", RegexOptions.IgnoreCase))
            {
                string url = match.Value.TrimEnd('.', ',', ';', '!', '?', ')', ']', '，', '。', '；', '！', '）', '】');
                result.Append(Escape(text.Substring(offset, match.Index - offset)));
                result.Append("<a href=\"").Append(Escape(url)).Append("\" target=\"_blank\" rel=\"noopener noreferrer\">").Append(Escape(url)).Append("</a>");
                offset = match.Index + url.Length;
            }
            return result.Append(Escape(text.Substring(offset))).ToString();
        }
        public static string RenderEntry(Note note)
        {
            if (!Regex.IsMatch(note.Id, "^[a-f0-9]{32}$")) throw new InvalidDataException("记录编号无效。");
            var html = new StringBuilder();
            html.Append("<article data-suiji-id=\"").Append(note.Id).Append("\"><header><span class=\"dot\"></span><time datetime=\"")
                .Append(note.TriggeredAt.ToString("o", CultureInfo.InvariantCulture)).Append("\">")
                .Append(note.TriggeredAt.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)).Append("</time></header><div class=\"content\">");
            foreach (var part in note.Parts)
            {
                if (part.Kind == "text") html.Append(RenderText(part.Value));
                else if (part.Kind == "image")
                {
                    byte[] bytes = Convert.FromBase64String(part.Value);
                    byte[] pngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };
                    if (bytes.Length < 8 || !bytes.Take(8).SequenceEqual(pngSignature)) throw new InvalidDataException("图片不是有效的 PNG。");
                    html.Append("<img alt=\"随记图片\" loading=\"lazy\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(bytes)).Append("\">");
                }
                else throw new InvalidDataException("未知的内容类型。");
            }
            return html.Append("</div></article>\n").ToString();
        }
        public static string CreateDocument(string title)
        {
            return "<!doctype html>\n<html lang=\"zh-CN\"><head><meta charset=\"utf-8\">\n" + Signature +
                "\n<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"referrer\" content=\"no-referrer\">" +
                "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\">" +
                "<title>" + Escape(title) + " · 随记</title><style>" +
                "*{box-sizing:border-box}body{margin:0;background:#f5f4f1;color:#30332f;font:16px/1.8 -apple-system,BlinkMacSystemFont,'Segoe UI','Microsoft YaHei',sans-serif}" +
                "main{max-width:820px;margin:60px auto;padding:0 24px 60px}.brand{font-size:12px;letter-spacing:3px;color:#89917e}h1{font-size:30px;font-weight:600;margin:10px 0 36px}" +
                "article{background:#fff;border:1px solid #e8e8e1;border-radius:16px;margin:20px 0;padding:24px 28px;break-inside:avoid}" +
                "header{display:flex;align-items:center;gap:9px;color:#8c9187;font-size:12px;margin-bottom:16px}.dot{width:6px;height:6px;background:#839376;border-radius:50%}" +
                ".content{white-space:pre-wrap;overflow-wrap:anywhere}.content img{display:block;max-width:100%;height:auto;border-radius:8px;margin:12px 0}a{color:#536f50}" +
                "@media(max-width:600px){main{margin:28px auto;padding:0 14px}article{padding:18px}}@media print{body{background:white}main{margin:0;max-width:none}article{border-color:#ddd}}" +
                "</style></head><body><main><div class=\"brand\">SUIJI / 随记</div><h1>" + Escape(title) + "</h1>\n" + EndMarker + "\n</main></body></html>\n";
        }
        public static bool ContainsEntry(string path, string id)
        {
            if (!File.Exists(path)) return false;
            string html = File.ReadAllText(path, Encoding.UTF8);
            return html.Contains(Signature) && html.Contains("data-suiji-id=\"" + id + "\"");
        }
        public static bool Append(string path, Note note)
        {
            if (!note.HasContent) return false;
            if (!String.Equals(Path.GetExtension(path), ".html", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请选择 .html 文档。");
            path = Path.GetFullPath(path);
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace("-", "");
            using (var mutex = new Mutex(false, "Local\\Suiji.Document." + hash))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(8)); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("文档正在被另一个随记窗口写入，请重试。");
                    string html = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : CreateDocument(Path.GetFileNameWithoutExtension(path));
                    int end = html.IndexOf(EndMarker, StringComparison.Ordinal);
                    if (!html.Contains(Signature) || end < 0 || end != html.LastIndexOf(EndMarker, StringComparison.Ordinal))
                        throw new InvalidDataException("这个 HTML 不是随记文档，或文档结构已被修改。请新建随记文档，原文件不会被改动。");
                    if (html.Contains("data-suiji-id=\"" + note.Id + "\"")) return false;
                    html = html.Insert(end, RenderEntry(note));
                    AtomicFile.Write(path, new UTF8Encoding(false).GetBytes(html));
                    return true;
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }
    }
}
