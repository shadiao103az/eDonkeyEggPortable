using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MiniGet.Core;

namespace MiniGet
{
    public partial class App : Application
    {
        private Mutex _singleInstance;

        static App()
        {
            // 单文件版：MonoTorrent / ReusableTasks 以资源形式嵌在 exe 里，缺 DLL 时从这里加载。
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
        }

        private static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                string name = new AssemblyName(args.Name).Name;
                if (name != "MonoTorrent" && name != "ReusableTasks") return null;
                using (Stream stream = typeof(App).Assembly.GetManifestResourceStream("eDonkeyEggPortable.Lib." + name + ".dll"))
                {
                    if (stream == null) return null;
                    byte[] data = new byte[stream.Length];
                    int offset = 0;
                    while (offset < data.Length)
                    {
                        int read = stream.Read(data, offset, data.Length - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                    return Assembly.Load(data);
                }
            }
            catch
            {
                return null;
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool created;
            _singleInstance = new Mutex(true, @"Local\eDonkeyEggPortable.SingleInstance", out created);
            if (!created)
            {
                MessageDialog.ShowInfo(null, "电驴蛋便携版 已在运行", "已经有一个「电驴蛋便携版」窗口在运行，请在任务栏中切换过去。");
                Shutdown();
                return;
            }

            // Win7 / Win8.1 only speak TLS 1.2 when asked explicitly; many trackers need it.
            try
            {
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.DefaultConnectionLimit = 32;
            }
            catch
            {
                // Older Schannel configurations may reject one of the flags. Keep the default.
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
                Log.Error("Unhandled AppDomain exception", args.ExceptionObject as Exception);

            MainWindow window = new MainWindow(e.Args);
            MainWindow = window;
            window.Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;
            try
            {
                MessageDialog.ShowInfo(MainWindow, "出现了一点问题", "程序遇到错误，但任务数据仍然安全。\n\n" + ShortMessage(e.Exception));
            }
            catch
            {
            }
        }

        private static string ShortMessage(Exception ex)
        {
            if (ex == null)
                return "未知错误";
            string message = ex.Message ?? string.Empty;
            return message.Length > 220 ? message.Substring(0, 220) + "…" : message;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                if (_singleInstance != null)
                {
                    _singleInstance.ReleaseMutex();
                    _singleInstance.Dispose();
                }
            }
            catch
            {
            }
            base.OnExit(e);

            // MonoTorrent's networking loop can leave a foreground thread alive for a
            // while after a clean stop. The engine is already disposed, so finish the
            // process promptly instead of leaving an invisible process in Task Manager.
            Environment.Exit(0);
        }
    }
}
