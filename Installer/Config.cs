// 安装程序配置：产品信息、快捷方式、安装/卸载选项、诊断项和全部界面文案。
// 配置优先级：/CONFIG=文件 > 程序同目录的 installer.config.json > 编译时嵌入的配置 > 代码内通用默认值。
// 除产品专属字段外，界面文案也可以通过 strings 覆盖；占位符见 README。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace A11ySetup
{
    sealed class ProductInfo
    {
        public string Id { get; set; } = "your-product";
        public string Name { get; set; } = "Your Product";
        public string DisplayName { get; set; } = "";
        public string Version { get; set; } = "0.0.0";
        public string Publisher { get; set; } = "Your Name or Organization";
        public string AppExe { get; set; } = "app\\YourApp.exe";
        public List<string> ProcessNames { get; set; } = new List<string>();
        public string UninstallerName { get; set; } = "Uninstall.exe";
        public string DefaultInstallDir { get; set; } = "";
        public string UserDataDir { get; set; } = "";
        public string RegistryKey { get; set; } = "";
        public string StartMenuFolder { get; set; } = "";
        public string UninstallShortcutName { get; set; } = "卸载 {ProductName}";
    }

    sealed class InstallOptions
    {
        public bool CreateStartMenuByDefault { get; set; } = true;
        public bool CreateDesktopByDefault { get; set; } = true;
        public List<string> ReplaceDirectories { get; set; } = new List<string> { "app", "help" };
        public string BrowseSubfolder { get; set; } = "";
        public LaunchOptions Launch { get; set; } = new LaunchOptions();
    }

    sealed class LaunchOptions
    {
        public bool Enabled { get; set; } = true;
        public string Arguments { get; set; } = "";
        public int WaitSeconds { get; set; } = 8;
    }

    sealed class UninstallOptions
    {
        public List<PreserveFolder> PreserveFolders { get; set; } = new List<PreserveFolder>();
    }

    sealed class PreserveFolder
    {
        public bool Enabled { get; set; } = true;
        public string Name { get; set; } = "";
        public string NoteFile { get; set; } = "";
    }

    sealed class ShortcutOptions
    {
        public List<ShortcutConfig> StartMenu { get; set; } = new List<ShortcutConfig>
        {
            new ShortcutConfig { Name = "{ProductName}", Target = "app", Description = "启动 {ProductName}" },
        };
        public ShortcutConfig Desktop { get; set; } = new ShortcutConfig
        {
            Enabled = true, Name = "{ProductName}", Target = "app",
        };
    }

    sealed class ShortcutConfig
    {
        public bool Enabled { get; set; } = true;
        public string Name { get; set; } = "";
        public string Target { get; set; } = "app";
        public string Path { get; set; } = "";
        public string Arguments { get; set; } = "";
        public string Description { get; set; } = "";
    }

    sealed class DiagnosticsOptions
    {
        public string Command { get; set; } = "";
        public string ReportFileName { get; set; } = "diagnostics-report.txt";
        public string ShortcutName { get; set; } = "Diagnostics";
        public string SupportUrl { get; set; } = "";
    }

    sealed class LinkOptions
    {
        public string Homepage { get; set; } = "";
        public string Download { get; set; } = "";
        public string Update { get; set; } = "";
        public string Support { get; set; } = "";
    }

    sealed class UiOptions
    {
        public string FontFamily { get; set; } = "Microsoft YaHei UI";
        public double FontSize { get; set; } = 10.0;
    }

    sealed class ExistingInstall
    {
        public string Dir { get; set; }
        public string Version { get; set; }
    }

    sealed class ProductConfig
    {
        public int SchemaVersion { get; set; } = 1;
        public ProductInfo Product { get; set; } = new ProductInfo();
        public InstallOptions Install { get; set; } = new InstallOptions();
        public UninstallOptions Uninstall { get; set; } = new UninstallOptions();
        public ShortcutOptions Shortcuts { get; set; } = new ShortcutOptions();
        public DiagnosticsOptions Diagnostics { get; set; } = new DiagnosticsOptions();
        public LinkOptions Links { get; set; } = new LinkOptions();
        public UiOptions Ui { get; set; } = new UiOptions();
        public Dictionary<string, string> Strings { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        static ProductConfig current;

        string runtimeVersion;
        string runtimeInstallDir;

        /// <summary>配置原文；安装时写到安装目录，卸载程序优先读它，保证用的是同一份配置。</summary>
        [ScriptIgnore]
        public string RawJson { get; private set; }

        static readonly string[] ValidTargets = { "app", "file", "folder", "url", "uninstaller" };
        static readonly Regex Placeholder = new Regex(@"\{([A-Za-z][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

        public static ProductConfig Current
        {
            get { return current ?? (current = CreateDefault()); }
        }

        static ProductConfig CreateDefault()
        {
            var config = new ProductConfig();
            config.Normalize();
            return config;
        }

        public string EffectiveVersion
        {
            get { return string.IsNullOrWhiteSpace(runtimeVersion) ? Product.Version : runtimeVersion; }
        }

        public string DisplayName
        {
            get { return string.IsNullOrWhiteSpace(Product.DisplayName) ? Product.Name : Product.DisplayName; }
        }

        public string StartMenuDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    SafeFileName(Product.StartMenuFolder, Product.Name));
            }
        }

        public string DesktopShortcutName
        {
            get
            {
                if (Shortcuts.Desktop == null || !Shortcuts.Desktop.Enabled) return "";
                return Environment.ExpandEnvironmentVariables(Fill(Shortcuts.Desktop.Name, BaseVars())).Trim();
            }
        }

        public string DesktopLink
        {
            get
            {
                string name = DesktopShortcutName;
                if (string.IsNullOrWhiteSpace(name)) return null;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    SafeFileName(name, Product.Name) + ".lnk");
            }
        }

        public bool HasStartMenuShortcuts
        {
            get
            {
                bool any = Shortcuts.StartMenu != null
                    && Shortcuts.StartMenu.Any(s => s != null && s.Enabled && !string.IsNullOrWhiteSpace(s.Name));
                return any || !string.IsNullOrWhiteSpace(UninstallShortcutName);
            }
        }

        public bool HasDesktopShortcut
        {
            get { return !string.IsNullOrWhiteSpace(DesktopShortcutName); }
        }

        public string UninstallShortcutName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Product.UninstallShortcutName)) return "";
                return Environment.ExpandEnvironmentVariables(Fill(Product.UninstallShortcutName, BaseVars())).Trim();
            }
        }

        public void SetRuntimeVersion(string version)
        {
            if (!string.IsNullOrWhiteSpace(version)) runtimeVersion = version.Trim();
        }

        public void SetRuntimeInstallDir(string dir)
        {
            if (!string.IsNullOrWhiteSpace(dir)) runtimeInstallDir = Path.GetFullPath(dir);
        }

        /// <summary>把配置里的路径展开：先替换占位符，再展开 %ENV%。相对路径按安装目录解析。</summary>
        public string ResolveInstallPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string expanded = Environment.ExpandEnvironmentVariables(Fill(path, BaseVars())).Trim();
            if (expanded.Length == 0) return null;
            if (!Path.IsPathRooted(expanded))
            {
                string root = runtimeInstallDir ?? Product.DefaultInstallDir;
                expanded = Path.Combine(root, expanded);
            }
            return Path.GetFullPath(expanded);
        }

        public string Expand(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            return Environment.ExpandEnvironmentVariables(Fill(value, BaseVars())).Trim();
        }

        public string Text(string key, params (string Key, string Value)[] extra)
        {
            var vars = BaseVars();
            if (extra != null)
                foreach (var pair in extra)
                    vars[pair.Key] = pair.Value ?? "";
            return Fill(Lookup(key), vars);
        }

        public string FinishShortcutSentence(bool startMenu, bool desktop)
        {
            return BuildShortcutSentence(BaseVars(), startMenu, desktop, true);
        }

        public string PreserveConfirm()
        {
            var names = PreserveFolderNames();
            if (names.Count == 0) return "";
            return Text("Text.PreserveConfirm", ("PreserveList", string.Join(Text("Text.ListSeparator"), names)));
        }

        public List<string> PreserveFolderNames()
        {
            if (Uninstall == null || Uninstall.PreserveFolders == null) return new List<string>();
            return Uninstall.PreserveFolders
                .Where(f => f != null && f.Enabled && !string.IsNullOrWhiteSpace(f.Name))
                .Select(f => f.Name.Trim())
                .ToList();
        }

        public string DiagnosticsCommandPath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Diagnostics.Command)) return null;
                return ResolveInstallPath(Diagnostics.Command);
            }
        }

        public bool HasDiagnosticsTool
        {
            get
            {
                string path = DiagnosticsCommandPath;
                if (path == null) return false;
                if (string.IsNullOrWhiteSpace(runtimeInstallDir)) return true;
                return File.Exists(path);
            }
        }

        public static ProductConfig Load(string exePath, string[] args)
        {
            string explicitPath = CommandLine.Value(args, "/CONFIG=");
            string json = null;
            string source = null;

            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                source = Path.GetFullPath(explicitPath.Trim('"'));
                if (!File.Exists(source))
                    throw new FileNotFoundException(new ProductConfig().Text("Error.ConfigMissing", ("Path", source)));
                json = File.ReadAllText(source, Encoding.UTF8);
            }
            else
            {
                string exeDir = Path.GetDirectoryName(exePath);
                string beside = Path.Combine(exeDir, ".a11y-installer.config.json");
                if (!File.Exists(beside)) beside = Path.Combine(exeDir, "installer.config.json");
                if (File.Exists(beside))
                {
                    source = beside;
                    json = File.ReadAllText(beside, Encoding.UTF8);
                }
                else
                {
                    using (Stream stream = typeof(ProductConfig).Assembly
                        .GetManifestResourceStream("installer.config.json"))
                    {
                        if (stream != null)
                        {
                            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                                json = reader.ReadToEnd();
                            source = "（内嵌配置）";
                        }
                    }
                }
            }

            ProductConfig config;
            if (json == null)
            {
                config = new ProductConfig();
            }
            else
            {
                try
                {
                    var serializer = new JavaScriptSerializer
                    {
                        MaxJsonLength = int.MaxValue,
                        RecursionLimit = 100,
                    };
                    config = serializer.Deserialize<ProductConfig>(json) ?? new ProductConfig();
                }
                catch (Exception e)
                {
                    throw new InvalidDataException(
                        new ProductConfig().Text("Error.ConfigParse", ("Message", e.Message), ("Path", source)), e);
                }
            }

            config.RawJson = json;
            config.Normalize();
            current = config;
            return config;
        }

        /// <summary>补默认值并做安全校验；配置有错时直接报出来，不带着半个配置继续装。</summary>
        public void Normalize()
        {
            if (SchemaVersion > 1)
                throw new InvalidDataException("Unsupported schemaVersion: " + SchemaVersion + " (this build supports 1).");

            Product = Product ?? new ProductInfo();
            Install = Install ?? new InstallOptions();
            Uninstall = Uninstall ?? new UninstallOptions();
            Shortcuts = Shortcuts ?? new ShortcutOptions();
            Diagnostics = Diagnostics ?? new DiagnosticsOptions();
            Links = Links ?? new LinkOptions();
            Ui = Ui ?? new UiOptions();
            Strings = Strings ?? new Dictionary<string, string>(StringComparer.Ordinal);

            Product.Id = SafeId(Product.Id, "your-product");
            Product.Name = TrimOr(Product.Name, "Your Product");
            Product.DisplayName = (Product.DisplayName ?? "").Trim();
            Product.Version = TrimOr(Product.Version, "0.0.0");
            Product.Publisher = TrimOr(Product.Publisher, "Unknown Publisher");

            Product.AppExe = SafeRelativePath(Product.AppExe, "app\\YourApp.exe");
            Product.DefaultInstallDir = ResolveConfigPath(
                Product.DefaultInstallDir,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Product.Id));
            Product.UserDataDir = ResolveConfigPath(
                Product.UserDataDir,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.Id));
            Product.RegistryKey = NormalizeRegistryKey(
                Product.RegistryKey,
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Product.Id);
            Product.StartMenuFolder = SafeFileName(
                Environment.ExpandEnvironmentVariables(Product.StartMenuFolder ?? ""),
                Product.Name);
            Product.UninstallerName = SafeExeName(Product.UninstallerName, "Uninstall.exe");
            Product.UninstallShortcutName = Product.UninstallShortcutName ?? "";

            if (Product.ProcessNames == null) Product.ProcessNames = new List<string>();
            Product.ProcessNames = Product.ProcessNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Path.GetFileNameWithoutExtension(n.Trim().Trim('"')))
                .Where(n => n.Length > 0 && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (Product.ProcessNames.Count == 0)
                Product.ProcessNames.Add(Path.GetFileNameWithoutExtension(Product.AppExe));

            Install.ReplaceDirectories = (Install.ReplaceDirectories ?? new List<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => d.Trim().Replace('/', '\\').Trim('\\'))
                .Where(IsSimpleRelativePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (Install.ReplaceDirectories.Count == 0)
                Install.ReplaceDirectories = new List<string> { "app", "help" };
            Install.BrowseSubfolder = SafeFileName(Install.BrowseSubfolder, Product.Name);
            Install.Launch = Install.Launch ?? new LaunchOptions();
            Install.Launch.Arguments = Install.Launch.Arguments ?? "";
            if (Install.Launch.WaitSeconds < 0) Install.Launch.WaitSeconds = 0;
            if (Install.Launch.WaitSeconds > 60) Install.Launch.WaitSeconds = 60;

            Uninstall.PreserveFolders = (Uninstall.PreserveFolders ?? new List<PreserveFolder>())
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name))
                .Select(f =>
                {
                    f.Name = SafeFileName(f.Name, "");
                    f.NoteFile = Path.GetFileName((f.NoteFile ?? "").Trim());
                    return f;
                })
                .Where(f => f.Name.Length > 0)
                .ToList();

            Shortcuts.StartMenu = (Shortcuts.StartMenu ?? new List<ShortcutConfig>())
                .Where(s => s != null)
                .ToList();
            foreach (var shortcut in Shortcuts.StartMenu)
                NormalizeShortcut(shortcut, "shortcuts.startMenu");
            if (Shortcuts.Desktop == null) Shortcuts.Desktop = new ShortcutConfig { Enabled = false };
            NormalizeShortcut(Shortcuts.Desktop, "shortcuts.desktop");

            Diagnostics.Command = (Diagnostics.Command ?? "").Trim();
            Diagnostics.ReportFileName = TrimOr(Diagnostics.ReportFileName, "diagnostics-report.txt");
            Diagnostics.ShortcutName = TrimOr(Diagnostics.ShortcutName, "Diagnostics");
            Diagnostics.SupportUrl = (Diagnostics.SupportUrl ?? "").Trim();

            Links.Homepage = (Links.Homepage ?? "").Trim();
            Links.Download = (Links.Download ?? "").Trim();
            Links.Update = (Links.Update ?? "").Trim();
            Links.Support = (Links.Support ?? "").Trim();

            Ui.FontFamily = TrimOr(Ui.FontFamily, "Microsoft YaHei UI");
            if (Ui.FontSize < 6 || Ui.FontSize > 24) Ui.FontSize = 10;
        }

        void NormalizeShortcut(ShortcutConfig shortcut, string where)
        {
            shortcut.Name = shortcut.Name ?? "";
            shortcut.Target = TrimOr(shortcut.Target, "app").ToLowerInvariant();
            if (!ValidTargets.Contains(shortcut.Target))
                throw new InvalidDataException(where + ".target is not supported: " + shortcut.Target
                    + " (use app, file, folder, url, or uninstaller).");
            shortcut.Path = shortcut.Path ?? "";
            shortcut.Arguments = shortcut.Arguments ?? "";
            shortcut.Description = shortcut.Description ?? "";
        }

        /// <summary>注册表里登记的旧安装位置；目录里要有安装标记或主程序才算。</summary>
        public static ExistingInstall FindExisting(ProductConfig config)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(config.Product.RegistryKey))
                {
                    string dir = key?.GetValue("InstallLocation") as string;
                    if (string.IsNullOrWhiteSpace(dir)) return null;
                    dir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(dir.Trim()));
                    if (!Directory.Exists(dir)) return null;
                    bool looksInstalled = InstallMarker.Matches(dir, config)
                        || File.Exists(Path.Combine(dir, config.Product.AppExe));
                    if (!looksInstalled) return null;
                    return new ExistingInstall
                    {
                        Dir = dir,
                        Version = (key.GetValue("DisplayVersion") as string) ?? "",
                    };
                }
            }
            catch
            {
                return null;
            }
        }

        Dictionary<string, string> BaseVars()
        {
            var vars = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ProductId"] = Product.Id,
                ["ProductName"] = Product.Name,
                ["DisplayName"] = DisplayName,
                ["Publisher"] = Product.Publisher,
                ["Version"] = EffectiveVersion,
                ["VersionText"] = string.IsNullOrWhiteSpace(EffectiveVersion) ? "" : " " + EffectiveVersion,
                ["DefaultDir"] = Product.DefaultInstallDir,
                ["UserDataDir"] = Product.UserDataDir,
                ["InstallDir"] = runtimeInstallDir ?? "",
                ["StartMenuFolder"] = Product.StartMenuFolder,
                ["Homepage"] = Links.Homepage,
                ["DownloadUrl"] = Links.Download,
                ["UpdateUrl"] = Links.Update,
                ["SupportUrl"] = string.IsNullOrWhiteSpace(Diagnostics.SupportUrl) ? Links.Support : Diagnostics.SupportUrl,
                ["ReportFileName"] = Diagnostics.ReportFileName,
                ["ExistingDir"] = "",
                ["ExistingVersion"] = "",
                ["Page"] = "",
                ["Total"] = "",
                ["PageTitle"] = "",
            };

            vars["UninstallShortcut"] = string.IsNullOrWhiteSpace(Product.UninstallShortcutName)
                ? ""
                : Environment.ExpandEnvironmentVariables(Fill(Product.UninstallShortcutName, vars)).Trim();

            string desktopName = "";
            if (Shortcuts.Desktop != null && Shortcuts.Desktop.Enabled)
                desktopName = Environment.ExpandEnvironmentVariables(Fill(Shortcuts.Desktop.Name, vars)).Trim();
            vars["DesktopShortcutName"] = desktopName;

            var names = StartMenuShortcutNames(vars);
            vars["ShortcutList"] = string.Join(Lookup("Text.ListSeparator"), names);
            vars["ShortcutSentence"] = BuildShortcutSentence(vars, true, true, false);
            vars["FinishShortcutSentence"] = BuildShortcutSentence(vars, true, true, true);

            vars["DiagnosticsShortcutName"] = FindDiagnosticsShortcutName(vars);
            bool diagnosticsAvailable = false;
            if (!string.IsNullOrWhiteSpace(Diagnostics.Command))
            {
                try
                {
                    string diag = Environment.ExpandEnvironmentVariables(Fill(Diagnostics.Command, vars)).Trim();
                    if (!Path.IsPathRooted(diag))
                        diag = Path.Combine(runtimeInstallDir ?? Product.DefaultInstallDir, diag);
                    diag = Path.GetFullPath(diag);
                    diagnosticsAvailable = string.IsNullOrWhiteSpace(runtimeInstallDir) || File.Exists(diag);
                }
                catch
                {
                    diagnosticsAvailable = false;
                }
            }
            vars["DiagnosticsHint"] = diagnosticsAvailable
                ? FillKey(HasMatchingDiagnosticsShortcut() ? "Text.DiagnosticsHint" : "Text.DiagnosticsHintNoShortcut", vars)
                : "";
            vars["SupportHint"] = string.IsNullOrWhiteSpace(vars["SupportUrl"])
                ? ""
                : FillKey("Text.SupportHint", vars);
            vars["UninstallHint"] = string.IsNullOrWhiteSpace(vars["UninstallShortcut"])
                ? FillKey("Text.UninstallHintNoShortcut", vars)
                : FillKey("Text.UninstallHint", vars);

            return vars;
        }

        List<string> StartMenuShortcutNames(Dictionary<string, string> vars)
        {
            var names = new List<string>();
            if (Shortcuts.StartMenu != null)
            {
                foreach (var shortcut in Shortcuts.StartMenu)
                {
                    if (shortcut == null || !shortcut.Enabled || string.IsNullOrWhiteSpace(shortcut.Name)) continue;
                    string name = Environment.ExpandEnvironmentVariables(Fill(shortcut.Name, vars)).Trim();
                    if (name.Length > 0) names.Add(name);
                }
            }
            if (!string.IsNullOrWhiteSpace(vars["UninstallShortcut"])) names.Add(vars["UninstallShortcut"]);
            return names;
        }

        string BuildShortcutSentence(Dictionary<string, string> vars, bool startMenu, bool desktop, bool afterInstall)
        {
            var parts = new List<string>();
            if (startMenu)
            {
                var names = StartMenuShortcutNames(vars);
                if (names.Count > 0)
                {
                    var copy = new Dictionary<string, string>(vars, StringComparer.Ordinal)
                    {
                        ["ShortcutList"] = string.Join(Lookup("Text.ListSeparator"), names),
                    };
                    parts.Add(FillKey(afterInstall ? "Text.FinishShortcutList" : "Text.ShortcutList", copy));
                }
            }
            if (desktop && !string.IsNullOrWhiteSpace(vars["DesktopShortcutName"]))
                parts.Add(FillKey(afterInstall ? "Text.FinishDesktopShortcut" : "Text.DesktopShortcut", vars));
            if (parts.Count == 0)
                return FillKey(afterInstall ? "Text.NoShortcutsAfter" : "Text.NoShortcuts", vars);
            return string.Join(" ", parts);
        }

        bool HasMatchingDiagnosticsShortcut()
        {
            if (Shortcuts.StartMenu == null) return false;
            string wanted = (Diagnostics.Command ?? "").Replace('/', '\\').Trim();
            return Shortcuts.StartMenu.Any(s => s != null && s.Enabled
                && string.Equals((s.Path ?? "").Replace('/', '\\').Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        }

        string FindDiagnosticsShortcutName(Dictionary<string, string> vars)
        {
            if (Shortcuts.StartMenu != null)
            {
                string wanted = (Diagnostics.Command ?? "").Replace('/', '\\').Trim();
                foreach (var shortcut in Shortcuts.StartMenu)
                {
                    if (shortcut == null || !shortcut.Enabled) continue;
                    if (!string.Equals((shortcut.Path ?? "").Replace('/', '\\').Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string name = Environment.ExpandEnvironmentVariables(Fill(shortcut.Name, vars)).Trim();
                    if (name.Length > 0) return name;
                }
            }
            return Diagnostics.ShortcutName;
        }

        string Lookup(string key)
        {
            string value;
            if (Strings != null && Strings.TryGetValue(key, out value) && value != null) return value;
            if (DefaultStrings.TryGetValue(key, out value)) return value;
            return key;
        }

        string FillKey(string key, IDictionary<string, string> vars)
        {
            return Fill(Lookup(key), vars);
        }

        static string Fill(string template, IDictionary<string, string> vars)
        {
            if (string.IsNullOrEmpty(template)) return "";
            return Placeholder.Replace(template, match =>
            {
                string value;
                return vars.TryGetValue(match.Groups[1].Value, out value) ? value ?? "" : match.Value;
            });
        }

        static string ResolveConfigPath(string value, string fallback)
        {
            try
            {
                string path = Environment.ExpandEnvironmentVariables((value ?? "").Trim());
                if (path.Length == 0) path = fallback;
                if (!Path.IsPathRooted(path))
                    path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), path);
                return Path.GetFullPath(path);
            }
            catch
            {
                return Path.GetFullPath(fallback);
            }
        }

        static string NormalizeRegistryKey(string value, string fallback)
        {
            string key = (value ?? "").Trim().Replace('/', '\\').Trim('\\');
            bool currentUser = false;
            foreach (string prefix in new[] { "HKEY_CURRENT_USER\\", "HKCU\\" })
            {
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    key = key.Substring(prefix.Length).Trim('\\');
                    currentUser = true;
                    break;
                }
            }
            if (!currentUser && (key.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("HKU\\", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("HKCR\\", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("HKCC\\", StringComparison.OrdinalIgnoreCase)))
                return fallback;
            if (key.Length == 0) return fallback;
            var parts = key.Split('\\');
            if (parts.Any(p => p.Length == 0 || p == "." || p == "..")) return fallback;
            key = string.Join("\\", parts);
            // 卸载会 DeleteSubKeyTree，只允许“卸载”子树下的子键，防止误删 Software 这类父级。
            const string uninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            if (!key.StartsWith(uninstallRoot + "\\", StringComparison.OrdinalIgnoreCase))
                return fallback;
            return key;
        }

        static string SafeId(string value, string fallback)
        {
            string id = (value ?? "").Trim();
            var sb = new StringBuilder();
            foreach (char c in id)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else if (c == ' ' || c == '.') sb.Append('-');
            }
            id = sb.ToString().Trim('-', '.', '_');
            return id.Length == 0 ? fallback : id;
        }

        static string SafeRelativePath(string value, string fallback)
        {
            string path = (value ?? "").Replace('/', '\\').Trim().Trim('"');
            if (path.Length == 0 || Path.IsPathRooted(path)) return fallback;
            var parts = path.Split('\\').Where(p => p.Length > 0).ToArray();
            if (parts.Length == 0 || parts.Any(p => p == "." || p == "..")) return fallback;
            return string.Join("\\", parts);
        }

        static bool IsSimpleRelativePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            string path = value.Replace('/', '\\').Trim('\\');
            if (path.Length == 0 || Path.IsPathRooted(path)) return false;
            return path.Split('\\').All(p => p.Length > 0 && p != "." && p != "..");
        }

        static string SafeExeName(string value, string fallback)
        {
            string name = Path.GetFileName((value ?? "").Trim().Trim('"'));
            if (name.Length == 0) name = fallback;
            var invalid = Path.GetInvalidFileNameChars();
            if (name.IndexOfAny(invalid) >= 0) name = fallback;
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
            return name;
        }

        internal static string SafeFileName(string value, string fallback)
        {
            string name = (value ?? "").Trim();
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in name)
                sb.Append(c == '\\' || c == '/' || invalid.Contains(c) ? '-' : c);
            name = sb.ToString().Trim().TrimEnd('.');
            if (name.Length == 0 || name == "." || name == "..") name = fallback;
            name = (name ?? "").Trim();
            if (name.Length == 0) name = "item";
            if (name.Length > 120) name = name.Substring(0, 120).TrimEnd('.', ' ');
            return name;
        }

        static string TrimOr(string value, string fallback)
        {
            string text = (value ?? "").Trim();
            return text.Length == 0 ? fallback : text;
        }

        static readonly Dictionary<string, string> DefaultStrings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Window.Title"] = "{ProductName} 安装向导",
            ["Window.StepTitle"] = "{ProductName} 安装向导 - 第 {Page} 步，共 {Total} 步：{PageTitle}",
            ["Page.1.Title"] = "欢迎",
            ["Page.2.Title"] = "选择安装位置",
            ["Page.3.Title"] = "选择快捷方式",
            ["Page.4.Title"] = "正在安装",
            ["Page.5.Title"] = "安装完成",
            ["Page.Welcome"] = "欢迎安装 {ProductName}{VersionText}。\r\n\r\n安装向导会把程序文件放到你选择的文件夹，并创建快捷方式。所有文件只装在你自己的用户目录，不需要管理员权限。\r\n\r\n这个向导使用标准 Windows 控件，读屏软件可以逐项朗读；每进入一页，焦点先落在本页说明上。\r\n\r\n按回车进入下一步，按 Esc 取消。",
            ["Page.Location.New"] = "请选择安装位置。\r\n\r\n默认装在你的用户目录下：{DefaultDir}\r\n\r\n你的设置和数据保存在 {UserDataDir}，重装或升级都不会丢失。\r\n\r\n按 Tab 键到“安装位置”编辑框，可以直接修改；也可以用“浏览”按钮选文件夹。",
            ["Page.Location.Existing"] = "请选择安装位置。\r\n\r\n检测到已经装过 {ProductName}（版本 {ExistingVersion}），位置是：{ExistingDir}\r\n\r\n默认装回原来的位置，覆盖旧版本的程序文件。你的设置和数据保存在 {UserDataDir}，不会丢失。\r\n\r\n按 Tab 键到“安装位置”编辑框，可以直接修改；也可以用“浏览”按钮选文件夹。",
            ["Page.Shortcuts"] = "请选择要创建的快捷方式。可以按空格键切换。\r\n\r\n{ShortcutSentence}\r\n\r\n按回车开始安装。",
            ["Page.Installing"] = "正在安装，请稍候。下面是进度条和当前步骤。",
            ["Page.Finished"] = "安装完成。\r\n\r\n{FinishShortcutSentence}\r\n\r\n{DiagnosticsHint}{SupportHint}\r\n\r\n{UninstallHint}\r\n\r\n按回车完成。",
            ["Button.Back"] = "上一步(&B)",
            ["Button.Next"] = "下一步(&N)",
            ["Button.Install"] = "安装(&I)",
            ["Button.Finish"] = "完成(&F)",
            ["Button.Cancel"] = "取消",
            ["Button.Browse"] = "浏览(&R)...",
            ["Check.StartMenu"] = "在开始菜单创建“{StartMenuFolder}”文件夹(&S)",
            ["Check.Desktop"] = "在桌面创建“{DesktopShortcutName}”快捷方式(&D)",
            ["Check.Launch"] = "安装完成后启动 {ProductName}(&P)",
            ["Label.InstallDir"] = "安装位置(&L)：",
            ["Label.Space"] = "需要空间约 {TotalMb} MB{FreeText}。",
            ["Label.SpaceFree"] = "，所在磁盘剩余 {FreeMb} MB",
            ["Accessible.InstallDir"] = "安装位置",
            ["Accessible.Browse"] = "浏览，选择其他文件夹",
            ["Accessible.Progress"] = "安装进度",
            ["Accessible.PageDescription"] = "第 {Page} 步，共 {Total} 步：{PageTitle}",
            ["Status.Ready"] = "准备安装",
            ["Status.CheckingRunning"] = "正在检查程序是否在运行",
            ["Status.Copying"] = "正在复制文件，已完成百分之 {Percent}",
            ["Status.InstallingUninstaller"] = "正在安装卸载程序",
            ["Status.CreatingStartMenu"] = "正在创建开始菜单快捷方式",
            ["Status.CreatingDesktop"] = "正在创建桌面快捷方式",
            ["Status.Registering"] = "正在登记到“应用和功能”",
            ["Status.Done"] = "安装完成",
            ["Status.Launching"] = "正在启动程序",
            ["Error.Title"] = "{ProductName} 安装",
            ["Error.Generic"] = "出错了：{Message}",
            ["Error.InstallFailed"] = "安装失败：{Message}",
            ["Error.InstallingClose"] = "正在安装，请等安装完成。",
            ["Error.CancelConfirm"] = "确定要取消安装吗？",
            ["Error.DirEmpty"] = "请填写安装位置。",
            ["Error.DirNotRooted"] = "安装位置要写完整路径，例如 {DefaultDir}",
            ["Error.DirIsFile"] = "这个位置是一个文件，不是文件夹，请换一个位置。",
            ["Error.DirNotEmpty"] = "这个文件夹里已经有别的文件或别的程序，为了不误删，请选一个空文件夹或新文件夹。",
            ["Error.DirUnsafe"] = "为了安全，不能直接安装到磁盘根目录、Windows 系统目录或用户目录本身，请换一个文件夹。",
            ["Error.DirNeedsAdmin"] = "这个位置需要管理员权限。本安装程序按用户安装，请换一个你的用户目录里的文件夹。",
            ["Error.DiskSpace"] = "磁盘空间不够：需要约 {NeededMb} MB，{DriveName} 只剩 {FreeMb} MB。",
            ["Error.DirInvalid"] = "安装位置无效：{Message}",
            ["Error.PathTooLong"] = "安装位置太深，完整路径会超过 Windows 的 260 字符限制，请换一个短一些的文件夹。",
            ["Error.AppRunning"] = "{ProductName} 还在运行，请先退出再继续。",
            ["Error.PayloadMismatch"] = "这个安装包属于“{PayloadProduct}”，当前安装程序配置的是“{ProductName}”，不能安装。",
            ["Error.LaunchFailed"] = "{ProductName} 无法运行：{Message}\r\n\r\n可能被安全软件拦截。{DiagnosticsHint}{SupportHint}",
            ["Error.LaunchExited"] = "{ProductName} 启动后很快就退出了（退出码 {Code}，十六进制 0x{CodeHex}），没能正常运行。\r\n\r\n{DiagnosticsHint}{SupportHint}",
            ["Error.ConfigMissing"] = "找不到配置文件：{Path}",
            ["Error.ConfigParse"] = "配置文件无法解析：{Message}\r\n文件：{Path}",
            ["Error.SelectFolder"] = "选择安装 {ProductName} 的文件夹（会在里面直接安装）",
            ["Uninstall.Title"] = "卸载 {ProductName}",
            ["Uninstall.Confirm"] = "确定要卸载 {ProductName} 吗？\r\n\r\n会删除：{InstallDir}，以及开始菜单和桌面上的快捷方式。\r\n不会删除：{UserDataDir}。{PreserveConfirm}",
            ["Uninstall.NotInstallDir"] = "这里不是 {ProductName} 的安装目录，无法卸载：{InstallDir}",
            ["Uninstall.NoMarker"] = "这个文件夹里找不到 {ProductName} 的安装标记，为了安全，不能删除：{InstallDir}\r\n\r\n如果这是旧版本留下的目录，请先重新安装一次，再卸载。",
            ["Uninstall.Running"] = "{ProductName} 还在运行，请先退出再卸载。",
            ["Uninstall.Partial"] = "部分文件没能删除：{Message}\r\n可以手动删除文件夹：{InstallDir}",
            ["Uninstall.Done"] = "{ProductName} 已卸载。你的设置和数据保留在 {UserDataDir}。{PreserveNote}",
            ["Text.ShortcutList"] = "开始菜单的“{StartMenuFolder}”文件夹里会有：{ShortcutList}。",
            ["Text.DesktopShortcut"] = "桌面上会创建“{DesktopShortcutName}”快捷方式。",
            ["Text.FinishShortcutList"] = "开始菜单的“{StartMenuFolder}”文件夹里有：{ShortcutList}。",
            ["Text.FinishDesktopShortcut"] = "桌面上有“{DesktopShortcutName}”快捷方式。",
            ["Text.NoShortcuts"] = "不会创建快捷方式。",
            ["Text.NoShortcutsAfter"] = "没有创建快捷方式。",
            ["Text.ListSeparator"] = "、",
            ["Text.UnknownVersion"] = "未知",
            ["Text.DiagnosticsHint"] = "如果 {ProductName} 打不开，可以运行开始菜单里的“{DiagnosticsShortcutName}”，把桌面上的“{ReportFileName}”发给开发者。",
            ["Text.DiagnosticsHintNoShortcut"] = "如果 {ProductName} 打不开，可以运行安装目录里的诊断工具，把桌面上的“{ReportFileName}”发给开发者。",
            ["Text.SupportHint"] = "如果问题反复出现，可以访问 {SupportUrl}。",
            ["Text.UninstallHint"] = "以后要卸载，可以用开始菜单里的“{UninstallShortcut}”，或者在 Windows 设置的“应用和功能”里卸载。",
            ["Text.UninstallHintNoShortcut"] = "以后要卸载，可以在 Windows 设置的“应用和功能”里卸载。",
            ["Text.PreserveConfirm"] = "\r\n\r\n会保留安装目录里的：{PreserveList}。",
            ["Text.PreserveNote"] = "\r\n\r\n安装目录里的“{PreserveList}”已保留：{InstallDir}，不需要时可以手动删除。",
        };
    }

    static class CommandLine
    {
        public static bool Has(string[] args, string name)
        {
            return args != null && args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        }

        public static string Value(string[] args, string prefix)
        {
            if (args == null) return null;
            string value = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            return value == null ? null : value.Substring(prefix.Length).Trim('"');
        }
    }
}
