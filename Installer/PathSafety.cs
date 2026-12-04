// 安装目录的安全检查：向导和静默安装共用，避免把系统目录或无关目录当成安装目录。
using System;
using System.IO;
using System.Linq;

namespace A11ySetup
{
    static class PathSafety
    {
        /// <summary>返回错误文案；目录可用时返回 null。</summary>
        public static string Validate(string dir, ProductConfig config, int maxEntryPathLength)
        {
            if (string.IsNullOrWhiteSpace(dir)) return config.Text("Error.DirEmpty");

            string full;
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(dir.Trim());
                if (!Path.IsPathRooted(expanded)) return config.Text("Error.DirNotRooted");
                full = Path.GetFullPath(expanded);
            }
            catch (Exception e)
            {
                return config.Text("Error.DirInvalid", ("Message", e.Message));
            }

            if (File.Exists(full)) return config.Text("Error.DirIsFile");

            string trimmed = full.TrimEnd('\\');
            string root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\');
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string usersRoot = string.IsNullOrWhiteSpace(profile)
                ? null
                : Path.GetDirectoryName(profile.TrimEnd('\\'));
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            if (string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(windows) && IsSameOrUnder(full, windows))
                || (!string.IsNullOrWhiteSpace(common) && IsSameOrUnder(full, common))
                || (!string.IsNullOrWhiteSpace(profile)
                    && string.Equals(trimmed, profile.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(usersRoot)
                    && string.Equals(trimmed, usersRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                return config.Text("Error.DirUnsafe");

            if ((!string.IsNullOrWhiteSpace(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                    && IsSameOrUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)))
                || (!string.IsNullOrWhiteSpace(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))
                    && IsSameOrUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))))
                return config.Text("Error.DirNeedsAdmin");

            // 不要把桌面、文档、AppData 根目录等当成安装目录：以后用户往里放的文件会被整个删掉。
            foreach (Environment.SpecialFolder folder in new[]
            {
                Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolder.MyMusic,
                Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolder.MyVideos,
                Environment.SpecialFolder.Favorites,
                Environment.SpecialFolder.StartMenu,
                Environment.SpecialFolder.Programs,
                Environment.SpecialFolder.Startup,
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.CommonDesktopDirectory,
            })
            {
                string path = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(path)
                    && string.Equals(trimmed, path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return config.Text("Error.DirUnsafe");
            }
            string temp = Path.GetTempPath().TrimEnd('\\');
            if (!string.IsNullOrWhiteSpace(temp)
                && string.Equals(trimmed, temp, StringComparison.OrdinalIgnoreCase))
                return config.Text("Error.DirUnsafe");

            try
            {
                bool hasEntries = Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any();
                if (hasEntries && !LooksLikeOurs(full, config))
                    return config.Text("Error.DirNotEmpty");
            }
            catch (Exception e)
            {
                return config.Text("Error.DirInvalid", ("Message", e.Message));
            }

            if (full.Length + 1 + maxEntryPathLength > 250)
                return config.Text("Error.PathTooLong");

            return null;
        }

        /// <summary>目录里已有本产品的标记，或者看起来是早期没有标记的安装。</summary>
        public static bool LooksLikeOurs(string dir, ProductConfig config)
        {
            return InstallMarker.Matches(dir, config)
                || (File.Exists(Path.Combine(dir, config.Product.AppExe))
                    && File.Exists(Path.Combine(dir, config.Product.UninstallerName)));
        }

        static bool IsSameOrUnder(string path, string root)
        {
            if (string.IsNullOrWhiteSpace(root)) return false;
            string p = path.TrimEnd('\\');
            string r = root.TrimEnd('\\');
            return string.Equals(p, r, StringComparison.OrdinalIgnoreCase)
                || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
