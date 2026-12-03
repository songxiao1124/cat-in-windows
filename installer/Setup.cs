using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("小猫桌宠安装程序")]
[assembly: AssemblyProduct("小猫桌宠")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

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
                if (args.Length == 2 && args[0] == "--remove-after")
                {
                    int id;
                    if (!Int32.TryParse(args[1], out id)) return 2;
                    try { using (var parent = Process.GetProcessById(id)) if (!parent.WaitForExit(10000)) return 2; }
                    catch (ArgumentException) { }
                    using (var form = new SetupForm(true)) Application.Run(form);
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
                Process.Start(worker, "--remove-after " + Process.GetCurrentProcess().Id);
#else
                using (var form = new SetupForm(false)) Application.Run(form);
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
        private readonly CheckBox launch = new CheckBox();
        private readonly Button action = new Button();
        private readonly Label detail = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private bool working;
        internal SetupForm(bool uninstall)
        {
            removing = uninstall;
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
            ClientSize = new Size(469, 246);
            var picture = new PictureBox { Bounds = new Rectangle(22, 22, 66, 78), SizeMode = PictureBoxSizeMode.Zoom };
            if (Icon != null) picture.Image = Icon.ToBitmap();
            var title = new Label { Text = Text, Font = new Font(Font.FontFamily, 18F, FontStyle.Bold), ForeColor = Color.FromArgb(37,59,54), Bounds = new Rectangle(100, 26, 351, 45) };
            detail.Bounds = new Rectangle(101, 79, 346, 66);
            detail.Text = removing ? "将移除桌宠程序和开始菜单快捷方式，保留个人设置。" : "为当前用户安装小猫桌宠和 16 个动画。已有版本会自动升级，安装后可从开始菜单打开。";
            launch.SetBounds(103, 145, 330, 29);
            launch.Text = "安装完成后启动小猫";
            launch.Checked = true;
            launch.Visible = !removing;
            action.Text = removing ? "卸载" : "安装";
            action.SetBounds(337, 188, 109, 37);
            action.BackColor = Color.FromArgb(41, 95, 79);
            action.ForeColor = Color.White;
            action.FlatStyle = FlatStyle.Flat;
            action.FlatAppearance.BorderSize = 0;
            action.Click += delegate { StartWork(); };
            progress.SetBounds(104, 150, 330, 10);
            progress.Style = ProgressBarStyle.Marquee;
            progress.Visible = false;
            Controls.AddRange(new Control[] { picture, title, detail, launch, action, progress });
            AcceptButton = action;
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (working) e.Cancel = true; };
        }

        private void StartWork()
        {
            if (working) return;
            bool run = launch.Checked && !removing;
            working = true;
            action.Enabled = false;
            launch.Visible = false;
            progress.Visible = true;
            detail.Text = removing ? "正在卸载小猫桌宠…" : "正在准备小猫的形象和程序…";
            var thread = new Thread(delegate()
            {
                Exception failure = null;
                try
                {
                    bool fresh;
                    using (var gate = new Mutex(true, @"Local\CatDesk.Installation", out fresh))
                    {
                        if (!fresh) throw new IOException("另一个安装或卸载窗口正在运行。");
                        try
                        {
                            var package = new Package(new Location(null));
                            if (removing) package.Uninstall();
                            else
                            {
                                using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                                {
                                    if (input == null) throw new InvalidDataException("缺少内置安装资源。");
                                    string exe = package.Install(input);
                                    if (run) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
                                }
                            }
                        }
                        finally { gate.ReleaseMutex(); }
                    }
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
                        launch.Visible = !removing;
                        MessageBox.Show(this, failure.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }));
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
