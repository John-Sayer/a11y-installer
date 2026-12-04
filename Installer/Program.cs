// 读屏友好的 Windows 安装向导。
// 同一个程序有两种身份：
//   1. 安装程序：exe 末尾附带 zip 压缩包（最后 16 字节 = 压缩包起点偏移 8 字节 + 标记 "A11YSET1"）。
//   2. 卸载程序：不带压缩包的同一程序，安装时复制到安装目录，文件名由配置决定。
// 全部使用标准 WinForms 控件，读屏软件可以逐项朗读；每进入一页，焦点先落在本页说明上。
// 命令行：/S 静默安装，/D=目录 指定安装目录，/NOSHORTCUT 不建快捷方式，
//         /CONFIG=文件 使用外部配置；卸载程序支持 /S、/uninstall、/D=目录。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace A11ySetup
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool silent = CommandLine.Has(args, "/S");
            bool noShortcut = CommandLine.Has(args, "/NOSHORTCUT");

            try
            {
                ProductConfig config = ProductConfig.Load(Application.ExecutablePath, args);
                using (Payload payload = Payload.Open(Application.ExecutablePath))
                {
                    if (payload == null || CommandLine.Has(args, "/uninstall"))
                        return Uninstaller.Run(config, args, silent);

                    config.SetRuntimeVersion(payload.Version);
                    if (!payload.Matches(config))
                    {
                        throw new InvalidDataException(config.Text("Error.PayloadMismatch",
                            ("PayloadProduct", payload.ProductId),
                            ("ProductName", config.Product.Name)));
                    }

                    if (silent)
                    {
                        ExistingInstall existing = ProductConfig.FindExisting(config);
                        string dir = CommandLine.Value(args, "/D=")
                            ?? existing?.Dir
                            ?? config.Product.DefaultInstallDir;
                        var job = new InstallJob(config, payload, dir, !noShortcut, !noShortcut);
                        job.Run(null);
                        return 0;
                    }

                    Application.Run(new WizardForm(config, payload));
                    return 0;
                }
            }
            catch (Exception e)
            {
                ProductConfig fallback = ProductConfig.Current;
                if (!silent)
                {
                    MessageBox.Show(
                        fallback.Text("Error.Generic", ("Message", e.Message)),
                        fallback.Text("Error.Title"),
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    Console.Error.WriteLine(e);
                }
                return 1;
            }
        }
    }

    /// <summary>exe 末尾附带的 zip 压缩包。</summary>
    sealed class Payload : IDisposable
    {
        public const string MagicText = "A11YSET1";
        const int TrailerSize = 16;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes(MagicText);

        readonly FileStream file;

        public ZipArchive Zip { get; }
        public string Version { get; }
        public string ProductId { get; }
        public long TotalBytes { get; }
        public int MaxEntryPathLength { get; }

        Payload(FileStream file, long offset, long length)
        {
            this.file = file;
            Zip = new ZipArchive(new SubStream(file, offset, length), ZipArchiveMode.Read);
            TotalBytes = Zip.Entries.Sum(e => e.Length);
            MaxEntryPathLength = Zip.Entries.Count == 0
                ? 0
                : Zip.Entries.Max(e => e.FullName.Replace('/', '\\').Length);

            ZipArchiveEntry info = Zip.GetEntry("setup-info.txt");
            if (info == null) return;
            using (var reader = new StreamReader(info.Open(), Encoding.UTF8, true))
            {
                foreach (string raw in reader.ReadToEnd().Split('\n'))
                {
                    string line = raw.Trim().TrimStart('\uFEFF');
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (string.Equals(name, "version", StringComparison.OrdinalIgnoreCase)) Version = value;
                    if (string.Equals(name, "product", StringComparison.OrdinalIgnoreCase)) ProductId = value;
                }
            }
        }

        public bool Matches(ProductConfig config)
        {
            return string.IsNullOrWhiteSpace(ProductId)
                || string.Equals(ProductId, config.Product.Id, StringComparison.OrdinalIgnoreCase);
        }

        public static Payload Open(string exe)
        {
            var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (fs.Length > TrailerSize)
                {
                    var tail = new byte[TrailerSize];
                    fs.Seek(-TrailerSize, SeekOrigin.End);
                    int read = 0;
                    while (read < tail.Length)
                    {
                        int n = fs.Read(tail, read, tail.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read == tail.Length && tail.Skip(8).SequenceEqual(Magic))
                    {
                        long offset = BitConverter.ToInt64(tail, 0);
                        if (offset > 0 && offset < fs.Length - TrailerSize)
                            return new Payload(fs, offset, fs.Length - TrailerSize - offset);
                    }
                }
            }
            catch
            {
                fs.Dispose();
                throw;
            }
            fs.Dispose();
            return null;
        }

        public void Dispose()
        {
            Zip.Dispose();
            file.Dispose();
        }
    }

    /// <summary>只读的文件片段，供 ZipArchive 读取 exe 中间的压缩包。</summary>
    sealed class SubStream : Stream
    {
        readonly Stream inner;
        readonly long start, length;
        long pos;

        public SubStream(Stream inner, long start, long length)
        {
            this.inner = inner;
            this.start = start;
            this.length = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position
        {
            get => pos;
            set => pos = Math.Max(0, Math.Min(length, value));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            count = (int)Math.Min(count, length - pos);
            if (count <= 0) return 0;
            inner.Seek(start + pos, SeekOrigin.Begin);
            int n = inner.Read(buffer, offset, count);
            pos += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin == SeekOrigin.Begin ? offset
                : origin == SeekOrigin.Current ? pos + offset
                : length + offset;
            return pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>实际安装步骤；向导和静默模式共用。</summary>
    sealed class InstallJob
    {
        readonly ProductConfig config;
        readonly Payload payload;
        readonly string dir;
        readonly bool startMenu, desktop;

        public InstallJob(ProductConfig config, Payload payload, string dir, bool startMenu, bool desktop)
        {
            this.config = config;
            this.payload = payload;
            this.dir = Path.GetFullPath(dir);
            this.startMenu = startMenu;
            this.desktop = desktop;
            config.SetRuntimeInstallDir(this.dir);
        }

        public string Dir => dir;
        public bool StartMenu => startMenu;
        public bool Desktop => desktop;
        public string AppExe => Path.Combine(dir, config.Product.AppExe);

        /// <param name="report">进度回调：百分比、当前说明</param>
        public void Run(Action<int, string> report)
        {
            report?.Invoke(0, config.Text("Status.CheckingRunning"));
            string check = PathSafety.Validate(dir, config, payload.MaxEntryPathLength);
            if (check != null) throw new InvalidOperationException(check);
            WaitForProcessesClosed();
            Directory.CreateDirectory(dir);
            // 先写标记：即使安装中途失败，重试时也能认出这是本产品的目录，不会被“文件夹非空”挡住。
            InstallMarker.Write(dir, config, config.EffectiveVersion);

            // 覆盖安装：只清掉配置里列出的程序目录；用户数据在别处，不受影响。
            foreach (string sub in config.Install.ReplaceDirectories)
            {
                string path = Path.Combine(dir, sub);
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }

            string root = dir.TrimEnd('\\') + "\\";
            long done = 0, total = Math.Max(1, payload.TotalBytes);
            var buffer = new byte[1 << 20];
            int lastPct = -1;
            foreach (ZipArchiveEntry entry in payload.Zip.Entries)
            {
                if (entry.FullName == "setup-info.txt") continue;
                string target = Path.GetFullPath(Path.Combine(dir, entry.FullName.Replace('/', '\\')));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid path in payload: " + entry.FullName);
                if (entry.FullName.EndsWith("/"))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (Stream src = entry.Open())
                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write))
                {
                    int n;
                    while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        dst.Write(buffer, 0, n);
                        done += n;
                    }
                }
                int pct = (int)(done * 90 / total);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    int percent = (int)(done * 100 / total);
                    report?.Invoke(pct, config.Text("Status.Copying", ("Percent", percent.ToString())));
                }
            }

            report?.Invoke(92, config.Text("Status.InstallingUninstaller"));
            string self = Application.ExecutablePath;
            WriteWithoutPayload(self, Path.Combine(dir, config.Product.UninstallerName));
            if (!string.IsNullOrWhiteSpace(config.RawJson))
                File.WriteAllText(Path.Combine(dir, ".a11y-installer.config.json"),
                    config.RawJson, new UTF8Encoding(false));
            InstallMarker.Write(dir, config, config.EffectiveVersion);

            if (startMenu)
            {
                report?.Invoke(95, config.Text("Status.CreatingStartMenu"));
                string menuDir = config.StartMenuDirectory;
                if (Directory.Exists(menuDir)) Directory.Delete(menuDir, true);
                Directory.CreateDirectory(menuDir);

                foreach (ShortcutConfig shortcut in config.Shortcuts.StartMenu.Where(s => s.Enabled))
                    CreateStartMenuShortcut(menuDir, shortcut);

                string uninstallName = config.UninstallShortcutName;
                if (!string.IsNullOrWhiteSpace(uninstallName))
                {
                    Shortcut.Create(
                        Path.Combine(menuDir, ProductConfig.SafeFileName(uninstallName, uninstallName) + ".lnk"),
                        Path.Combine(dir, config.Product.UninstallerName),
                        "", dir, uninstallName);
                }
            }

            if (desktop && config.HasDesktopShortcut)
            {
                report?.Invoke(97, config.Text("Status.CreatingDesktop"));
                CreateShortcut(config.DesktopLink, config.Shortcuts.Desktop);
            }

            report?.Invoke(99, config.Text("Status.Registering"));
            RegisterUninstallEntry();
            report?.Invoke(100, config.Text("Status.Done"));
        }

        void CreateStartMenuShortcut(string menuDir, ShortcutConfig shortcut)
        {
            string name = config.Expand(shortcut.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            string link = Path.Combine(menuDir, ProductConfig.SafeFileName(name, name) + ".lnk");
            CreateShortcut(link, shortcut);
        }

        void CreateShortcut(string link, ShortcutConfig shortcut)
        {
            if (string.IsNullOrWhiteSpace(link) || shortcut == null) return;
            string target, workDir = dir;
            switch (shortcut.Target)
            {
                case "app":
                    target = AppExe;
                    workDir = Path.GetDirectoryName(AppExe);
                    break;
                case "file":
                    target = config.ResolveInstallPath(shortcut.Path);
                    if (target == null || !File.Exists(target)) return;
                    workDir = Path.GetDirectoryName(target);
                    break;
                case "folder":
                    target = config.ResolveInstallPath(shortcut.Path);
                    if (target == null) return;
                    Directory.CreateDirectory(target);
                    workDir = target;
                    break;
                case "url":
                    target = config.Expand(shortcut.Path);
                    if (!Uri.TryCreate(target, UriKind.Absolute, out Uri uri)
                        || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        return;
                    workDir = "";
                    break;
                case "uninstaller":
                    target = Path.Combine(dir, config.Product.UninstallerName);
                    workDir = dir;
                    break;
                default:
                    return;
            }

            Shortcut.Create(link, target, config.Expand(shortcut.Arguments), workDir,
                config.Expand(shortcut.Description));
        }

        void RegisterUninstallEntry()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(config.Product.RegistryKey))
            {
                if (key == null) throw new InvalidOperationException("Cannot create registry key: " + config.Product.RegistryKey);
                string uninstaller = Path.Combine(dir, config.Product.UninstallerName);
                key.SetValue("DisplayName", config.DisplayName);
                key.SetValue("DisplayVersion", config.EffectiveVersion);
                key.SetValue("Publisher", config.Product.Publisher);
                key.SetValue("InstallLocation", dir);
                key.SetValue("DisplayIcon", AppExe);
                key.SetValue("UninstallString", "\"" + uninstaller + "\"");
                key.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /S");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize",
                    (int)Math.Min(int.MaxValue, payload.TotalBytes / 1024), RegistryValueKind.DWord);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                string homepage = config.Expand(config.Links.Homepage);
                string update = config.Expand(config.Links.Update);
                string support = config.Expand(config.Links.Support);
                if (!string.IsNullOrWhiteSpace(homepage)) key.SetValue("URLInfoAbout", homepage);
                if (!string.IsNullOrWhiteSpace(update)) key.SetValue("URLUpdateInfo", update);
                if (!string.IsNullOrWhiteSpace(support)) key.SetValue("HelpLink", support);
            }
        }

        void WaitForProcessesClosed()
        {
            for (int i = 0; ; i++)
            {
                bool running = config.Product.ProcessNames
                    .SelectMany(name => Process.GetProcessesByName(name))
                    .Any(p => RunsFrom(p, dir));
                if (!running) return;
                if (i >= 1) throw new InvalidOperationException(config.Text("Error.AppRunning"));
                Thread.Sleep(3000);
            }
        }

        static bool RunsFrom(Process process, string dir)
        {
            try
            {
                string file = process.MainModule.FileName;
                string root = dir.TrimEnd('\\') + "\\";
                return file.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>把本程序去掉末尾压缩包后写出，作为卸载程序。</summary>
        static void WriteWithoutPayload(string exe, string target)
        {
            using (var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long length = fs.Length;
                if (length > 16)
                {
                    var tail = new byte[16];
                    fs.Seek(-16, SeekOrigin.End);
                    if (fs.Read(tail, 0, 16) == 16
                        && Encoding.ASCII.GetString(tail, 8, 8) == Payload.MagicText)
                    {
                        long offset = BitConverter.ToInt64(tail, 0);
                        if (offset > 0 && offset < length) length = offset;
                    }
                }
                fs.Seek(0, SeekOrigin.Begin);
                using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write))
                {
                    var buf = new byte[1 << 16];
                    long left = length;
                    while (left > 0)
                    {
                        int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) break;
                        dst.Write(buf, 0, n);
                        left -= n;
                    }
                }
            }
        }
    }

    static class Shortcut
    {
        public static void Create(string link, string target, string args, string workDir, string description)
        {
            // Windows 的网址快捷方式是 .url 文件；用 .lnk 指向 http 地址会得到一个空目标。
            if (Uri.TryCreate(target, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                string urlLink = Path.ChangeExtension(link, ".url");
                File.WriteAllText(urlLink,
                    "[InternetShortcut]\r\nURL=" + target + "\r\n",
                    new UTF8Encoding(false));
                return;
            }

            Type type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) throw new InvalidOperationException("WScript.Shell is not available.");
            dynamic shell = Activator.CreateInstance(type);
            try
            {
                dynamic s = shell.CreateShortcut(link);
                s.TargetPath = target;
                s.Arguments = args ?? "";
                if (!string.IsNullOrEmpty(workDir)) s.WorkingDirectory = workDir;
                s.Description = description ?? "";
                if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    s.IconLocation = target + ",0";
                s.Save();
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    sealed class MarkerData
    {
        public string Product { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string InstalledAt { get; set; }
        public string Installer { get; set; }
    }

    /// <summary>安装目录里的标记文件，用来防止把别的目录误当成安装目录删掉。</summary>
    static class InstallMarker
    {
        public const string FileName = ".a11y-installer.json";

        public static void Write(string dir, ProductConfig config, string version)
        {
            var data = new MarkerData
            {
                Product = config.Product.Id,
                Name = config.Product.Name,
                Version = version ?? "",
                InstalledAt = DateTime.Now.ToString("o"),
                Installer = "a11y-installer/1",
            };
            string json = new JavaScriptSerializer().Serialize(data);
            File.WriteAllText(Path.Combine(dir, FileName), json, new UTF8Encoding(false));
        }

        public static bool TryRead(string dir, out MarkerData data)
        {
            data = null;
            try
            {
                string path = Path.Combine(dir, FileName);
                if (!File.Exists(path)) return false;
                data = new JavaScriptSerializer().Deserialize<MarkerData>(File.ReadAllText(path, Encoding.UTF8));
                return data != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool Matches(string dir, ProductConfig config)
        {
            MarkerData data;
            return TryRead(dir, out data)
                && !string.IsNullOrWhiteSpace(data.Product)
                && string.Equals(data.Product, config.Product.Id, StringComparison.OrdinalIgnoreCase);
        }
    }

    static class Uninstaller
    {
        public static int Run(ProductConfig config, string[] args, bool silent)
        {
            string self = Application.ExecutablePath;
            string dirArg = CommandLine.Value(args, "/D=");
            string dir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(
                string.IsNullOrWhiteSpace(dirArg) ? Path.GetDirectoryName(self) : dirArg));
            config.SetRuntimeInstallDir(dir);

            if (!Directory.Exists(dir) || !InstallMarker.Matches(dir, config))
            {
                string message = Directory.Exists(dir)
                    ? config.Text("Uninstall.NoMarker", ("InstallDir", dir))
                    : config.Text("Uninstall.NotInstallDir", ("InstallDir", dir));
                if (!silent)
                    MessageBox.Show(message, config.Text("Uninstall.Title"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }

            bool confirmed = CommandLine.Has(args, "/confirmed");
            if (!silent && !confirmed && MessageBox.Show(
                    config.Text("Uninstall.Confirm",
                        ("InstallDir", dir),
                        ("PreserveConfirm", config.PreserveConfirm())),
                    config.Text("Uninstall.Title"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return 0;
            }

            // 卸载程序在安装目录里运行时删不掉自己：先复制到临时目录，再从那里删除整个安装目录。
            if (IsUnder(self, dir))
            {
                string temp = Path.Combine(Path.GetTempPath(),
                    ProductConfig.SafeFileName(config.Product.Id, "setup") + "-uninstall-"
                    + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
                File.Copy(self, temp, true);
                string childArgs = "/uninstall /confirmed /tempcopy"
                    + (silent ? " /S" : "")
                    + " \"/D=" + dir + "\"";
                // 临时副本不在安装目录里，必须把配置路径一起传过去；否则它会退回内嵌配置。
                string explicitConfig = CommandLine.Value(args, "/CONFIG=");
                string childConfig = !string.IsNullOrWhiteSpace(explicitConfig)
                    ? Path.GetFullPath(explicitConfig.Trim('"'))
                    : Path.Combine(dir, ".a11y-installer.config.json");
                if (File.Exists(childConfig))
                    childArgs += " \"/CONFIG=" + childConfig + "\"";
                Process.Start(new ProcessStartInfo(temp, childArgs) { UseShellExecute = false });
                return 0;
            }

            Thread.Sleep(1500);
            if (config.Product.ProcessNames
                .SelectMany(name => Process.GetProcessesByName(name))
                .Any(p => RunsFrom(p, dir)))
            {
                if (!silent)
                    MessageBox.Show(config.Text("Uninstall.Running"), config.Text("Uninstall.Title"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }

            Exception last = null;
            List<string> kept = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    kept = DeleteKeepingPreserved(dir, config);
                    last = null;
                    break;
                }
                catch (Exception e)
                {
                    last = e;
                    Thread.Sleep(500);
                }
            }

            try { if (Directory.Exists(config.StartMenuDirectory)) Directory.Delete(config.StartMenuDirectory, true); } catch { }
            try
            {
                string link = config.DesktopLink;
                if (link != null)
                {
                    foreach (string ext in new[] { ".lnk", ".url" })
                    {
                        string path = Path.ChangeExtension(link, ext);
                        if (File.Exists(path)) File.Delete(path);
                    }
                }
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(config.Product.RegistryKey, false); } catch { }

            if (last != null)
            {
                if (!silent)
                    MessageBox.Show(config.Text("Uninstall.Partial",
                            ("Message", last.Message), ("InstallDir", dir)),
                        config.Text("Uninstall.Title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DeleteSelfIfTemporary(args, self);
                return 1;
            }

            string preserveNote = kept.Count == 0
                ? ""
                : config.Text("Text.PreserveNote",
                    ("PreserveList", string.Join(config.Text("Text.ListSeparator"), kept)),
                    ("InstallDir", dir));
            if (!silent)
                MessageBox.Show(config.Text("Uninstall.Done",
                        ("InstallDir", dir), ("PreserveNote", preserveNote)),
                    config.Text("Uninstall.Title"), MessageBoxButtons.OK, MessageBoxIcon.Information);

            // 提示框关掉后再删临时副本；先删的话，进程还占着 exe，del 会失败。
            DeleteSelfIfTemporary(args, self);
            return 0;
        }

        static void DeleteSelfIfTemporary(string[] args, string self)
        {
            if (!CommandLine.Has(args, "/tempcopy")) return;
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + self + "\"")
            { CreateNoWindow = true, UseShellExecute = false });
        }

        static bool RunsFrom(Process process, string dir)
        {
            try
            {
                string file = process.MainModule.FileName;
                string root = dir.TrimEnd('\\') + "\\";
                return file.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        static bool IsUnder(string file, string dir)
        {
            string root = dir.TrimEnd('\\') + "\\";
            return file.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        static List<string> DeleteKeepingPreserved(string dir, ProductConfig config)
        {
            var kept = new List<string>();
            var preserve = config.Uninstall.PreserveFolders
                .Where(f => f.Enabled)
                .ToList();

            foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
            {
                string name = Path.GetFileName(entry);
                PreserveFolder match = preserve.FirstOrDefault(f =>
                    string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match != null && Directory.Exists(entry) && HasUserContent(entry, match.NoteFile))
                {
                    kept.Add(name);
                    continue;
                }
                if (Directory.Exists(entry)) Directory.Delete(entry, true);
                else File.Delete(entry);
            }

            if (kept.Count == 0 && Directory.Exists(dir)) Directory.Delete(dir, true);
            return kept;
        }

        static bool HasUserContent(string dir, string noteFile)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (string.IsNullOrWhiteSpace(noteFile)) return true;
                if (!string.Equals(Path.GetFileName(file), noteFile, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
