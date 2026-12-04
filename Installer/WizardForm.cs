// 安装向导界面：欢迎 → 安装位置 → 快捷方式 → 安装中 → 完成。
// 读屏友好：全部是标准控件；每页一个只读说明框，进入该页时焦点落在说明框上，读屏会读出本页内容；
// 回车 = 下一步/安装/完成，Esc = 取消；Alt 加按钮上带下划线的字母可以直接按。
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace A11ySetup
{
    sealed class WizardForm : Form
    {
        readonly ProductConfig config;
        readonly Payload payload;
        readonly Panel[] pages;
        readonly TextBox[] descriptions;
        readonly string[] titles;
        int page;

        readonly Button back;
        readonly Button next;
        readonly Button cancel;
        readonly TextBox dirBox;
        readonly Button browse;
        readonly Label spaceLabel;
        readonly CheckBox startMenuBox;
        readonly CheckBox desktopBox;
        readonly ProgressBar progress;
        readonly Label status;
        readonly CheckBox runBox;

        InstallJob job;
        bool installing, finished;

        public WizardForm(ProductConfig config, Payload payload)
        {
            this.config = config;
            this.payload = payload;
            config.SetRuntimeVersion(payload.Version);

            Font formFont = null;
            try { formFont = new Font(config.Ui.FontFamily, (float)config.Ui.FontSize); } catch { }
            Font = formFont ?? SystemFonts.MessageBoxFont;

            ClientSize = new Size(640, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;
            AccessibleName = config.Text("Window.Title");
            Text = config.Text("Window.Title");

            titles = new[]
            {
                config.Text("Page.1.Title"),
                config.Text("Page.2.Title"),
                config.Text("Page.3.Title"),
                config.Text("Page.4.Title"),
                config.Text("Page.5.Title"),
            };

            ExistingInstall existing = ProductConfig.FindExisting(config);
            string existingVersion = existing == null ? "" : string.IsNullOrWhiteSpace(existing.Version)
                ? config.Text("Text.UnknownVersion")
                : existing.Version;
            string[] texts =
            {
                config.Text("Page.Welcome"),
                existing != null
                    ? config.Text("Page.Location.Existing",
                        ("ExistingDir", existing.Dir), ("ExistingVersion", existingVersion))
                    : config.Text("Page.Location.New"),
                config.Text("Page.Shortcuts"),
                config.Text("Page.Installing"),
                config.Text("Page.Finished"),
            };

            pages = new Panel[texts.Length];
            descriptions = new TextBox[texts.Length];
            for (int i = 0; i < texts.Length; i++)
            {
                var panel = new Panel { Location = new Point(16, 12), Size = new Size(608, 340), Visible = false };
                var desc = new TextBox
                {
                    Text = texts[i],
                    ReadOnly = true,
                    Multiline = true,
                    BorderStyle = BorderStyle.None,
                    TabStop = true,
                    BackColor = SystemColors.Control,
                    Location = new Point(0, 0),
                    Width = 608,
                    ScrollBars = ScrollBars.Vertical,
                    WordWrap = true,
                    AccessibleName = config.Text("Accessible.PageDescription",
                        ("Page", (i + 1).ToString()), ("Total", texts.Length.ToString()), ("PageTitle", titles[i])),
                    AccessibleRole = AccessibleRole.StaticText,
                };
                desc.Height = i == 1 || i == 2 ? 120 : i == 3 ? 40 : i == 4 ? 230 : 330;
                panel.Controls.Add(desc);
                pages[i] = panel;
                descriptions[i] = desc;
                Controls.Add(panel);
            }

            back = new Button { Text = config.Text("Button.Back"), AutoSize = true };
            next = new Button { Text = config.Text("Button.Next"), AutoSize = true };
            cancel = new Button { Text = config.Text("Button.Cancel"), AutoSize = true };
            dirBox = new TextBox
            {
                AccessibleName = config.Text("Accessible.InstallDir"),
                Text = existing?.Dir ?? config.Product.DefaultInstallDir,
            };
            browse = new Button
            {
                Text = config.Text("Button.Browse"),
                AutoSize = true,
                AccessibleName = config.Text("Accessible.Browse"),
            };
            spaceLabel = new Label { AutoSize = true };
            startMenuBox = new CheckBox
            {
                Text = config.Text("Check.StartMenu"),
                AutoSize = true,
                Enabled = config.HasStartMenuShortcuts,
                Checked = config.HasStartMenuShortcuts && config.Install.CreateStartMenuByDefault,
            };
            desktopBox = new CheckBox
            {
                Text = config.Text("Check.Desktop"),
                AutoSize = true,
                Enabled = config.HasDesktopShortcut,
                Checked = config.HasDesktopShortcut && config.Install.CreateDesktopByDefault,
            };
            progress = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 24,
                AccessibleName = config.Text("Accessible.Progress"),
            };
            status = new Label
            {
                AutoSize = true,
                Text = config.Text("Status.Ready"),
                AccessibleName = config.Text("Status.Ready"),
            };
            runBox = new CheckBox
            {
                Text = config.Text("Check.Launch"),
                AutoSize = true,
                Checked = config.Install.Launch.Enabled,
                Visible = config.Install.Launch.Enabled,
            };

            var dirLabel = new Label
            {
                Text = config.Text("Label.InstallDir"),
                AutoSize = true,
                Location = new Point(0, 130),
            };
            dirBox.Location = new Point(0, 156);
            dirBox.Width = 480;
            browse.Location = new Point(490, 154);
            spaceLabel.Location = new Point(0, 196);
            dirBox.TextChanged += (s, e) => UpdateSpace();
            browse.Click += (s, e) => Browse();
            pages[1].Controls.AddRange(new Control[] { dirLabel, dirBox, browse, spaceLabel });

            startMenuBox.Location = new Point(0, 130);
            desktopBox.Location = new Point(0, 166);
            pages[2].Controls.AddRange(new Control[] { startMenuBox, desktopBox });

            progress.Location = new Point(0, 60);
            progress.Width = 608;
            status.Location = new Point(0, 100);
            pages[3].Controls.AddRange(new Control[] { progress, status });

            runBox.Location = new Point(0, 250);
            pages[4].Controls.Add(runBox);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Bottom,
                Height = 52,
                Padding = new Padding(12, 10, 12, 10),
            };
            buttons.Controls.AddRange(new Control[] { cancel, next, back });
            Controls.Add(buttons);

            back.Click += (s, e) => Go(page - 1);
            next.Click += (s, e) => Next();
            cancel.Click += (s, e) => Close();
            AcceptButton = next;
            CancelButton = cancel;
            FormClosing += (s, e) =>
            {
                if (installing)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, config.Text("Error.InstallingClose"), Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!finished && page > 0 && page < 3 &&
                    MessageBox.Show(this, config.Text("Error.CancelConfirm"), Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    e.Cancel = true;
                }
            };
            Shown += (s, e) => Go(0);
            UpdateSpace();
        }

        void Go(int target)
        {
            if (target < 0 || target >= pages.Length) return;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == target;
            page = target;
            Text = config.Text("Window.StepTitle",
                ("Page", (page + 1).ToString()),
                ("Total", pages.Length.ToString()),
                ("PageTitle", titles[page]));
            AccessibleName = Text;
            back.Enabled = page == 1 || page == 2;
            back.Visible = page < 3;
            cancel.Visible = page < 3;
            next.Enabled = page != 3;
            next.Text = page == 2 ? config.Text("Button.Install")
                : page == 4 ? config.Text("Button.Finish")
                : config.Text("Button.Next");
            descriptions[page].Focus();
            descriptions[page].Select(0, 0);
        }

        void Next()
        {
            switch (page)
            {
                case 0:
                    Go(1);
                    break;
                case 1:
                    string error = CheckDir();
                    if (error != null)
                    {
                        MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        dirBox.Focus();
                        return;
                    }
                    Go(2);
                    break;
                case 2:
                    StartInstall();
                    break;
                case 4:
                    finished = true;
                    if (runBox.Visible && runBox.Checked && job != null && !LaunchAndWatch()) return;
                    Close();
                    break;
            }
        }

        string CheckDir()
        {
            string raw = dirBox.Text.Trim();
            string safety = PathSafety.Validate(raw, config, payload.MaxEntryPathLength);
            if (safety != null) return safety;
            try
            {
                string dir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw));
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(dir));
                    long needed = payload.TotalBytes + 50L * 1024 * 1024;
                    if (drive.AvailableFreeSpace < needed)
                    {
                        return config.Text("Error.DiskSpace",
                            ("NeededMb", (payload.TotalBytes / 1048576 + 50).ToString()),
                            ("DriveName", drive.Name),
                            ("FreeMb", (drive.AvailableFreeSpace / 1048576).ToString()));
                    }
                }
                catch
                {
                    // UNC 路径或不可用磁盘：空间检查跳过，让安装本身报具体错误。
                }
                dirBox.Text = dir.TrimEnd('\\');
                return null;
            }
            catch (Exception e)
            {
                return config.Text("Error.DirInvalid", ("Message", e.Message));
            }
        }

        void UpdateSpace()
        {
            string freeText = "";
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dirBox.Text.Trim())));
                freeText = config.Text("Label.SpaceFree",
                    ("FreeMb", (drive.AvailableFreeSpace / 1048576).ToString()));
            }
            catch
            {
            }
            spaceLabel.Text = config.Text("Label.Space",
                ("TotalMb", (payload.TotalBytes / 1048576).ToString()),
                ("FreeText", freeText));
        }

        void Browse()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = config.Text("Error.SelectFolder"),
                ShowNewFolderButton = true,
            })
            {
                try
                {
                    dialog.SelectedPath = Directory.Exists(dirBox.Text)
                        ? dirBox.Text
                        : Path.GetDirectoryName(dirBox.Text);
                }
                catch
                {
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    string chosen = dialog.SelectedPath;
                    try
                    {
                        bool hasEntries = Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any();
                        if (hasEntries && !PathSafety.LooksLikeOurs(chosen, config))
                            chosen = Path.Combine(chosen, config.Install.BrowseSubfolder);
                    }
                    catch
                    {
                    }
                    dirBox.Text = chosen;
                }
                dirBox.Focus();
            }
        }

        void StartInstall()
        {
            try
            {
                job = new InstallJob(config, payload, dirBox.Text.Trim(), startMenuBox.Checked, desktopBox.Checked);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, config.Text("Error.InstallFailed", ("Message", e.Message)), Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            installing = true;
            Go(3);
            int lastAnnounced = -1;
            var thread = new Thread(() =>
            {
                try
                {
                    job.Run((pct, text) => BeginInvoke((Action)(() =>
                    {
                        progress.Value = pct;
                        // 状态文字每 10% 更新一次，避免读屏连续不停地播报。
                        if (pct / 10 != lastAnnounced || pct >= 90)
                        {
                            lastAnnounced = pct / 10;
                            status.Text = text;
                            status.AccessibleName = text;
                        }
                    })));
                    BeginInvoke((Action)(() =>
                    {
                        descriptions[4].Text = config.Text("Page.Finished",
                            ("FinishShortcutSentence",
                                config.FinishShortcutSentence(job.StartMenu, job.Desktop)));
                        installing = false;
                        finished = true;
                        Go(4);
                    }));
                }
                catch (Exception e)
                {
                    BeginInvoke((Action)(() =>
                    {
                        installing = false;
                        MessageBox.Show(this, config.Text("Error.InstallFailed", ("Message", e.Message)), Text,
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        Go(1);
                    }));
                }
            }) { IsBackground = true };
            thread.Start();
        }

        /// <summary>启动程序并观察几秒；这么快就退出，说明没能启动，给出明确提示和诊断入口。</summary>
        bool LaunchAndWatch()
        {
            next.Enabled = false;
            status.Text = config.Text("Status.Launching");
            status.AccessibleName = status.Text;
            Process process;
            try
            {
                process = Process.Start(new ProcessStartInfo(job.AppExe, config.Expand(config.Install.Launch.Arguments))
                {
                    WorkingDirectory = Path.GetDirectoryName(job.AppExe),
                    UseShellExecute = false,
                });
            }
            catch (Exception e)
            {
                MessageBox.Show(this, config.Text("Error.LaunchFailed", ("Message", e.Message)), Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                next.Enabled = true;
                return true;
            }

            if (process == null)
            {
                next.Enabled = true;
                return true;
            }

            using (process)
            {
                if (config.Install.Launch.WaitSeconds <= 0) return true;
                Cursor = Cursors.WaitCursor;
                bool exited = process.WaitForExit(config.Install.Launch.WaitSeconds * 1000);
                Cursor = Cursors.Default;
                if (exited)
                {
                    int code = process.ExitCode;
                    MessageBox.Show(this, config.Text("Error.LaunchExited",
                            ("Code", code.ToString()),
                            ("CodeHex", code.ToString("X8"))),
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    OpenDiagnostics();
                }
            }
            return true;
        }

        void OpenDiagnostics()
        {
            try
            {
                string path = config.DiagnosticsCommandPath;
                if (path != null && File.Exists(path))
                    Process.Start(new ProcessStartInfo(path)
                    {
                        WorkingDirectory = Path.GetDirectoryName(path),
                        UseShellExecute = true,
                    });
            }
            catch
            {
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // 说明框里按回车也算“下一步”（只读多行文本框默认会吞掉回车）。
            if (keyData == Keys.Enter && ActiveControl is TextBox box && box.ReadOnly && next.Enabled)
            {
                Next();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
