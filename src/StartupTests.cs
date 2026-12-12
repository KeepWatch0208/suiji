using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Suiji
{
    internal sealed class MemoryStartupRegistration : IStartupRegistration
    {
        internal string Command;
        internal bool DenyWrites;
        public string ReadCommand() { return Command; }
        public void WriteCommand(string command)
        {
            if (DenyWrites) throw new UnauthorizedAccessException("test: startup write denied");
            Command = command;
        }
    }

    internal static class StartupTests
    {
        private static void Check(bool condition, string message, List<string> log)
        {
            if (!condition) throw new Exception(message); log.Add("PASS " + message);
        }
        internal static int Run(string directory)
        {
            directory = Path.GetFullPath(directory); Directory.CreateDirectory(directory);
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var log = new List<string>();
            DesktopApp app = null;
            application.Startup += async delegate
            {
                int exit = 0;
                try
                {
                    string root = Path.Combine(directory, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
                    string settingsPath = Path.Combine(root, "settings.json");
                    File.WriteAllText(settingsPath, "{\"ShowShortcut\":\"Ctrl+Alt+N\",\"CloseShortcut\":\"Escape\",\"CaptureShortcut\":\"Ctrl+Shift+S\"}");
                    var registration = new MemoryStartupRegistration();
                    app = new DesktopApp(root, true, registration);
                    Check(!app.Prefs.StartAtLogin && !app.Prefs.SilentStartup, "old settings migrate with both startup options off", log);
                    app.ApplySettings("Ctrl+Alt+N", "Escape", "Ctrl+Shift+S", true, true);
                    var stored = JsonFile.Read<Preferences>(settingsPath);
                    Check(stored.StartAtLogin && stored.SilentStartup, "both startup options persist with shortcuts intact", log);
                    Check(registration.Command.StartsWith("\"") && registration.Command.Contains(" --autostart --data-dir \"") && registration.Command.Contains(root), "autostart command quotes executable and preserves custom data directory", log);
                    int visibleTransitions = 0;
                    app.Window.IsVisibleChanged += delegate { if (app.Window.IsVisible) visibleTransitions++; };
                    app.Start(false); await Task.Delay(180);
                    Check(!app.Window.IsVisible && visibleTransitions == 0 && new WindowInteropHelper(app.Window).Handle != IntPtr.Zero, "silent startup initializes HWND without showing or flashing a window", log);
                    DateTimeOffset beforeShow = DateTimeOffset.Now;
                    app.Show(); await Task.Delay(120);
                    Check(app.Window.IsVisible && app.Current.TriggeredAt >= beforeShow, "silent session receives first note timestamp when opened", log);
                    var dialog = new SettingsWindow(app.Window, app.Prefs); dialog.Show(); await Task.Delay(120);
                    UiTests.Render(dialog, Path.Combine(directory, "settings-preview.png")); dialog.Close();
                    await app.SaveAndHide();
                    app.ApplySettings("Ctrl+Alt+N", "Escape", "Ctrl+Shift+S", false, false);
                    Check(registration.Command == null && !JsonFile.Read<Preferences>(settingsPath).SilentStartup, "disabling options removes startup registration and persists visible launch", log);
                    registration.DenyWrites = true;
                    bool failed = false;
                    try { app.ApplySettings("Ctrl+Alt+N", "Escape", "Ctrl+Shift+S", true, true); } catch (UnauthorizedAccessException) { failed = true; }
                    Check(failed && !app.Prefs.StartAtLogin && !app.Prefs.SilentStartup && !JsonFile.Read<Preferences>(settingsPath).StartAtLogin, "denied startup registration cannot falsely save enabled settings", log);
                    registration.DenyWrites = false;
                    app.ApplySettings("Ctrl+Alt+N", "Escape", "Ctrl+Shift+S", true, false);
                    string oldCommand = registration.Command;
                    string backup = settingsPath + ".before";
                    File.Move(settingsPath, backup); Directory.CreateDirectory(settingsPath);
                    try
                    {
                        failed = false;
                        try { app.ApplySettings("Ctrl+Alt+N", "Escape", "Ctrl+Shift+S", false, true); } catch (IOException) { failed = true; }
                        Check(failed && registration.Command == oldCommand && app.Prefs.StartAtLogin && !app.Prefs.SilentStartup, "failed settings-file commit restores previous startup registration and preferences", log);
                    }
                    finally { Directory.Delete(settingsPath); File.Move(backup, settingsPath); }
                    app.ForceCloseForTest();
                    app = new DesktopApp(root, true, registration);
                    Check(app.Prefs.StartAtLogin && !app.Prefs.SilentStartup, "restarting restores saved startup choices", log);
                    app.Start(false); await Task.Delay(120);
                    Check(app.Window.IsVisible, "startup with silent option off displays note window", log);
                    app.ForceCloseForTest();
                    app = new DesktopApp(root, true, registration); app.Start(true); await Task.Delay(120);
                    Check(!app.Window.IsVisible, "explicit silent launch overrides visible startup preference", log);
                    var options = LaunchOptions.Parse(new[] { "--autostart", "--data-dir", root, "--silent" });
                    Check(options.Autostart && options.ForceSilent && options.DataDirectory == root && !options.NotifyExisting, "autostart and silent arguments parse in combination with data directory", log);
                    Check(LaunchOptions.Parse(new string[0]).NotifyExisting && !LaunchOptions.Parse(new[] { "--autostart" }).NotifyExisting, "background autostart does not pop open an already running app", log);
                    Check(StartupRegistration.QuoteArgument("C:\\a b\\") == "\"C:\\a b\\\\\"", "Windows argument quoting preserves trailing backslash", log);
                    bool tooLong = false;
                    try { StartupRegistration.BuildCommand(Path.Combine(directory, new string('x', 130), "app.exe"), Path.Combine(directory, new string('y', 130))); } catch (InvalidOperationException) { tooLong = true; }
                    Check(tooLong, "startup command enforces Windows Run length limit", log);
                }
                catch (Exception error) { log.Add("FAIL " + error); exit = 1; }
                finally
                {
                    File.WriteAllLines(Path.Combine(directory, "results.txt"), log);
                    if (app != null) app.ForceCloseForTest(); application.Shutdown(exit);
                }
            };
            return application.Run();
        }
        internal static int RegistryTest(string directory)
        {
            Directory.CreateDirectory(directory);
            var log = new List<string>();
            string root = @"Software\SuijiTests\" + Guid.NewGuid().ToString("N");
            int exit = 0;
            bool created = false;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(root)) { key.SetValue("OtherApp", "keep"); created = true; }
                var registration = new StartupRegistration(root, "Suiji");
                Check(registration.ReadCommand() == null, "missing registry startup value reads as disabled", log);
                string command = StartupRegistration.BuildCommand(Assembly.GetExecutingAssembly().Location, null);
                registration.WriteCommand(command);
                Check(registration.ReadCommand() == command, "registry backend writes and reads quoted startup command", log);
                registration.WriteCommand(command + " --silent");
                Check(registration.ReadCommand().EndsWith(" --silent"), "registry backend updates only its own startup value", log);
                registration.WriteCommand(null);
                Check(registration.ReadCommand() == null, "registry backend removes startup value when disabled", log);
                registration.WriteCommand(null);
                using (var key = Registry.CurrentUser.OpenSubKey(root)) Check((string)key.GetValue("OtherApp") == "keep", "disabling startup leaves other registry values untouched", log);
            }
            catch (Exception error) { log.Add("FAIL " + error); exit = 1; }
            finally
            {
                if (created) Registry.CurrentUser.DeleteSubKeyTree(root, false);
                File.WriteAllLines(Path.Combine(directory, "registry-results.txt"), log);
            }
            return exit;
        }
    }
}
