// MicDucker window, tray icon and startup.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;
using Path = System.IO.Path;
using WF = System.Windows.Forms;

namespace MicDucker
{
    public class Row : INotifyPropertyChanged
    {
        public string Name, Path;
        public string Title { get; set; }
        public ImageSource Icon { get; set; }
        public Action<Row> Toggled;
        string note = ""; bool on;
        public string Note { get { return note; } set { if (note != value) { note = value; Raise("Note"); } } }
        public bool On { get { return on; } set { if (on != value) { on = value; Raise("On"); if (Toggled != null) Toggled(this); } } }
        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string n) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(n)); }
    }

    class MainWindow
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        static readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();
        static readonly Brush Red = Frozen(0xF2, 0x40, 0x35), Gray = Frozen(0x4A, 0x4B, 0x4E), White = Frozen(0xF2, 0xF1, 0xEE);

        public readonly Window Win;
        readonly Settings cfg;
        readonly Engine engine;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal);
        readonly ObservableCollection<Row> music = new ObservableCollection<Row>(), mics = new ObservableCollection<Row>();
        readonly Slider level;
        readonly Border fill;
        readonly Grid channel;
        readonly Canvas scale;
        readonly CheckBox power, boot;
        double shown = -1;
        bool loading = true;
        TimeSpan lastFrame;

        static Brush Frozen(byte r, byte g, byte b) { SolidColorBrush x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        T Find<T>(string n) where T : class { return (T)Win.FindName(n); }

        public MainWindow(Settings s, Engine e)
        {
            cfg = s; engine = e;
            using (Stream x = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml")) Win = (Window)XamlReader.Load(x);
            using (Stream i = Assembly.GetExecutingAssembly().GetManifestResourceStream("MicDucker.ico"))
                Win.Icon = BitmapFrame.Create(i, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            level = Find<Slider>("Level"); fill = Find<Border>("Fill"); channel = Find<Grid>("Channel"); scale = Find<Canvas>("Scale");
            power = Find<CheckBox>("Power"); boot = Find<CheckBox>("Boot");
            Find<ItemsControl>("Music").ItemsSource = music;
            Find<ItemsControl>("Mics").ItemsSource = mics;

            level.Value = cfg.Level;
            power.IsChecked = cfg.Enabled;
            boot.IsChecked = Startup.On;
            Speed("Fast", 200, 250); Speed("Normal", 1300, 300); Speed("Slow", 1500, 1500);

            RadioButton onMic = Find<RadioButton>("WhenMic"), onVoice = Find<RadioButton>("WhenVoice");
            (cfg.OnVoice ? onVoice : onMic).IsChecked = true;
            onMic.Checked += delegate { cfg.OnVoice = false; cfg.Save(); Tick(); };
            onVoice.Checked += delegate { cfg.OnVoice = true; cfg.Save(); Tick(); };

            level.ValueChanged += delegate
            {
                int v = (int)Math.Round(level.Value);
                Find<TextBlock>("LevelText").Text = v + "%";
                if (loading || v == cfg.Level) return;
                cfg.Level = v; dirty = true;
                engine.Preview(1200);
            };
            level.PreviewKeyDown += delegate { level.Tag = "keys"; };
            level.PreviewMouseDown += delegate { level.Tag = null; };
            level.GotKeyboardFocus += delegate { level.Tag = WF.Control.MouseButtons == WF.MouseButtons.None ? "keys" : null; };
            RoutedEventHandler onPower = delegate { cfg.Enabled = power.IsChecked == true; cfg.Save(); Tick(); };
            power.Checked += onPower; power.Unchecked += onPower;
            RoutedEventHandler onBoot = delegate { Startup.On = boot.IsChecked == true; };
            boot.Checked += onBoot; boot.Unchecked += onBoot;
            scale.SizeChanged += delegate { DrawScale(); };

            Win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(Win).Handle;
                int one = 1, bg = 0x2B2928, ink = 0xEEF1F2; // COLORREF is BGR
                DwmSetWindowAttribute(h, 20, ref one, 4);
                DwmSetWindowAttribute(h, 35, ref bg, 4);
                DwmSetWindowAttribute(h, 36, ref ink, 4);
            };
            timer.Interval = TimeSpan.FromMilliseconds(120);
            timer.Tick += delegate { Tick(); };
            timer.Start();
            CompositionTarget.Rendering += Frame;
            engine.WindowOpen = true;
            Win.Closed += delegate
            {
                timer.Stop();
                CompositionTarget.Rendering -= Frame;
                engine.WindowOpen = false;
                if (dirty) cfg.Save();
            };
            Find<TextBlock>("LevelText").Text = cfg.Level + "%";
            loading = false;
            Tick();
        }

        bool dirty;

        void Speed(string name, int hold, int fade)
        {
            RadioButton b = Find<RadioButton>(name);
            b.IsChecked = cfg.HoldMs == hold && cfg.FadeUpMs == fade;
            b.Checked += delegate { cfg.HoldMs = hold; cfg.FadeUpMs = fade; cfg.Save(); };
        }

        void DrawScale()
        {
            scale.Children.Clear();
            for (int v = 0; v <= 100; v += 5)
            {
                double y = scale.ActualHeight * (1 - v / 100.0);
                bool major = v % 25 == 0;
                Border t = new Border();
                t.Width = major ? 12 : 6; t.Height = 1; t.Background = major ? Frozen(0x8A, 0x8B, 0x8E) : Gray;
                Canvas.SetLeft(t, 46 - t.Width); Canvas.SetTop(t, Math.Round(y));
                scale.Children.Add(t);
                if (!major) continue;
                TextBlock n = new TextBlock();
                n.Text = v.ToString(); n.FontSize = 13; n.Width = 26; n.TextAlignment = TextAlignment.Right;
                n.Foreground = (Brush)Win.FindResource("Dim");
                Canvas.SetLeft(n, 0); Canvas.SetTop(n, y - 8);
                scale.Children.Add(n);
            }
        }

        // The bar in the channel is the real volume right now.
        void Frame(object o, EventArgs a)
        {
            TimeSpan t = ((RenderingEventArgs)a).RenderingTime;
            double dt = Math.Min(0.1, (t - lastFrame).TotalSeconds);
            if (dt <= 0) return;
            lastFrame = t;
            double goal = engine.Live;
            shown = shown < 0 ? goal : shown + (goal - shown) * (1 - Math.Exp(-dt * 28));
            // Redraw only when it moved: constant redraws starve the timers on fast monitors.
            double h = Math.Max(0, Math.Min(1, shown)) * channel.ActualHeight;
            if (double.IsNaN(fill.Height) || Math.Abs(fill.Height - h) > 0.1) fill.Height = h;
        }

        void Tick()
        {
            string mic = engine.MicApps;
            bool open = mic != "" && cfg.Enabled, live = open && (!cfg.OnVoice || engine.Heard);
            if (level.IsMouseCaptureWithin) engine.Preview(700);
            else if (dirty) { dirty = false; cfg.Save(); }

            string path; string first = mic.Split(',')[0];
            lock (engine.MicKnown) engine.MicKnown.TryGetValue(first, out path);
            Find<TextBlock>("Status").Text = !cfg.Enabled ? "Turned off" : !open ? "Mic is off"
                : !cfg.OnVoice ? Apps.Friendly(first, path ?? "") + " is using the mic" : live ? "You're speaking" : "Waiting for you to speak";
            Find<TextBlock>("LevelNote").Text = cfg.OnVoice ? "Volume while you speak" : "Volume while the mic is on";
            Find<System.Windows.Shapes.Ellipse>("Lamp").Fill = live ? Red : Gray;
            fill.Background = live ? Red : White;
            if (power.IsChecked != cfg.Enabled) power.IsChecked = cfg.Enabled;

            List<KeyValuePair<string, string>> want = new List<KeyValuePair<string, string>>();
            Playing[] now = engine.Now;
            foreach (Playing p in now) want.Add(new KeyValuePair<string, string>(p.Name, p.Path));
            Sync(music, want, ToggleMusic);
            foreach (Row r in music)
            {
                Playing p = now.First(x => x.Name == r.Name);
                r.Note = p.Active ? Math.Round(p.Volume * 100) + "%" : "";
                Quiet(r, !cfg.NeverLower.Contains(r.Name), ToggleMusic);
            }
            Find<TextBlock>("NoMusic").Visibility = music.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            lock (engine.MicKnown) want = engine.MicKnown.ToList();
            Sync(mics, want, ToggleMic);
            foreach (Row r in mics) Quiet(r, !cfg.IgnoreMic.Contains(r.Name), ToggleMic);
        }

        static void Quiet(Row r, bool on, Action<Row> t) { r.Toggled = null; r.On = on; r.Toggled = t; }

        static void Sync(ObservableCollection<Row> list, List<KeyValuePair<string, string>> want, Action<Row> toggled)
        {
            for (int i = list.Count - 1; i >= 0; i--) if (!want.Any(w => w.Key == list[i].Name)) list.RemoveAt(i);
            foreach (KeyValuePair<string, string> w in want)
            {
                if (list.Any(r => r.Name == w.Key)) continue;
                Row n = new Row();
                n.Name = w.Key; n.Path = w.Value; n.Title = Apps.Friendly(w.Key, w.Value); n.Icon = IconOf(w.Value); n.Toggled = toggled;
                int at = list.TakeWhile(r => string.Compare(r.Title, n.Title, StringComparison.OrdinalIgnoreCase) < 0).Count();
                list.Insert(at, n);
            }
        }

        static HashSet<string> Flip(HashSet<string> set, string name, bool has)
        {
            HashSet<string> c = new HashSet<string>(set, StringComparer.OrdinalIgnoreCase); // new set: the engine thread reads the old one
            if (has) c.Add(name); else c.Remove(name);
            return c;
        }
        void ToggleMusic(Row r) { cfg.NeverLower = Flip(cfg.NeverLower, r.Name, !r.On); cfg.Save(); }
        void ToggleMic(Row r) { cfg.IgnoreMic = Flip(cfg.IgnoreMic, r.Name, !r.On); cfg.Save(); }

        // Store apps keep their icon as a PNG named in the package manifest, not inside the exe.
        static string StoreLogo(string exe)
        {
            DirectoryInfo dir = new FileInfo(exe).Directory;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AppxManifest.xml"))) dir = dir.Parent;
            if (dir == null) return null;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                File.ReadAllText(Path.Combine(dir.FullName, "AppxManifest.xml")), "Square44x44Logo=\"([^\"]+)\"");
            if (!m.Success) return null;
            string rel = Path.Combine(dir.FullName, m.Groups[1].Value);
            string[] all = Directory.GetFiles(Path.GetDirectoryName(rel), Path.GetFileNameWithoutExtension(rel) + "*.png");
            foreach (string want in new[] { "targetsize-48_altform-unplated", "targetsize-32_altform-unplated", "targetsize-48", "targetsize-32", "scale-200", "" })
            {
                string hit = all.FirstOrDefault(f => f.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0 && f.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0);
                if (hit != null) return hit;
            }
            return null;
        }

        static ImageSource IconOf(string path)
        {
            ImageSource s;
            if (icons.TryGetValue(path, out s)) return s;
            try
            {
                string logo = path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0 ? StoreLogo(path) : null;
                if (logo != null)
                {
                    BitmapImage b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(logo); b.EndInit(); b.Freeze();
                    return icons[path] = b;
                }
                using (D.Icon i = D.Icon.ExtractAssociatedIcon(path))
                    s = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
            }
            catch { s = null; }
            icons[path] = s;
            return s;
        }
    }

    class Shell : Application
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        readonly Settings cfg;
        readonly Engine engine;
        readonly WF.NotifyIcon icon = new WF.NotifyIcon();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal);
        readonly D.Icon idle = Draw(D.Color.FromArgb(240, 240, 238)), active = Draw(D.Color.FromArgb(242, 64, 53)), off = Draw(D.Color.FromArgb(120, 120, 120));
        MainWindow main;

        public Shell(Settings s, Engine e, EventWaitHandle quit, EventWaitHandle show)
        {
            cfg = s; engine = e;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            icon.Icon = idle; icon.Text = "MicDucker"; icon.Visible = true;
            icon.MouseClick += delegate(object o, WF.MouseEventArgs a) { if (a.Button == WF.MouseButtons.Left) Open(); };
            WF.ContextMenuStrip m = new WF.ContextMenuStrip();
            WF.ToolStripMenuItem on = new WF.ToolStripMenuItem("On", null, delegate { cfg.Enabled = !cfg.Enabled; cfg.Save(); });
            m.Items.Add("Open MicDucker", null, delegate { Open(); });
            m.Items.Add(on);
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add("Exit", null, delegate { Shutdown(); });
            m.Opening += delegate { on.Checked = cfg.Enabled; };
            icon.ContextMenuStrip = m;
            timer.Interval = TimeSpan.FromMilliseconds(200);
            timer.Tick += delegate
            {
                if (quit.WaitOne(0)) { Shutdown(); return; }
                if (show.WaitOne(0)) Open();
                D.Icon want = !cfg.Enabled ? off : engine.Ducked ? active : idle;
                if (icon.Icon != want) icon.Icon = want;
            };
            timer.Start();
            Exit += delegate { timer.Stop(); icon.Visible = false; if (main != null) main.Win.Close(); engine.Stop(); };
        }

        public void Open()
        {
            if (main == null)
            {
                main = new MainWindow(cfg, engine);
                main.Win.Closed += delegate { main = null; };
                main.Win.Show();
            }
            if (main.Win.WindowState == WindowState.Minimized) main.Win.WindowState = WindowState.Normal;
            main.Win.Activate();
        }

        static D.Icon Draw(D.Color c)
        {
            using (D.Bitmap b = new D.Bitmap(32, 32))
            {
                using (D.Graphics g = D.Graphics.FromImage(b)) { g.SmoothingMode = D.Drawing2D.SmoothingMode.AntiAlias; Glyph(g, c); }
                IntPtr h = b.GetHicon();
                try { return (D.Icon)D.Icon.FromHandle(h).Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        public static void Glyph(D.Graphics g, D.Color c)
        {
            using (D.Brush br = new D.SolidBrush(c))
            using (D.Pen pen = new D.Pen(c, 3))
            using (D.Drawing2D.GraphicsPath cap = new D.Drawing2D.GraphicsPath())
            {
                cap.AddArc(11, 1, 10, 10, 180, 180);
                cap.AddArc(11, 9, 10, 10, 0, 180);
                cap.CloseFigure();
                g.FillPath(br, cap);
                g.DrawArc(pen, 6, 4, 20, 20, 0, 180);
                g.DrawLine(pen, 16, 24, 16, 30);
                g.DrawLine(pen, 10, 30, 22, 30);
            }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string a = args.Length > 0 ? args[0] : "";
            EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\MicDuckerQuit");
            EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\MicDuckerShow");
            if (a == "--list") { Console.Write(Engine.Describe()); return 0; }
            if (a == "--quit") { quit.Set(); return 0; }
            if (a == "--uninstall")
            {
                quit.Set(); // the running copy puts the volumes back before it closes
                using (Mutex m = new Mutex(false, "Local\\MicDuckerRunning"))
                    try { if (m.WaitOne(6000)) m.ReleaseMutex(); } catch (AbandonedMutexException) { }
                Startup.On = false; Startup.StartMenu(false); Startup.AppEntry(false); Startup.WindowsDucking(false);
                Startup.DeleteFiles();
                return 0;
            }
            if (a == "--install") { Startup.On = true; Startup.StartMenu(true); Startup.AppEntry(true); Startup.WindowsDucking(true); return 0; }

            bool first;
            using (Mutex one = new Mutex(true, "Local\\MicDuckerRunning", out first))
            {
                if (!first)
                {
                    // Already running: bring its window up. If that copy is just closing, wait and take over.
                    bool mine = false;
                    if (quit.WaitOne(0)) try { mine = one.WaitOne(10000); } catch (AbandonedMutexException) { mine = true; }
                    if (!mine) { if (a != "--tray") show.Set(); return 0; }
                }
                quit.Reset();
                Settings s = Settings.Load();
                Engine e = new Engine(s);
                SystemEvents.SessionEnding += delegate { e.Stop(); };
                AppDomain.CurrentDomain.ProcessExit += delegate { e.Stop(); };
                Log.Write("started");
                e.Start();
                WF.Application.EnableVisualStyles();
                Shell app = new Shell(s, e, quit, show);
                if (a != "--tray") app.Startup += delegate { app.Open(); };
                app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs x) { Log.Write("window: " + x.Exception); x.Handled = true; };
                app.Run();
                Log.Write("stopped");
            }
            return 0;
        }
    }
}
