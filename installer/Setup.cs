using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CatInWindows;

[assembly: AssemblyTitle("小猫桌宠安装程序")]
[assembly: AssemblyProduct("小猫桌宠")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace CatDeskPackaging
{
    internal static class Entry
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
#if MAINTENANCE
                if (args.Length == 3 && args[0] == "--remove-after")
                {
                    int id;
                    if (!Int32.TryParse(args[1], out id)) return 2;
                    try { using (var parent = Process.GetProcessById(id)) if (!parent.WaitForExit(10000)) return 2; }
                    catch (ArgumentException) { }
                    using (var form = new SetupForm(true, new Location(null), args[2])) Application.Run(form);
                    return 0;
                }
                string temp = Path.Combine(Path.GetTempPath(), "CatDesk-Maintenance");
                Directory.CreateDirectory(temp);
                // Each worker runs outside the installation so Windows can release all installed files.
                foreach (string file in Directory.GetFiles(temp, "remove-*.exe"))
                {
                    try
                    {
                        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1))
                            File.Delete(file);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                string worker = Path.Combine(temp, "remove-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(Application.ExecutablePath, worker);
                File.SetLastWriteTimeUtc(worker, DateTime.UtcNow);
                string origin = Path.GetDirectoryName(Path.GetDirectoryName(Application.ExecutablePath));
                Process.Start(worker, "--remove-after " + Process.GetCurrentProcess().Id + " \"" + origin + "\"");
#else
                using (var form = new SetupForm(false, new Location(null), null)) Application.Run(form);
#endif
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Location.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly bool removing;
        private readonly Location locations;
        private readonly string removalRoot;
        private readonly TextBox destination = new TextBox();
        private readonly Button browse = new Button();
        private readonly CheckBox desktop = new CheckBox();
        private readonly CheckBox autoStart = new CheckBox();
        private readonly CheckBox launch = new CheckBox();
        private readonly Button action = new Button();
        private readonly Label detail = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private bool working;
        private bool? startupChoice;
        internal SetupForm(bool uninstall, Location locations, string removalRoot)
        {
            removing = uninstall;
            this.locations = locations;
            this.removalRoot = removalRoot;
            Text = (removing ? "卸载" : "安装") + CatDeskPackaging.Location.Product;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(248, 248, 245);
            ClientSize = new Size(520, removing ? 222 : 357);
            var picture = new PictureBox { Bounds = new Rectangle(24, 23, 64, 66), SizeMode = PictureBoxSizeMode.Zoom };
            if (Icon != null) picture.Image = Icon.ToBitmap();
            var title = new Label { Text = Text, Font = new Font(Font.FontFamily, 18F, FontStyle.Bold), ForeColor = Color.FromArgb(37,59,54), Bounds = new Rectangle(103, 19, 388, 42) };
            detail.Bounds = new Rectangle(105, 65, 390, 50);
            detail.Text = removing ? "将移除桌宠程序和它的快捷方式，保留个人设置。" :
                (File.Exists(Path.Combine(locations.Root, "active.txt")) ? "已安装小猫桌宠。可以在原位置更新，或选择新位置迁移。" : "为当前 Windows 用户安装小猫桌宠和互动动画。");
            var pathLabel = new Label { Text = "安装位置", Bounds = new Rectangle(26, 122, 220, 23), Visible = !removing };
            destination.SetBounds(26, 148, 372, 27);
            destination.Text = locations.Root;
            destination.AccessibleName = "安装位置";
            destination.Visible = !removing;
            browse.SetBounds(408, 145, 86, 30);
            browse.Text = "浏览…";
            browse.Visible = !removing;
            browse.Click += delegate { Browse(); };
            desktop.SetBounds(26, 187, 340, 27);
            desktop.Text = "创建桌面快捷方式";
            desktop.Checked = locations.DesktopShortcut;
            desktop.Visible = !removing;
            desktop.Enabled = locations.DesktopLink != null;
            autoStart.SetBounds(26, 218, 405, 27);
            autoStart.Visible = !removing;
            RefreshStartupOption();
            Activated += delegate { if (!working) RefreshStartupOption(); };
            launch.SetBounds(26, 249, 340, 27);
            launch.Text = "安装完成后启动小猫";
            launch.Checked = true;
            launch.Visible = !removing;
            action.Text = removing ? "卸载" : "安装";
            action.SetBounds(385, ClientSize.Height - 55, 109, 36);
            action.BackColor = Color.FromArgb(41, 95, 79);
            action.ForeColor = Color.White;
            action.FlatStyle = FlatStyle.Flat;
            action.FlatAppearance.BorderSize = 0;
            action.Click += delegate { StartWork(); };
            progress.SetBounds(26, ClientSize.Height - 41, 320, 9);
            progress.Style = ProgressBarStyle.Marquee;
            progress.Visible = false;
            Controls.AddRange(new Control[] { picture, title, detail, pathLabel, destination, browse, desktop, autoStart, launch, action, progress });
            destination.TabIndex = 0; browse.TabIndex = 1; desktop.TabIndex = 2; autoStart.TabIndex = 3; launch.TabIndex = 4; action.TabIndex = 5;
            ActiveControl = action;
            AcceptButton = action;
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (working) e.Cancel = true; };
        }

        private void RefreshStartupOption()
        {
            if (removing) return;
            string target;
            bool available = locations.Startup.TryRead(out target);
            autoStart.Enabled = available;
            autoStart.Text = available ? "开机自启（登录 Windows 后启动小猫）" : "开机自启（启动项不可用）";
            autoStart.AccessibleDescription = available ? "仅对当前 Windows 用户生效" : StartupShortcut.UnavailableMessage;
            if (!available) startupChoice = null;
            autoStart.CheckedChanged -= StartupChoiceChanged;
            autoStart.Checked = startupChoice ?? (target != null);
            autoStart.CheckedChanged += StartupChoiceChanged;
        }

        private void StartupChoiceChanged(object sender, EventArgs e) { startupChoice = autoStart.Checked; }

        private void Browse()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择存放小猫桌宠的位置。程序将使用其中的 CatDesk 文件夹。";
                string current = destination.Text.Trim();
                if (Directory.Exists(current)) dialog.SelectedPath = current;
                else if (Directory.Exists(locations.Root)) dialog.SelectedPath = locations.Root;
                else if (Directory.Exists(Path.GetDirectoryName(locations.Root))) dialog.SelectedPath = Path.GetDirectoryName(locations.Root);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string folder = dialog.SelectedPath;
                destination.Text = CatDeskPackaging.Location.Same(folder, locations.Root) || CatDeskPackaging.Location.Same(Path.GetFileName(folder), "CatDesk")
                    ? folder : Path.Combine(folder, "CatDesk");
                destination.SelectionStart = destination.Text.Length;
                destination.ScrollToCaret();
            }
        }

        private void StartWork()
        {
            if (working) return;
            bool run = launch.Checked && !removing;
            bool makeDesktop = desktop.Checked;
            bool? startOnLogin = startupChoice;
            string folder = destination.Text;
            working = true;
            action.Enabled = false;
            launch.Enabled = autoStart.Enabled = desktop.Enabled = browse.Enabled = destination.Enabled = false;
            progress.Visible = true;
            detail.Text = removing ? "正在卸载小猫桌宠…" : "正在准备小猫的形象和程序…";
            var thread = new Thread(delegate()
            {
                Exception failure = null;
                try
                {
                    bool fresh;
                    using (var gate = new Mutex(true, StartupShortcut.InstallationMutex, out fresh))
                    {
                        if (!fresh) throw new IOException("另一个安装或卸载窗口正在运行。");
                        try
                        {
                            var package = new Package(locations);
                            if (removing) package.Uninstall(removalRoot ?? locations.Root);
                            else
                            {
                                using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                                {
                                    if (input == null) throw new InvalidDataException("缺少内置安装资源。");
                                    string exe = package.Install(input, folder, makeDesktop, startOnLogin);
                                    if (run) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
                                }
                            }
                        }
                        finally { gate.ReleaseMutex(); }
                    }
                }
                catch (PathTooLongException ex) { failure = new IOException("所选路径过长，请选择更短的安装路径。", ex); }
                catch (UnauthorizedAccessException ex)
                {
                    failure = new IOException(removing ? "当前账户无法删除安装文件，请检查安装文件夹的权限。" :
                        "当前账户没有所需的写入权限。请检查安装位置和快捷方式所在文件夹，或选择其他安装位置。", ex);
                }
                catch (Exception ex) { failure = ex; }
                BeginInvoke(new Action(delegate
                {
                    working = false;
                    progress.Visible = false;
                    if (failure == null)
                    {
                        if (!run) MessageBox.Show(this, removing ? "小猫桌宠已卸载。" : "安装完成。可从开始菜单打开小猫桌宠。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Close();
                    }
                    else
                    {
                        detail.Text = "操作未完成。可以关闭此窗口，或重试。";
                        action.Enabled = true;
                        launch.Enabled = browse.Enabled = destination.Enabled = true;
                        desktop.Enabled = locations.DesktopLink != null;
                        RefreshStartupOption();
                        MessageBox.Show(this, failure.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }));
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
