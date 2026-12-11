using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MiniGet.Core.Ed2k
{
    internal sealed class EngineClient : IDisposable
    {
        public const string AppName = "电驴蛋便携版";
        public const int WebPort = 47811;
        public const int TcpPort = 45682;
        public const int UdpPort = 45692;
        private const string WebPassword = "MiniEd2k2026";
        private const string WebPasswordHash = "c18e75645a2597df60fdcf147bb6a268";
        private const string EmuleRegistryPath = @"Software\eMule";

        private readonly string _baseDir;
        private readonly string _dataDir;
        private readonly string _engineDir;
        private readonly string _configDir;
        private readonly string _incomingDir;
        private readonly string _tempDir;
        private readonly string _packageEngineDir;
        private readonly Object _sync = new Object();
        private Process _process;
        private string _session;
        private bool _ready;
        private object _oldRegistryValue;
        private bool _hadOldRegistryValue;

        public EngineClient(string incomingDir)
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) local = _baseDir;
            _dataDir = Path.Combine(local, "eDonkeyEggPortable", "ed2k");
            _engineDir = Path.Combine(_dataDir, "engine");
            _configDir = Path.Combine(_engineDir, "config");
            _packageEngineDir = Path.Combine(_baseDir, "engine");

            _incomingDir = string.IsNullOrEmpty(incomingDir) ? Path.Combine(_dataDir, "Incoming") : incomingDir;
            _tempDir = Path.Combine(_dataDir, "temp");
        }

        public bool IsReady { get { return _ready; } }
        public string IncomingDir { get { return _incomingDir; } }
        public string DataDir { get { return _dataDir; } }
        public string EngineDir { get { return _engineDir; } }

        public async Task StartAsync()
        {
            PrepareDirectories();
            InstallEngineIfNeeded();
            WritePreferences();
            RememberAndSetRegistry();

            KillOwnEngine();
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = Path.Combine(_engineDir, "emule.exe");
            info.Arguments = "-minimized";
            info.WorkingDirectory = _engineDir;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            _process = Process.Start(info);
            if (_process == null) throw new InvalidOperationException("无法启动下载引擎。");

            await WaitForWebServerAsync(TimeSpan.FromSeconds(90));
            HideEngineWindow();
            await LoginAsync();
            _ready = true;
        }

        public async Task StopAsync()
        {
            _ready = false;
            try
            {
                if (_process != null && !_process.HasExited && !string.IsNullOrEmpty(_session))
                {
                    await FetchAsync("/?ses=" + _session + "&w=close", 4000);
                }
            }
            catch { }

            try
            {
                if (_process != null && !_process.HasExited)
                {
                    if (!_process.WaitForExit(5000))
                    {
                        _process.Kill();
                        _process.WaitForExit(3000);
                    }
                }
            }
            catch { }

            RestoreRegistry();
            _process = null;
            _session = null;
        }

        public async Task AddLinkAsync(string link)
        {
            await EnsureSessionAsync();
            string path = "/?ses=" + _session + "&w=transfer&ed2k=" + Uri.EscapeDataString(link.Trim());
            await FetchAsync(path, 10000);
        }

        public async Task PauseAsync(string hash)
        {
            await TransferOperationAsync("pause", hash);
        }

        public async Task ResumeAsync(string hash)
        {
            await TransferOperationAsync("resume", hash);
        }

        public async Task CancelAsync(string hash)
        {
            await TransferOperationAsync("cancel", hash);
        }

        private async Task TransferOperationAsync(string operation, string hash)
        {
            await EnsureSessionAsync();
            string path = "/?ses=" + _session + "&w=transfer&op=" + operation + "&file=" + hash;
            await FetchAsync(path, 10000);
        }

        public async Task<List<TaskInfo>> GetTasksAsync()
        {
            if (!_ready) return new List<TaskInfo>();
            string path = "/?ses=" + _session + "&w=transfer";
            string html;
            bool retry = false;
            try
            {
                html = await FetchAsync(path, 12000);
            }
            catch
            {
                _session = null;
                retry = true;
                html = "";
            }
            if (retry)
            {
                await EnsureSessionAsync();
                html = await FetchAsync("/?ses=" + _session + "&w=transfer", 12000);
            }

            if (IsLoginPage(html))
            {
                await LoginAsync();
                html = await FetchAsync("/?ses=" + _session + "&w=transfer", 12000);
            }
            return TransferParser.Parse(html);
        }

        public async Task ConnectAsync()
        {
            if (!_ready) return;
            await EnsureSessionAsync();
            try
            {
                await FetchAsync("/?ses=" + _session + "&w=kad&c=connect", 5000);
            }
            catch { }

            string[,] servers = new string[,]
            {
                { "85.17.116.222", "6082" },
                { "176.123.5.89", "4725" },
                { "212.95.35.240", "4232" }
            };
            for (int i = 0; i < servers.GetLength(0); i++)
            {
                try
                {
                    string path = "/?ses=" + _session + "&w=server&c=connect&ip=" + servers[i, 0] + "&port=" + servers[i, 1];
                    await FetchAsync(path, 5000);
                }
                catch { }
            }
        }

        private void PrepareDirectories()
        {
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(_engineDir);
            Directory.CreateDirectory(_configDir);
            Directory.CreateDirectory(_incomingDir);
            Directory.CreateDirectory(_tempDir);
        }

        private const string EmbeddedEngineVersion = "1.0";

        private void InstallEngineIfNeeded()
        {
            bool packageExists = File.Exists(Path.Combine(_packageEngineDir, "emule.exe"));
            bool engineExists = File.Exists(Path.Combine(_engineDir, "emule.exe"));
            string stampFile = Path.Combine(_engineDir, ".package");

            if (!packageExists)
            {
                // 单文件版：随包的 engine 目录不存在，从内嵌的 engine.zip 解出引擎。
                string wanted = "embedded-" + EmbeddedEngineVersion;
                if (engineExists)
                {
                    try
                    {
                        if (File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == wanted) return;
                    }
                    catch
                    {
                    }
                }
                ExtractEmbeddedEngine();
                try { File.WriteAllText(stampFile, wanted, Encoding.ASCII); } catch { }
                return;
            }

            bool needCopy = !engineExists;
            string packageStamp = "1";
            if (!needCopy)
            {
                try
                {
                    if (File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == packageStamp) return;
                    needCopy = true;
                }
                catch { needCopy = true; }
            }
            if (!needCopy) return;

            CopyDirectory(_packageEngineDir, _engineDir, true);
            try { File.WriteAllText(stampFile, packageStamp, Encoding.ASCII); } catch { }
        }

        private void ExtractEmbeddedEngine()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream("eDonkeyEggPortable.engine.zip"))
            {
                if (stream == null) throw new FileNotFoundException("安装包缺少内置的 eMule 引擎。");
                Directory.CreateDirectory(_engineDir);
                string root = _engineDir.TrimEnd('\\') + "\\";
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string relative = entry.FullName.Replace('/', '\\');
                        if (string.IsNullOrEmpty(relative)) continue;
                        if (relative.StartsWith("Incoming\\", StringComparison.OrdinalIgnoreCase) ||
                            relative.StartsWith("Temp\\", StringComparison.OrdinalIgnoreCase) ||
                            relative.StartsWith("logs\\", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string full = Path.GetFullPath(Path.Combine(_engineDir, relative));
                        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        if (relative.EndsWith("\\"))
                        {
                            Directory.CreateDirectory(full);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(full));
                        entry.ExtractToFile(full, true);
                    }
                }
            }
        }

        private static void CopyDirectory(string source, string destination, bool onlyMissing)
        {
            Directory.CreateDirectory(destination);
            foreach (string dir in Directory.GetDirectories(source))
            {
                string name = Path.GetFileName(dir);
                if (name.Equals("Incoming", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Temp", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("logs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                CopyDirectory(dir, Path.Combine(destination, name), onlyMissing);
            }
            foreach (string file in Directory.GetFiles(source))
            {
                string target = Path.Combine(destination, Path.GetFileName(file));
                if (onlyMissing && File.Exists(target)) continue;
                try { File.Copy(file, target, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private void WritePreferences()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[eMule]");
            sb.AppendLine("AppVersion=0.50a");
            sb.AppendLine("Nick=eDonkeyEggPortable");
            sb.AppendLine("IncomingDir=" + _incomingDir);
            sb.AppendLine("TempDir=" + _tempDir);
            sb.AppendLine("StartupMinimized=1");
            sb.AppendLine("MinToTray=0");
            sb.AppendLine("AutoConnect=0");
            sb.AppendLine("AutoConnectStaticOnly=0");
            sb.AppendLine("Port=" + TcpPort);
            sb.AppendLine("UDPPort=" + UdpPort);
            sb.AppendLine("MaxUpload=0");
            sb.AppendLine("MaxDownload=0");
            sb.AppendLine("DownloadCapacity=100000");
            sb.AppendLine("UploadCapacity=100000");
            // eD2k 的速度主要取决于找源和连接速度：放宽每个文件的源上限，
            // 并让 eMule 更快地建立新连接 / 半开连接。
            sb.AppendLine("MaxSourcesPerFile=500");
            sb.AppendLine("MaxConnectionsPerFiveSeconds=40");
            sb.AppendLine("MaxHalfConnections=100");
            sb.AppendLine("SaveLogToDisk=0");
            sb.AppendLine("Language=1033");
            sb.AppendLine("ConfirmExit=0");
            sb.AppendLine("MinToTray_Aero=0");
            sb.AppendLine("[WebServer]");
            sb.AppendLine("Enabled=1");
            sb.AppendLine("Password=" + WebPasswordHash);
            sb.AppendLine("PasswordLow=");
            sb.AppendLine("Port=" + WebPort);
            sb.AppendLine("UseGzip=0");
            sb.AppendLine("PageRefreshTime=5");
            sb.AppendLine("UseLowRightsUser=0");
            sb.AppendLine("AllowAdminHiLevelFunc=1");
            sb.AppendLine("WebTimeoutMins=0");

            string file = Path.Combine(_configDir, "preferences.ini");
            File.WriteAllText(file, sb.ToString(), new UnicodeEncoding(false, true));
        }

        private void RememberAndSetRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(EmuleRegistryPath))
                {
                    if (key != null)
                    {
                        _oldRegistryValue = key.GetValue("UsePublicUserDirectories");
                        _hadOldRegistryValue = _oldRegistryValue != null;
                        key.SetValue("UsePublicUserDirectories", 2, RegistryValueKind.DWord);
                    }
                }
            }
            catch { }
        }

        private void RestoreRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(EmuleRegistryPath))
                {
                    if (key == null) return;
                    if (_hadOldRegistryValue) key.SetValue("UsePublicUserDirectories", _oldRegistryValue);
                    else key.DeleteValue("UsePublicUserDirectories", false);
                }
            }
            catch { }
        }

        private void KillOwnEngine()
        {
            try
            {
                foreach (Process process in Process.GetProcessesByName("emule"))
                {
                    try
                    {
                        string path = process.MainModule.FileName;
                        if (string.Equals(path, Path.Combine(_engineDir, "emule.exe"), StringComparison.OrdinalIgnoreCase))
                        {
                            process.Kill();
                            process.WaitForExit(3000);
                        }
                        else
                        {
                            throw new InvalidOperationException("检测到另一个 eMule 正在运行，请先退出它再启动电驴蛋便携版。");
                        }
                    }
                    catch (InvalidOperationException) { throw; }
                    catch { }
                }
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }

        private async Task WaitForWebServerAsync(TimeSpan timeout)
        {
            DateTime end = DateTime.UtcNow + timeout;
            Exception last = null;
            while (DateTime.UtcNow < end)
            {
                if (_process != null && _process.HasExited)
                {
                    throw new InvalidOperationException("下载引擎意外退出。");
                }
                try
                {
                    await FetchAsync("/", 1500);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                await Task.Delay(400);
            }
            throw new InvalidOperationException("下载引擎没有在预期时间内启动。" + (last == null ? "" : " " + last.Message));
        }

        private void HideEngineWindow()
        {
            if (_process == null) return;
            for (int i = 0; i < 20; i++)
            {
                _process.Refresh();
                IntPtr handle = _process.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    ShowWindow(handle, 0);
                    SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0080);
                    return;
                }
                Thread.Sleep(250);
            }
        }

        private async Task EnsureSessionAsync()
        {
            if (string.IsNullOrEmpty(_session))
            {
                await LoginAsync();
            }
        }

        private async Task LoginAsync()
        {
            Exception last = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    string html = await FetchAsync("/?w=password&p=" + Uri.EscapeDataString(WebPassword), 5000);
                    if (IsLoginPage(html))
                    {
                        throw new InvalidOperationException("下载引擎的本地接口认证失败。");
                    }
                    Match match = Regex.Match(html, @"[?&]ses=(\d+)");
                    if (match.Success)
                    {
                        _session = match.Groups[1].Value;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                await Task.Delay(700);
            }
            throw new InvalidOperationException("无法连接下载引擎的本地接口。" + (last == null ? "" : " " + last.Message));
        }

        private static bool IsLoginPage(string html)
        {
            return html != null && html.IndexOf("Enter your password here", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private async Task<string> FetchAsync(string path, int timeoutMs)
        {
            string url = "http://127.0.0.1:" + WebPort + path;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.KeepAlive = false;
            request.Proxy = null;
            request.UserAgent = "eDonkeyEggPortable/2.9";
            HttpWebResponse response = null;
            try
            {
                response = (HttpWebResponse)await request.GetResponseAsync();
            }
            catch (WebException ex)
            {
                if (ex.Response == null) throw;
                response = (HttpWebResponse)ex.Response;
            }

            using (response)
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            {
                return await reader.ReadToEndAsync();
            }
        }

        public void Dispose()
        {
            try { StopAsync().Wait(8000); }
            catch { }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
    }
}