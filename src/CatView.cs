using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CatInWindows
{
    public sealed class CatView : FrameworkElement, IDisposable
    {
        const int ClipCount = InteractionClips.LastClip;
        readonly string[] files = new string[ClipCount + 1];
        readonly Timeline[] timelines = new Timeline[ClipCount + 1];
        FileStream stream;
        GifBitmapDecoder decoder;
        int currentClip, currentFrame = -1;
        WriteableBitmap display;
        byte[] canvas;
        byte[] previousPose, blendedPose;
        bool liveGaze, blending;
        double blendStart, lastGazeSample;
        int warming;
        volatile bool disposed;

        public CatView() : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "gifs")) { }

        internal CatView(string directory)
        {
            for (int i = 1; i <= InteractionClips.Dizzy; ++i)
            {
                string prefix = i.ToString("00", CultureInfo.InvariantCulture);
                string[] matches = Directory.GetFiles(directory, prefix + "*.gif");
                if (matches.Length != 1)
                    throw new InvalidDataException("找不到唯一的动作文件 " + prefix + "，请重新安装小猫桌宠。");
                files[i] = matches[0];
            }
            for (int i = InteractionClips.Dizzy + 1; i <= ClipCount; ++i)
            {
                string relative = InteractionClips.AssetPath(i);
                files[i] = Path.Combine(directory, relative);
                if (!File.Exists(files[i]))
                    throw new FileNotFoundException("缺少目光动画 " + relative, files[i]);
            }
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            ShowFrame(12, 0);
        }

        // WPF supplies coordinates in the element's own space, including during walking.
        internal bool ContainsOpaquePoint(Point point)
        {
            if (display == null || ActualWidth <= 0 || ActualHeight <= 0) return false;
            int w = display.PixelWidth, h = display.PixelHeight;
            double scale = Math.Min(ActualWidth / w, ActualHeight / h);
            int x = (int)Math.Floor((point.X - (ActualWidth - w * scale) / 2) / scale);
            int y = (int)Math.Floor((point.Y - (ActualHeight - h * scale) / 2) / scale);
            byte[] visible = blending ? blendedPose : canvas;
            return x >= 0 && y >= 0 && x < w && y < h && visible[(y * w + x) * 4 + 3] >= 32;
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters parameters)
        {
            return ContainsOpaquePoint(parameters.HitPoint)
                ? new PointHitTestResult(this, parameters.HitPoint) : null;
        }

        public double ImageAspectRatio { get { return (double)display.PixelWidth / display.PixelHeight; } }
        public double DurationSeconds(int id) { return GetTimeline(id).DurationMs / 1000.0; }
        public bool IsLooping(int id) { return GetTimeline(id).Loop; }

        static GifBitmapDecoder Open(FileStream input)
        {
            return new GifBitmapDecoder(input,
                BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
        }

        FileStream OpenFile(int id)
        {
            if (id < 1 || id > ClipCount) throw new ArgumentOutOfRangeException("id");
            return new FileStream(files[id], FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }

        Timeline GetTimeline(int id)
        {
            if (id < 1 || id > ClipCount) throw new ArgumentOutOfRangeException("id");
            Timeline ready = Volatile.Read(ref timelines[id]);
            if (ready != null) return ready;
            using (FileStream input = OpenFile(id))
            {
                var parsed = new Timeline(Open(input));
                return Interlocked.CompareExchange(ref timelines[id], parsed, null) ?? parsed;
            }
        }

        // Copy only small immutable timing/rectangle tables off the UI thread.
        // WPF decoders and streams stay on their creating thread.
        internal void PrepareGazeTimelines()
        {
            if (Interlocked.Exchange(ref warming, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                for (int id = InteractionClips.FirstGaze; id <= ClipCount && !disposed; id++)
                {
                    // Optional prefetch. The normal playback path reports an unreadable asset.
                    try { GetTimeline(id); }
                    catch (Exception) { return; }
                }
            });
        }

        void SelectClip(int id)
        {
            FileStream input = OpenFile(id);
            try
            {
                GifBitmapDecoder next = Open(input);
                if (Volatile.Read(ref timelines[id]) == null)
                    Interlocked.CompareExchange(ref timelines[id], new Timeline(next), null);
                if (stream != null) stream.Dispose();
                decoder = next;
                stream = input;
                currentClip = id;
                currentFrame = -1;
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }

        public void ShowFrame(int id, double elapsedSeconds)
        {
            Present(id, elapsedSeconds, 0, false);
        }

        internal void ShowGazeFrame(int id, double elapsedSeconds, double now)
        {
            Present(id, elapsedSeconds, now, true);
        }

        private void Present(int id, double elapsedSeconds, double now, bool tracking)
        {
            bool handoff = tracking && liveGaze && id != currentClip;
            bool restore = !tracking && blending;
            if (handoff)
            {
                if (previousPose == null || previousPose.Length != canvas.Length)
                {
                    previousPose = new byte[canvas.Length];
                    blendedPose = new byte[canvas.Length];
                }
                Buffer.BlockCopy(blending ? blendedPose : canvas, 0, previousPose, 0, canvas.Length);
                blendStart = now - Math.Min(.025, Math.Max(0, now - lastGazeSample));
                blending = true;
            }
            if (!tracking) blending = false;
            liveGaze = tracking;
            if (tracking) lastGazeSample = now;
            if (id != currentClip || decoder == null) SelectClip(id);
            Timeline timeline = timelines[id];
            int next = timeline.FindFrame(elapsedSeconds);
            if (next == currentFrame && !blending && !restore) return;

            if (display == null || display.PixelWidth != timeline.Width || display.PixelHeight != timeline.Height)
            {
                display = new WriteableBitmap(timeline.Width, timeline.Height, 96, 96, PixelFormats.Pbgra32, null);
                canvas = new byte[checked(timeline.Width * timeline.Height * 4)];
                blending = false;
            }
            int stride = timeline.Width * 4;
            if (next != currentFrame)
            {
                Array.Clear(canvas, 0, canvas.Length);
                // Each frame clears to transparent. WIC supplies the local image rectangle.
                var converted = new FormatConvertedBitmap(decoder.Frames[next], PixelFormats.Pbgra32, null, 0);
                converted.CopyPixels(Int32Rect.Empty, canvas, stride, timeline.Top[next] * stride + timeline.Left[next] * 4);
                currentFrame = next;
            }
            byte[] visible = canvas;
            if (blending)
            {
                // The next film keeps playing throughout the join. Interpolate premultiplied
                // channels so overlapping fur stays opaque and both backgrounds stay clear.
                double t = Math.Max(0, (now - blendStart) / .083);
                blending = t < 1;
                if (blending)
                {
                    int weight = (int)Math.Round(256 * t * t * (3 - 2 * t));
                    Mix(previousPose, canvas, blendedPose, weight);
                    visible = blendedPose;
                }
            }
            display.WritePixels(new Int32Rect(0, 0, timeline.Width, timeline.Height), visible, stride, 0);
            InvalidateVisual();
        }

        private static void Mix(byte[] from, byte[] to, byte[] dest, int weight)
        {
            for (int i = 0; i < dest.Length; i++)
                dest[i] = (byte)(from[i] + (((to[i] - from[i]) * weight + 128) >> 8));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (display == null || ActualWidth <= 0 || ActualHeight <= 0) return;
            double scale = Math.Min(ActualWidth / display.PixelWidth, ActualHeight / display.PixelHeight);
            double w = display.PixelWidth * scale, h = display.PixelHeight * scale;
            dc.DrawImage(display, new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h));
        }

        public void Dispose()
        {
            disposed = true;
            if (stream != null) stream.Dispose();
            stream = null;
            decoder = null;
        }

        sealed class Timeline
        {
            internal readonly int Width, Height;
            internal readonly bool Loop;
            internal readonly int[] Left, Top;
            readonly int[] ends;
            internal int DurationMs { get { return ends[ends.Length - 1]; } }

            internal Timeline(GifBitmapDecoder gif)
            {
                BitmapMetadata header = (BitmapMetadata)gif.Metadata;
                Width = QueryNumber(header, "/logscrdesc/Width");
                Height = QueryNumber(header, "/logscrdesc/Height");
                byte[] extension = header.GetQuery("/appext/application") as byte[];
                byte[] repeat = header.GetQuery("/appext/data") as byte[];
                Loop = extension != null && Encoding.ASCII.GetString(extension) == "NETSCAPE2.0"
                       && repeat != null && repeat.Length >= 4 && repeat[1] == 1 && repeat[2] == 0 && repeat[3] == 0;
                int count = gif.Frames.Count;
                if (count == 0 || Width <= 0 || Height <= 0) throw new InvalidDataException("GIF 画布或帧数无效。");
                Left = new int[count];
                Top = new int[count];
                ends = new int[count];
                int total = 0;
                for (int i = 0; i < count; ++i)
                {
                    BitmapFrame frame = gif.Frames[i];
                    BitmapMetadata meta = (BitmapMetadata)frame.Metadata;
                    Left[i] = QueryNumber(meta, "/imgdesc/Left");
                    Top[i] = QueryNumber(meta, "/imgdesc/Top");
                    if (Left[i] + frame.PixelWidth > Width || Top[i] + frame.PixelHeight > Height
                        || QueryNumber(meta, "/grctlext/Disposal") != 2)
                        throw new InvalidDataException("动作 GIF 的帧布局与桌宠素材不符。");
                    int delayMs = QueryNumber(meta, "/grctlext/Delay") * 10;
                    total = checked(total + Math.Max(10, delayMs));
                    ends[i] = total;
                }
            }

            static int QueryNumber(BitmapMetadata metadata, string query)
            {
                object value = metadata.GetQuery(query);
                if (value == null) throw new InvalidDataException("GIF 缺少帧信息 " + query);
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }

            internal int FindFrame(double elapsedSeconds)
            {
                double ms = Math.Max(0, elapsedSeconds) * 1000;
                if (Loop) ms %= DurationMs;
                int time = (int)Math.Min(ms + .000001, DurationMs - 1);
                int i = Array.BinarySearch(ends, time);
                return i < 0 ? ~i : i + 1;
            }
        }
    }
}

