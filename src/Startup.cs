using System;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Suiji
{
    internal interface IStartupRegistration
    {
        string ReadCommand();
        void WriteCommand(string command);
    }

    // Only the current user's Suiji value is managed; no administrator privileges are needed.
    internal sealed class StartupRegistration : IStartupRegistration
    {
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private readonly string subkey;
        private readonly string name;
        internal StartupRegistration() : this(RunKey, "Suiji") { }
        internal StartupRegistration(string key, string valueName) { subkey = key; name = valueName; }
        public string ReadCommand()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(subkey, false))
                return key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        public void WriteCommand(string command)
        {
            if (command == null)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(subkey, true))
                    if (key != null) key.DeleteValue(name, false);
            }
            else
            {
                using (var key = Registry.CurrentUser.CreateSubKey(subkey)) key.SetValue(name, command, RegistryValueKind.String);
            }
        }
        internal static string QuoteArgument(string value)
        {
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') quoted.Append('\\', slashes * 2 + 1).Append(c);
                else quoted.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            return quoted.Append('\\', slashes * 2).Append('"').ToString();
        }
        internal static string BuildCommand(string executable, string dataDirectory)
        {
            string command = QuoteArgument(Path.GetFullPath(executable)) + " --autostart";
            if (!String.IsNullOrEmpty(dataDirectory)) command += " --data-dir " + QuoteArgument(Path.GetFullPath(dataDirectory));
            if (command.Length > 260) throw new InvalidOperationException("程序路径过长，无法设置开机自启。请将随记放到较短的固定路径后重试。");
            return command;
        }
    }

    internal sealed class LaunchOptions
    {
        internal static string DefaultDataDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Suiji"); } }
        internal string DataDirectory = DefaultDataDirectory;
        internal bool Autostart;
        internal bool ForceSilent;
        internal bool NotifyExisting { get { return !Autostart && !ForceSilent; } }
        internal static LaunchOptions Parse(string[] args)
        {
            var options = new LaunchOptions();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data-dir")
                {
                    if (++i >= args.Length || String.IsNullOrWhiteSpace(args[i])) throw new ArgumentException("--data-dir 后需要指定目录。");
                    options.DataDirectory = Path.GetFullPath(args[i]);
                }
                else if (args[i] == "--autostart") options.Autostart = true;
                else if (args[i] == "--silent") options.ForceSilent = true;
                else throw new ArgumentException("未知的启动参数：" + args[i]);
            }
            return options;
        }
    }
}
