using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace CatInWindows
{
    internal static class Program
    {
#if CATDESK_PREVIEW
        internal const string Title = "小猫桌宠 · 预览版";
        internal const string PreferenceFolder = "CatInWindows.Preview";
        private const string SingletonName = @"Local\CatInWindows.Pet.Preview.Singleton.1";
        private const string SummonName = @"Local\CatInWindows.Pet.Preview.Summon.1";
        private const string ExitName = @"Local\CatDesk.Preview.Exit";
#else
        internal const string Title = "小猫桌宠";
        internal const string PreferenceFolder = "CatInWindows";
        private const string SingletonName = @"Local\CatInWindows.Pet.Singleton.1";
        private const string SummonName = @"Local\CatInWindows.Pet.Summon.1";
        private const string ExitName = @"Local\CatDesk.Exit";
#endif
        [STAThread]
        public static void Main(string[] args)
        {
            bool demo = Array.IndexOf(args, "--demo") >= 0;
            bool first;
            using (var single = new Mutex(true, SingletonName, out first))
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SummonName))
            {
                if (!first)
                {
                    if (Array.IndexOf(args, StartupShortcut.Argument) < 0) signal.Set();
                    return;
                }

                try
                {
                    try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
                    catch (EntryPointNotFoundException) { }
                    Forms.Application.EnableVisualStyles();
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var cat = new PetWindow(demo);
                    using (var exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitName))
                    {
                        var wait = ThreadPool.RegisterWaitForSingleObject(signal, delegate
                        {
                            if (!cat.Dispatcher.HasShutdownStarted)
                                cat.Dispatcher.BeginInvoke(new Action(cat.Summon));
                        }, null, Timeout.Infinite, false);
                        var stop = ThreadPool.RegisterWaitForSingleObject(exit, delegate
                        {
                            if (!cat.Dispatcher.HasShutdownStarted)
                                cat.Dispatcher.BeginInvoke(new Action(cat.Close));
                        }, null, Timeout.Infinite, true);
                        try { app.Run(cat); }
                        finally { wait.Unregister(null); stop.Unregister(null); }
                    }
                }
                catch (Exception error)
                {
                    Environment.ExitCode = 1;
                    MessageBox.Show("小猫暂时未能启动。\n" + error.GetBaseException().Message,
                        "小猫桌宠", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { single.ReleaseMutex(); }
            }
        }
    }

    internal sealed class Preferences
    {
        internal const int MinimumScale = 50, StandardScale = 100, MaximumScale = 200;
        // The three earlier presets used window heights of 160, 214 and 276 DIPs.
        private static readonly int[] LegacyScales = { 75, StandardScale, 129 };
        private readonly string path;
        internal int ScalePercent = StandardScale;
        internal int X, Y;
        internal bool Placed;

        internal Preferences(string file = null)
        {
            path = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Program.PreferenceFolder, "pet-window.ini");
            try
            {
                string[] lines = File.ReadAllLines(path);
                int scale, x, y;
                if (lines.Length != 3 || !int.TryParse(lines[0], out scale) ||
                    !int.TryParse(lines[1], out x) || !int.TryParse(lines[2], out y)) return;
                if (scale >= 0 && scale < LegacyScales.Length) scale = LegacyScales[scale];
                if (scale >= MinimumScale && scale <= MaximumScale) ScalePercent = scale;
                X = x; Y = y; Placed = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal void Save(int x, int y)
        {
            X = x; Y = y; Placed = true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllLines(tmp, new[] { ScalePercent.ToString(CultureInfo.InvariantCulture), x.ToString(CultureInfo.InvariantCulture), y.ToString(CultureInfo.InvariantCulture) });
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class PetWindow : Window
    {
        private readonly CatView view = new CatView();
        private readonly InputFeedback feedback = new InputFeedback();
        private readonly InputOverlay overlay;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly PetMotion motion = new PetMotion(Environment.TickCount);
        private readonly Func<int, double> duration;
        private readonly Preferences settings = new Preferences();
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly DispatcherTimer topmostTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly DispatcherTimer dragTimer = new DispatcherTimer(DispatcherPriority.Input);
        private readonly DispatcherTimer sizeSaveTimer = new DispatcherTimer(DispatcherPriority.Background);
        private Native.Rect? sizeAnchor;
        private readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        private readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        private readonly Forms.ToolStripMenuItem pauseItem = new Forms.ToolStripMenuItem();
        private readonly Forms.ToolStripMenuItem feedbackItem = new Forms.ToolStripMenuItem();
        private readonly Forms.ToolStripMenuItem moveItem = new Forms.ToolStripMenuItem();
        private readonly Forms.ToolStripMenuItem demoItem = new Forms.ToolStripMenuItem();
        private readonly Forms.ToolStripMenuItem startupItem = new Forms.ToolStripMenuItem();
        private readonly StartupShortcut startup;
        private Drawing.Icon icon;
        private IntPtr handle;
        private HwndSource source;
        private bool paused, sessionLocked, suspended, clickThrough, dragging, dragMoved, inputRegistered, closed;
        private bool initialDemo;
        private int drawnClip, walkTravel;
        private double drawnAge;
        private bool gazeRenderSubscribed;
        private double lastGazeRender;
        private bool preferRight = true, fallbackReady;
        private Native.Rect walkOrigin;
        private Native.Point fallbackCursor;
        private uint fallbackStamp;
        private int fallbackButtons;
        private double nextHeldCheck;
        private bool absolutePointerKnown;
        private IntPtr absolutePointerDevice;
        private int absolutePointerX, absolutePointerY;
        private Native.Point lastPointer;
        private bool pointerKnown;
        private int gazeDirection;
        private readonly DragShake dragShake = new DragShake();
        private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(16);
        private static readonly ScaleTransform Mirror = MakeMirror();

        private static ScaleTransform MakeMirror()
        {
            var transform = new ScaleTransform(-1, 1);
            transform.Freeze();
            return transform;
        }
        private Native.Point dragPointer, lastDragPointer;
        private Native.Rect dragWindow;
        private int dragThresholdX, dragThresholdY;
        private IntPtr rawBuffer;
        private readonly uint headerSize = (uint)Marshal.SizeOf(typeof(Native.RawHeader));
        private double Now { get { return clock.Elapsed.TotalSeconds; } }

        internal PetWindow(bool demo) : this(demo, StartupShortcut.ForCurrentUser(Program.Title)) { }

        internal PetWindow(bool demo, StartupShortcut startup)
        {
            this.startup = startup;
            initialDemo = demo;
            duration = view.DurationSeconds;
            view.RenderTransformOrigin = new Point(.5, .5);
            Title = Program.Title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = 0;
            Top = 0;
            overlay = new InputOverlay(feedback) { IsHitTestVisible = false, Focusable = false };
            var layers = new System.Windows.Controls.Grid();
            layers.Children.Add(overlay.Props);
            layers.Children.Add(view);
            layers.Children.Add(overlay);
            Content = layers;
            SetDimensions();
            ConfigureTray();
            SourceInitialized += OnSource;
            ContentRendered += OnReady;
            MouseLeftButtonDown += BeginDrag;
            MouseMove += MoveDrag;
            MouseLeftButtonUp += EndDrag;
            LostMouseCapture += delegate { FinishDrag(false); };
            dragTimer.Interval = FrameInterval;
            dragTimer.Tick += delegate { PollDrag(); };
            timer.Interval = FrameInterval;
            timer.Tick += Tick;
            topmostTimer.Interval = TimeSpan.FromMilliseconds(650);
            topmostTimer.Tick += delegate { RefreshTopmost(); };
            Closed += OnClosed;
        }

        private void ConfigureTray()
        {
            try { icon = Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName); }
            catch (Exception) { icon = null; }
            tray.Icon = icon ?? Drawing.SystemIcons.Application;
            tray.Text = Program.Title + " · 右键打开菜单";
            var actionMenu = new Forms.ToolStripMenuItem("播放指定动作") { Name = "actions" };
            var gazeMenu = new Forms.ToolStripMenuItem("八方向目光");
            var turnMenu = new Forms.ToolStripMenuItem("目光转场");
            for (int id = 1; id < PetMotion.Names.Length; id++)
            {
                int selected = id;
                var group = id < InteractionClips.FirstGaze ? actionMenu :
                    (id < InteractionClips.FirstTurn ? gazeMenu : turnMenu);
                group.DropDownItems.Add(PetMotion.Names[id], null, delegate { PlayAction(selected); });
            }
            actionMenu.DropDownItems.Add(gazeMenu);
            actionMenu.DropDownItems.Add(turnMenu);
            menu.Items.Add(actionMenu);
            demoItem.Name = "demo";
            demoItem.Text = "体验全部动作";
            demoItem.Click += delegate { if (motion.Demo) StopDemo(); else StartDemo(); };
            menu.Items.Add(demoItem);
            pauseItem.Name = "pause";
            pauseItem.Text = "暂停互动";
            pauseItem.Click += delegate { SetPaused(!paused); };
            menu.Items.Add(pauseItem);
            menu.Items.Add(new Forms.ToolStripSeparator());

            var sizeMenu = new Forms.ToolStripMenuItem("显示大小") { Name = "size" };
            var picker = new PetSizeSlider(settings.ScalePercent);
            sizeMenu.DropDownItems.Add(picker);
            sizeMenu.DropDownOpened += delegate
            {
                CaptureSizeAnchor();
                picker.Slider.Focus();
            };
            picker.Slider.ValueChanged += delegate { ChangeSize(picker.Slider.Value); };
            picker.Slider.MouseUp += delegate { SaveSize(); };
            sizeSaveTimer.Interval = TimeSpan.FromMilliseconds(300);
            sizeSaveTimer.Tick += delegate { if (!picker.Slider.Capture) SaveSize(); };
            sizeMenu.DropDownClosed += delegate { SaveSize(); sizeAnchor = null; };
            menu.Items.Add(sizeMenu);
            menu.Items.Add("回到屏幕右下角", null, delegate { PlaceDefault(); Remember(); }).Name = "position";
            feedbackItem.Name = "feedback";
            feedbackItem.Text = "显示键鼠提示";
            feedbackItem.CheckOnClick = true;
            feedbackItem.Checked = true;
            feedbackItem.CheckedChanged += delegate { ClearFeedback(); };
            menu.Items.Add(feedbackItem);
            moveItem.Name = "clickThrough";
            moveItem.Text = "完全点击穿透";
            moveItem.Click += delegate { SetClickThrough(!clickThrough); };
            menu.Items.Add(moveItem);
            startupItem.Name = "startup";
            startupItem.Text = "开机自启";
            startupItem.Click += delegate { ToggleStartup(); };
            menu.Items.Add(startupItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出小猫桌宠", null, delegate { Close(); }).Name = "exit";

            PetMenuStyle.Apply(menu);
            menu.Opening += delegate { ClearFeedback(); RefreshStartupItem(); };
            menu.Closed += delegate { SyncPointer(); };
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { Summon(); };
        }

        private void RefreshStartupItem()
        {
            string target;
            startupItem.Enabled = startup.TryRead(out target);
            startupItem.Checked = target != null;
            startupItem.ToolTipText = startupItem.Enabled ? "登录当前 Windows 用户时自动启动小猫" : StartupShortcut.UnavailableMessage;
        }

        private void ToggleStartup()
        {
            try
            {
                bool fresh;
                using (var gate = new Mutex(true, StartupShortcut.InstallationMutex, out fresh))
                {
                    if (!fresh) throw new IOException("正在安装或卸载小猫桌宠，请稍后重试。");
                    try { startup.Set(!startupItem.Checked, typeof(Program).Assembly.Location); }
                    finally { gate.ReleaseMutex(); }
                }
            }
            catch (Exception ex)
            {
                Forms.MessageBox.Show("开机自启设置未能更改。\n" + ex.Message, Program.Title,
                    Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
            }
            finally { RefreshStartupItem(); }
        }

        private void SetDimensions()
        {
            double side = Math.Round(214.0 * settings.ScalePercent / Preferences.StandardScale);
            if (sizeAnchor.HasValue && source != null && !source.IsDisposed)
            {
                // Resize and reposition together, using the monitor where adjustment began.
                var anchor = sizeAnchor.Value;
                var area = Forms.Screen.FromRectangle(new Drawing.Rectangle(anchor.Left, anchor.Top, anchor.Width, anchor.Height)).WorkingArea;
                var device = source.CompositionTarget.TransformToDevice;
                int w = (int)Math.Round(side * device.M11), h = (int)Math.Round(side * device.M22);
                var position = BoundedPosition(anchor.Right - w, anchor.Bottom - h, w, h, area);
                Native.SetWindowPos(handle, IntPtr.Zero, position.X, position.Y, w, h, 0x14);
            }
            Width = Height = side;
        }

        private void OnSource(object sender, EventArgs args)
        {
            handle = new WindowInteropHelper(this).Handle;
            source = HwndSource.FromHwnd(handle);
            source.AddHook(WindowProc);
            rawBuffer = Marshal.AllocHGlobal(128);
            ApplyWindowMode();
            if (settings.Placed) PlaceBounded(settings.X, settings.Y);
            else PlaceDefault();
            RegisterInput(true);
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.DisplaySettingsChanged += OnDisplays;
        }

        private void OnReady(object sender, EventArgs args)
        {
            ContentRendered -= OnReady;
            if (settings.Placed) PlaceBounded(settings.X, settings.Y);
            else PlaceDefault();
            tray.Visible = true;
            if (!settings.Placed)
                tray.ShowBalloonTip(3500, "小猫已来到桌面", "点一下小猫陪它玩，按住猫身可以拖动。右键托盘图标可以调大小或体验动作。", Forms.ToolTipIcon.Info);
            topmostTimer.Start();
            view.PrepareGazeTimelines();
            SyncPointer();
            motion.Reset(Now);
            if (initialDemo) StartDemo();
            Tick(this, EventArgs.Empty);
            timer.Start();
        }

        private void ApplyWindowMode()
        {
            if (handle == IntPtr.Zero) return;
            int style = Native.GetWindowLong(handle, -20) | 0x08000000 | 0x00000080;
            if (clickThrough) style |= 0x20;
            else style &= ~0x20;
            Native.SetWindowLong(handle, -20, style);
            Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x33);
        }

        private void SetClickThrough(bool enabled)
        {
            FinishDrag(false);
            clickThrough = enabled;
            view.IsHitTestVisible = !enabled;
            moveItem.Checked = enabled;
            ApplyWindowMode();
        }

        private void RefreshTopmost()
        {
            if (closed || sessionLocked || suspended || handle == IntPtr.Zero || menu.Visible || !IsVisible) return;
            PetStack.EnsureTopmost(handle);
        }

        private bool IsPointerOnCat()
        {
            Native.Point p;
            return !clickThrough && Native.GetCursorPos(out p) && HitCat(p.X, p.Y);
        }

        private bool HitCat(int screenX, int screenY)
        {
            return source != null && !source.IsDisposed && view.ActualWidth > 0 &&
                PresentationSource.FromVisual(view) == source &&
                view.ContainsOpaquePoint(view.PointFromScreen(new Point(screenX, screenY)));
        }

        private void SyncPointer()
        {
            pointerKnown = Native.GetCursorPos(out lastPointer);
        }

        // Clip a screen-space pointer segment to the square window before testing
        // the current GIF's alpha. This catches fast passes with both ends outside.
        private static bool ClipAxis(double start, double delta, double low, double high, ref double enter, ref double leave)
        {
            if (delta == 0) return start >= low && start <= high;
            double a = (low - start) / delta, b = (high - start) / delta;
            enter = Math.Max(enter, Math.Min(a, b));
            leave = Math.Min(leave, Math.Max(a, b));
            return enter <= leave;
        }

        private void TrackPointer(int screenX, int screenY, double now)
        {
            Native.Point previous = lastPointer;
            lastPointer.X = screenX;
            lastPointer.Y = screenY;
            if (!pointerKnown) { pointerKnown = true; return; }
            double dx = (double)screenX - previous.X, dy = (double)screenY - previous.Y;
            if ((dx == 0 && dy == 0) || dragging || menu.Visible || motion.GazeLeaving ||
                (!motion.Idle && !motion.Tracking)) return;

            Native.Rect bounds;
            if (handle == IntPtr.Zero || !Native.GetWindowRect(handle, out bounds)) return;
            double side = Math.Min(bounds.Width, bounds.Height);
            if (side <= 0) return;
            // The seated gaze clips share an eye line above the centre of their square canvas.
            double vx = screenX - (bounds.Left + bounds.Width * .56);
            double vy = screenY - (bounds.Top + bounds.Height * .24);
            double distance = Math.Sqrt(vx * vx + vy * vy);
            bool inEyeArea = distance <= side * .055;
            bool outOfReach = distance > side * 1.85;
            if (motion.Tracking)
            {
                if (!inEyeArea) gazeDirection = InteractionClips.Direction(vx, vy, gazeDirection);
                motion.TrackPointer(outOfReach ? -1 : gazeDirection, now);
                return;
            }
            double enter = 0, leave = 1;
            if (!ClipAxis(previous.X, dx, bounds.Left, bounds.Right, ref enter, ref leave) ||
                !ClipAxis(previous.Y, dy, bounds.Top, bounds.Bottom, ref enter, ref leave) ||
                source == null || source.IsDisposed || PresentationSource.FromVisual(view) != source) return;

            Point start = view.PointFromScreen(new Point(previous.X + enter * dx, previous.Y + enter * dy));
            Point end = view.PointFromScreen(new Point(previous.X + leave * dx, previous.Y + leave * dy));
            // Evaluate both positions on the same frame: the cat animating or
            // walking underneath a stationary pointer cannot create a new entry.
            if (enter == 0 && view.ContainsOpaquePoint(start)) return;
            Vector span = end - start;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(span.X), Math.Abs(span.Y))));
            for (int step = 0; step <= steps; step++)
            {
                if (!view.ContainsOpaquePoint(start + span * ((double)step / steps))) continue;
                gazeDirection = inEyeArea ? InteractionClips.Direction(dx, dy, -1) :
                    InteractionClips.Direction(vx, vy, -1);
                motion.PointerEntered(now, gazeDirection);
                if (outOfReach) motion.TrackPointer(-1, now);
                if (feedbackItem.Checked) feedback.MouseActivity(now, false);
                return;
            }
        }

        private void BeginDrag(object sender, MouseButtonEventArgs e)
        {
            if (clickThrough || !view.ContainsOpaquePoint(e.GetPosition(view)) ||
                !Native.GetCursorPos(out dragPointer) || !Native.GetWindowRect(handle, out dragWindow)) return;
            walkTravel = 0;
            var device = source.CompositionTarget.TransformToDevice;
            dragThresholdX = Math.Max(1, (int)Math.Ceiling(SystemParameters.MinimumHorizontalDragDistance * device.M11));
            dragThresholdY = Math.Max(1, (int)Math.Ceiling(SystemParameters.MinimumVerticalDragDistance * device.M22));
            dragShake.Reset(dragPointer.X, dragPointer.Y, Math.Max(1, (int)Math.Ceiling(18 * device.M11)),
                Math.Max(1, (int)Math.Ceiling(18 * device.M22)), Now);
            lastDragPointer = dragPointer;
            dragMoved = false;
            CaptureMouse();
            dragging = true;
            ClearFeedback();
            dragTimer.Start();
            e.Handled = true;
        }

        private void MoveDrag(object sender, MouseEventArgs e)
        {
            UpdateDragPosition();
        }

        // A no-activate window may stop receiving captured mouse messages when
        // the pointer outruns its visible region. Poll only during that gesture.
        private void PollDrag()
        {
            UpdateDragPosition();
            int button = Forms.SystemInformation.MouseButtonsSwapped ? 2 : 1;
            if (Native.GetAsyncKeyState(button) >= 0) FinishDrag(true);
        }

        private void UpdateDragPosition()
        {
            Native.Point pointer;
            if (!dragging || !Native.GetCursorPos(out pointer)) return;
            if (pointer.X == lastDragPointer.X && pointer.Y == lastDragPointer.Y) return;
            lastDragPointer = pointer;
            int dx = pointer.X - dragPointer.X, dy = pointer.Y - dragPointer.Y;
            if (!dragMoved && Math.Abs(dx) < dragThresholdX && Math.Abs(dy) < dragThresholdY) return;
            double now = Now;
            bool active = !paused && !sessionLocked && !suspended;
            if (!dragMoved)
            {
                dragMoved = true;
                if (active) motion.BeginDrag(now);
            }
            if (active && dragShake.Sample(pointer.X, pointer.Y, now)) motion.Shake(now);
            PlaceBounded(dragWindow.Left + dx, dragWindow.Top + dy);
        }

        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            UpdateDragPosition();
            FinishDrag(true);
            e.Handled = true;
        }

        private void FinishDrag(bool released)
        {
            if (!dragging) return;
            dragging = false;
            motion.EndDrag();
            dragTimer.Stop();
            if (IsMouseCaptured) ReleaseMouseCapture();
            SyncPointer();
            if (dragMoved) Remember();
            else if (released && !paused && !sessionLocked && !suspended && IsPointerOnCat()) PetBodyClick();
        }

        private void CaptureSizeAnchor()
        {
            Native.Rect bounds;
            if (Native.GetWindowRect(handle, out bounds)) sizeAnchor = bounds;
            walkTravel = 0;
        }

        private void ChangeSize(int percent)
        {
            if (settings.ScalePercent == percent) return;
            if (!sizeAnchor.HasValue) CaptureSizeAnchor();
            settings.ScalePercent = percent;
            SetDimensions();
            sizeSaveTimer.Stop();
            sizeSaveTimer.Start();
        }

        private void SaveSize()
        {
            if (!sizeSaveTimer.IsEnabled) return;
            sizeSaveTimer.Stop();
            Remember();
        }

        private void PlaceDefault()
        {
            walkTravel = 0;
            Native.Rect r;
            if (!Native.GetWindowRect(handle, out r)) return;
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            PlaceBounded(area.Right - Math.Max(1, r.Width) - 16, area.Bottom - Math.Max(1, r.Height) - 6);
        }

        private void PlaceBounded(int x, int y)
        {
            Native.Rect r;
            if (!Native.GetWindowRect(handle, out r)) return;
            int w = Math.Max(1, r.Width), h = Math.Max(1, r.Height);
            var area = Forms.Screen.FromRectangle(new Drawing.Rectangle(x, y, w, h)).WorkingArea;
            var position = BoundedPosition(x, y, w, h, area);
            Native.SetWindowPos(handle, IntPtr.Zero, position.X, position.Y, 0, 0, 0x15);
        }

        private static Drawing.Point BoundedPosition(int x, int y, int width, int height, Drawing.Rectangle area)
        {
            return new Drawing.Point(Math.Max(area.Left, Math.Min(x, area.Right - width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - height)));
        }

        private void Rebound()
        {
            walkTravel = 0;
            Native.Rect r;
            if (Native.GetWindowRect(handle, out r)) PlaceBounded(r.Left, r.Top);
        }

        private void Remember()
        {
            Native.Rect r;
            if (Native.GetWindowRect(handle, out r)) settings.Save(r.Left, r.Top);
        }

        internal void Summon()
        {
            if (closed) return;
            PlaceDefault();
            SetClickThrough(false);
            Remember();
            if (paused) SetPaused(false);
            StartDemo();
        }

        private void StartDemo()
        {
            if (paused) SetPaused(false);
            motion.StartDemo(Now);
            UpdateDemoItem();
        }

        private void StopDemo()
        {
            motion.Reset(Now);
            UpdateDemoItem();
        }

        private void PlayAction(int id)
        {
            if (paused) SetPaused(false);
            motion.Play(id, Now);
            drawnClip = 0;
            UpdateDemoItem();
        }

        private void UpdateDemoItem()
        {
            demoItem.Checked = motion.Demo;
            demoItem.Text = motion.Demo ? "结束动作体验" : "体验全部动作";
        }

        private void SetPaused(bool state)
        {
            paused = state;
            pauseItem.Checked = state;
            pauseItem.Text = state ? "继续互动" : "暂停互动";
            UpdateActivity();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason != SessionSwitchReason.SessionLock && e.Reason != SessionSwitchReason.SessionUnlock) return;
            Post(delegate { sessionLocked = e.Reason == SessionSwitchReason.SessionLock; UpdateActivity(); });
        }

        private void OnPower(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Suspend && e.Mode != PowerModes.Resume) return;
            Post(delegate { suspended = e.Mode == PowerModes.Suspend; UpdateActivity(); });
        }

        private void OnDisplays(object sender, EventArgs e) { Post(Rebound); }

        private void Post(Action action)
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(delegate { if (!closed) action(); }));
        }

        private void UpdateActivity()
        {
            bool active = !paused && !sessionLocked && !suspended;
            if (sessionLocked || suspended) FinishDrag(false);
            ClearFeedback();
            RegisterInput(active);
            fallbackReady = false;
            SyncPointer();
            motion.Reset(Now);
            UpdateDemoItem();
            if (active)
            {
                drawnClip = 0;
                timer.Start();
            }
            else
            {
                SetGazeRenderClock(false);
                timer.Stop();
            }
        }

        private void RegisterInput(bool enabled)
        {
            if (handle == IntPtr.Zero || enabled == inputRegistered) return;
            uint flags = enabled ? 0x2100u : 0x1u; // INPUTSINK | DEVNOTIFY, or REMOVE
            IntPtr target = enabled ? handle : IntPtr.Zero;
            var devices = new[] { new Native.RawDevice(2, flags, target), new Native.RawDevice(6, flags, target) };
            if (Native.RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(Native.RawDevice))))
                inputRegistered = enabled;
            else if (enabled)
                tray.ShowBalloonTip(3000, "小猫桌宠", "已改用系统活动检测，仍可在托盘播放所有动作。", Forms.ToolTipIcon.Info);
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg == 0x84 && !dragging) // WM_NCHITTEST, screen coordinates in physical pixels
            {
                int xy = unchecked((int)lp.ToInt64());
                bool onCat = !clickThrough && HitCat((short)(xy & 0xffff), (short)(xy >> 16));
                handled = true;
                return new IntPtr(onCat ? 1 : -1); // HTCLIENT / HTTRANSPARENT
            }
            if (msg == 0x21) { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
            if (msg == 0x02E0) Post(Rebound); // let WPF first apply WM_DPICHANGED
            if (msg == 0x00FE && wp.ToInt64() == 2) ClearFeedback(); // GIDC_REMOVAL
            if (msg == 0x00FF && !paused && !sessionLocked && !suspended && !dragging && !menu.Visible && rawBuffer != IntPtr.Zero)
            {
                uint count = 128;
                uint got = Native.GetRawInputData(lp, 0x10000003, rawBuffer, ref count, headerSize);
                if (got != uint.MaxValue) ReadRawPacket(rawBuffer, got, Now);
            }
            return IntPtr.Zero;
        }

        internal void ReadRawPacket(IntPtr packet, uint length, double now)
        {
            if (packet == IntPtr.Zero || length < headerSize || paused || sessionLocked || suspended || dragging || menu.Visible) return;
            int type = Marshal.ReadInt32(packet);
            int offset = (int)headerSize;
            if (type == 1 && length >= headerSize + 16)
            {
                int flags = (ushort)Marshal.ReadInt16(packet, offset + 2);
                int scan = 0, key = 0;
                if (feedbackItem.Checked)
                {
                    scan = (ushort)Marshal.ReadInt16(packet, offset);
                    key = (ushort)Marshal.ReadInt16(packet, offset + 6);
                }
                ReadKeyboard(scan, flags, key, now);
            }
            if (type == 0 && length >= headerSize + 24)
            {
                int buttons = (ushort)Marshal.ReadInt16(packet, offset + 4);
                int delta = Marshal.ReadInt16(packet, offset + 6);
                int x = Marshal.ReadInt32(packet, offset + 12), y = Marshal.ReadInt32(packet, offset + 16);
                bool moved = x != 0 || y != 0;
                if ((Marshal.ReadInt16(packet, offset) & 1) != 0)
                {
                    // Absolute-position devices report their coordinates on button events too.
                    IntPtr device = Marshal.ReadIntPtr(packet, 8);
                    moved = absolutePointerKnown && device == absolutePointerDevice && (x != absolutePointerX || y != absolutePointerY);
                    absolutePointerKnown = true;
                    absolutePointerDevice = device;
                    absolutePointerX = x;
                    absolutePointerY = y;
                }
                ReadMouse(buttons, delta, moved, now);
            }
        }

        internal void ReadKeyboard(int scan, int flags, int vk, double now)
        {
            bool down = (flags & 1) == 0;
            if (feedbackItem.Checked)
            {
                int physical = InputFeedback.PhysicalKey(scan, flags, vk);
                if (physical == 0) return;
                feedback.Keyboard(physical, vk, down, now);
            }
            if (down) motion.Key(now);
        }

        internal void ReadMouse(int buttonFlags, int wheelDelta, bool moved, double now)
        {
            // The ordinary WPF release supplies the click only if the body was not dragged.
            int primaryDown = Forms.SystemInformation.MouseButtonsSwapped ? 4 : 1;
            if ((buttonFlags & primaryDown) != 0 && IsPointerOnCat())
            {
                buttonFlags &= ~primaryDown;
                moved = false;
            }
            bool scroll = (buttonFlags & 0xC00) != 0 && wheelDelta != 0;
            if (feedbackItem.Checked)
            {
                for (int i = 0; i < Native.MouseButtons.Length; i++)
                {
                    int down = 1 << (2 * i);
                    if ((buttonFlags & down) != 0) feedback.Button(Native.MouseButtons[i], true, now);
                    if ((buttonFlags & (down << 1)) != 0) feedback.Button(Native.MouseButtons[i], false, now);
                }
                if (scroll) feedback.Scroll(Math.Sign(wheelDelta) * (((buttonFlags & 0x800) != 0) ? 2 : 1), now);
            }
            Native.Point cursor;
            if (moved && Native.GetCursorPos(out cursor)) TrackPointer(cursor.X, cursor.Y, now);
        }

        private void ClearFeedback()
        {
            absolutePointerKnown = false;
            feedback.Clear();
            if (overlay != null) overlay.Refresh(Now, 0, false);
        }

        private void PetBodyClick()
        {
            double now = Now;
            if (feedbackItem.Checked)
            {
                int button = Forms.SystemInformation.MouseButtonsSwapped ? 2 : 1;
                feedback.Button(button, true, now);
                feedback.Button(button, false, now);
            }
            motion.PetClick(now);
        }

        // Raw input may be unavailable in a remote session. This fallback uses
        // only the system activity time, pointer position and physical mouse buttons.
        private void PollActivity(double now)
        {
            var input = new Native.LastInput { Size = 8 };
            Native.Point cursor;
            if (!Native.GetLastInputInfo(ref input) || !Native.GetCursorPos(out cursor)) return;
            int buttons = 0;
            foreach (int button in Native.MouseButtons)
                if (Native.GetAsyncKeyState(button) < 0) buttons |= 1 << button;
            if (fallbackReady && !dragging && !menu.Visible)
            {
                int flags = 0;
                for (int i = 0; i < Native.MouseButtons.Length; i++)
                {
                    int bit = 1 << Native.MouseButtons[i];
                    if (((buttons ^ fallbackButtons) & bit) != 0)
                        flags |= 1 << (2 * i + ((buttons & bit) != 0 ? 0 : 1));
                }
                bool moved = cursor.X != fallbackCursor.X || cursor.Y != fallbackCursor.Y;
                if (flags != 0 || moved) ReadMouse(flags, 0, moved, now);
                else if (input.Time != fallbackStamp && buttons == 0)
                {
                    // GetLastInputInfo does not identify the key. Show only the unlit prop.
                    if (feedbackItem.Checked) feedback.KeyboardActivity(now);
                    motion.Key(now);
                }
            }
            fallbackReady = true;
            fallbackStamp = input.Time;
            fallbackCursor = cursor;
            fallbackButtons = buttons;
        }

        private void BeginClip(int id)
        {
            bool mirror = false;
            walkTravel = 0;
            Native.Rect bounds;
            if (id == 14 && !dragging && !sizeAnchor.HasValue && Native.GetWindowRect(handle, out bounds))
            {
                walkOrigin = bounds;
                var area = Forms.Screen.FromHandle(handle).WorkingArea;
                int distance = Math.Max(1, (int)Math.Round(bounds.Width * .36));
                int right = Math.Max(0, area.Right - bounds.Right);
                int left = Math.Max(0, bounds.Left - area.Left);
                bool toRight = right >= distance && left >= distance ? preferRight : right >= left;
                mirror = !toRight;
                walkTravel = toRight ? Math.Min(right, distance) : -Math.Min(left, distance);
                preferRight = !toRight;
            }
            view.RenderTransform = mirror ? (Transform)Mirror : Transform.Identity;
        }

        private void SetGazeRenderClock(bool enable)
        {
            if (enable == gazeRenderSubscribed) return;
            gazeRenderSubscribed = enable;
            if (enable) CompositionTarget.Rendering += OnGazeRender;
            else CompositionTarget.Rendering -= OnGazeRender;
        }

        private void OnGazeRender(object sender, EventArgs e)
        {
            lastGazeRender = Now;
            Tick(this, e);
        }

        private void Tick(object sender, EventArgs e)
        {
            double now = Now;
            if (dragging && !motion.Dizzy)
            {
                SetGazeRenderClock(false);
                return;
            }
            // Prefer the compositor's refresh while following. The timer keeps
            // animation advancing if the compositor stops sending frames (e.g. RDP).
            if (sender == timer && gazeRenderSubscribed && now - lastGazeRender < .050) return;
            if (!inputRegistered && !dragging) PollActivity(now);
            if (inputRegistered && feedbackItem.Checked && now >= nextHeldCheck)
            {
                nextHeldCheck = now + 1.5;
                feedback.ReleaseMissing(IsPressed);
            }
            bool wasDemo = motion.Demo;
            double age = motion.Tick(now, duration);
            if (wasDemo != motion.Demo) UpdateDemoItem();
            if (drawnClip != motion.Clip || age < drawnAge)
                BeginClip(motion.Clip);
            drawnClip = motion.Clip;
            drawnAge = age;
            SetGazeRenderClock(motion.Tracking);
            if (motion.Tracking) view.ShowGazeFrame(drawnClip, age, now);
            else view.ShowFrame(drawnClip, age);
            overlay.Refresh(now, feedbackItem.Checked && !menu.Visible && !motion.Idle ? drawnClip : 0, view.RenderTransform == Mirror);
            if (drawnClip == 14 && walkTravel != 0)
            {
                int x = walkOrigin.Left + (int)Math.Round(walkTravel * Math.Min(1, age / duration(14)));
                Native.SetWindowPos(handle, IntPtr.Zero, x, walkOrigin.Top, 0, 0, 0x15);
            }
        }

        private void OnClosed(object sender, EventArgs e)
        {
            closed = true;
            SetGazeRenderClock(false);
            ClearFeedback();
            timer.Stop();
            topmostTimer.Stop();
            dragTimer.Stop();
            sizeSaveTimer.Stop();
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.DisplaySettingsChanged -= OnDisplays;
            RegisterInput(false);
            if (source != null && !source.IsDisposed) source.RemoveHook(WindowProc);
            if (rawBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(rawBuffer); rawBuffer = IntPtr.Zero; }
            view.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            if (icon != null) icon.Dispose();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            Remember();
            base.OnClosing(e);
        }

        private static bool IsPressed(int vk) { return Native.GetAsyncKeyState(vk) < 0; }
    }

    internal static class Native
    {
        internal static readonly int[] MouseButtons = { 1, 2, 4, 5, 6 };
        [StructLayout(LayoutKind.Sequential)] internal struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] internal static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int virtualMouseButton);
        [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }
        [StructLayout(LayoutKind.Sequential)] internal struct RawDevice
        {
            public ushort Page, Usage;
            public uint Flags;
            public IntPtr Target;
            public RawDevice(ushort usage, uint flags, IntPtr target) { Page = 1; Usage = usage; Flags = flags; Target = target; }
        }
        [StructLayout(LayoutKind.Sequential)] internal struct RawHeader
        { public uint Type, Size; public IntPtr Device, WParam; }
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetWindowLong(IntPtr h, int i, int value);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterRawInputDevices([In] RawDevice[] devices, uint count, uint deviceSize);
        [DllImport("user32.dll")] internal static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
    }
}
