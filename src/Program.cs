using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

[assembly: AssemblyTitle("随记")]
[assembly: AssemblyProduct("随记")]
[assembly: AssemblyDescription("随手记录，关闭即存。")]
[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]

namespace Suiji
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--self-test") return SelfTests.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--preview") return UiTests.Preview(args[1]);
            if (args.Length >= 2 && args[0] == "--smoke-test") return UiTests.Smoke(args[1]);
            if (args.Length >= 2 && args[0] == "--interaction-test") return InteractionTests.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--startup-test") return StartupTests.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--startup-registry-test") return StartupTests.RegistryTest(args[1]);
            LaunchOptions options;
            try { options = LaunchOptions.Parse(args); }
            catch (Exception error) { MessageBox.Show(error.Message, "随记", MessageBoxButton.OK, MessageBoxImage.Warning); return 1; }
            string dataDirectory = options.DataDirectory;
            bool created;
            string identity = "Local\\Suiji.Desktop." + Environment.UserName;
            using (var mutex = new Mutex(true, identity, out created))
            {
                if (!created)
                {
                    string hwndPath = Path.Combine(dataDirectory, "window.handle");
                    try
                    {
                        long hwnd;
                        if (options.NotifyExisting && File.Exists(hwndPath) && Int64.TryParse(File.ReadAllText(hwndPath), out hwnd)) Native.PostMessage(new IntPtr(hwnd), Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    }
                    catch { }
                    return 0;
                }
                try
                {
                    var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var app = new DesktopApp(dataDirectory, false);
                    application.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                    {
                        app.PersistDraft();
                        try { File.AppendAllText(Path.Combine(dataDirectory, "error.log"), DateTimeOffset.Now + "\n" + e.Exception + "\n"); } catch { }
                        MessageBox.Show(app.Window, "出现了一个问题，未保存内容会尽量保留在草稿中。\n" + e.Exception.Message, "随记", MessageBoxButton.OK, MessageBoxImage.Warning);
                        e.Handled = true;
                    };
                    app.Window.SourceInitialized += delegate { File.WriteAllText(Path.Combine(dataDirectory, "window.handle"), new WindowInteropHelper(app.Window).Handle.ToInt64().ToString()); };
                    application.MainWindow = app.Window;
                    application.Startup += delegate { app.Start(options.ForceSilent); };
                    application.Run();
                    return 0;
                }
                catch (Exception error)
                {
                    MessageBox.Show("无法启动随记：\n" + error.Message, "随记", MessageBoxButton.OK, MessageBoxImage.Error); return 1;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
