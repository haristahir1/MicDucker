// MicDucker - lowers music/video to a set level while the microphone is on, or only while you speak, then restores it.
// Builds with the C# compiler that ships with Windows (see build.ps1). No dependencies.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("MicDucker")]
[assembly: System.Reflection.AssemblyProduct("MicDucker")]
[assembly: System.Reflection.AssemblyVersion("1.2.3.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace MicDucker
{
    // ---------------------------------------------------------------- Windows audio COM interfaces
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        void OpenPropertyStore(int access, out IntPtr store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr guid, int flags, out IntPtr control);
        void GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int state);                       // 0 inactive, 1 active, 2 expired
        void GetDisplayName(out IntPtr name);
        void SetDisplayName(IntPtr name, IntPtr ctx);
        void GetIconPath(out IntPtr path);
        void SetIconPath(IntPtr path, IntPtr ctx);
        void GetGroupingParam(out Guid g);
        void SetGroupingParam(ref Guid g, IntPtr ctx);
        void RegisterAudioSessionNotification(IntPtr n);
        void UnregisterAudioSessionNotification(IntPtr n);
        void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();          // 0 = yes
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid ctx);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // How loud a stream is right now. Only a number: no sound is read or kept.
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }

    // ---------------------------------------------------------------- process lookup
    class AppInfo { public string Name = ""; public string Path = ""; public DateTime Seen; }

    static class Apps
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr[] info, int len, out int ret);

        static readonly Dictionary<uint, AppInfo> cache = new Dictionary<uint, AppInfo>();

        static AppInfo Query(uint pid, out uint parent)
        {
            parent = 0;
            AppInfo a = new AppInfo();
            IntPtr h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return a;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int n = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref n))
                {
                    a.Path = sb.ToString();
                    a.Name = Path.GetFileNameWithoutExtension(a.Path);
                }
                IntPtr[] info = new IntPtr[6]; // PROCESS_BASIC_INFORMATION; last field = parent pid
                int ret;
                if (NtQueryInformationProcess(h, 0, info, IntPtr.Size * 6, out ret) == 0) parent = (uint)info[5].ToInt64();
            }
            finally { CloseHandle(h); }
            return a;
        }

        static readonly Dictionary<string, string> nice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "Resolve", "DaVinci Resolve" }, { "claude", "Claude" }, { "WhatsApp.Root", "WhatsApp" }, { "chrome", "Google Chrome" },
            { "msedge", "Microsoft Edge" }, { "wallpaper64", "Wallpaper Engine" }, { "wallpaper32", "Wallpaper Engine" }, { "ms-teams", "Microsoft Teams" } };

        public static string Friendly(string name, string path)
        {
            string n;
            if (nice.TryGetValue(name, out n)) return n;
            try { n = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim(); } catch { n = ""; }
            return n == "" || n.Length > 26 ? name : n;
        }

        static readonly HashSet<string> system = Settings.Set("svchost,nvcontainer,audiodg,NVIDIA Overlay,NVIDIA Share,GameBar,GameBarFTServer,SystemSettings,ShellExperienceHost,MicDucker,msedgewebview2");
        public static bool Hidden(string name, string path) { return name == "" || system.Contains(name) || IsGame(path); }
        public static bool IsGame(string path)
        {
            return path.IndexOf("\\steamapps\\common\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\EA SPORTS FC ", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // WebView2 apps (such as WhatsApp) do their audio in msedgewebview2.exe, so climb to the app that owns it.
        public static AppInfo Get(uint pid)
        {
            AppInfo hit;
            if (cache.TryGetValue(pid, out hit) && (DateTime.UtcNow - hit.Seen).TotalSeconds < 30) return hit;
            uint parent;
            AppInfo a = Query(pid, out parent);
            for (int i = 0; i < 6 && a.Name.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase) && parent != 0; i++)
            {
                uint next;
                AppInfo p = Query(parent, out next);
                if (p.Name == "") break;
                a = p; parent = next;
            }
            a.Seen = DateTime.UtcNow;
            if (cache.Count > 300) cache.Clear();
            cache[pid] = a;
            return a;
        }
    }

    // ---------------------------------------------------------------- settings, saved volumes, log
    class Settings
    {
        public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string File_ = Path.Combine(Dir, "settings.ini");

        public volatile bool Enabled = true;
        public volatile int Level = 20;            // percent
        public volatile int FadeDownMs = 80;
        public volatile int FadeUpMs = 1100;
        public volatile int HoldMs = 500;          // wait after you stop before bringing music back
        public volatile bool OnVoice = false;      // false = lower while the mic is open, true = only while you speak
        public volatile float VoiceMargin = 3;     // how many times louder than the background counts as speaking
        // Apps that hold the mic open without you talking into them.
        public HashSet<string> IgnoreMic = Set("Resolve,nvcontainer,NVIDIA Overlay,NVIDIA Share,obs64,svchost,audiodg,GameBar,GameBarFTServer,SystemSettings,FC25,FC26");
        // Apps whose sound is never lowered (voices on calls, games).
        public HashSet<string> NeverLower = Set("Discord,Zoom,ms-teams,Teams,FC25,FC26");
        // Browsers get lowered even when the browser itself is using the mic (YouTube next to a Claude tab).
        public HashSet<string> Browsers = Set("chrome,msedge,firefox,brave,opera,vivaldi,arc,zen");

        public static HashSet<string> Set(string csv)
        {
            return new HashSet<string>(csv.Split(',').Select(s => s.Trim()).Where(s => s != ""), StringComparer.OrdinalIgnoreCase);
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(File_)) { s.Save(); return s; }
                foreach (string line in File.ReadAllLines(File_))
                {
                    int i = line.IndexOf('=');
                    if (i < 1 || line.StartsWith("#")) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    int n; bool isNum = int.TryParse(v, out n);
                    if (k == "Enabled") s.Enabled = v != "0";
                    else if (k == "Level" && isNum) s.Level = Math.Max(0, Math.Min(100, n));
                    else if (k == "FadeDownMs" && isNum) s.FadeDownMs = Math.Max(1, n);
                    else if (k == "FadeUpMs" && isNum) s.FadeUpMs = Math.Max(1, n);
                    else if (k == "HoldMs" && isNum) s.HoldMs = Math.Max(0, n);
                    else if (k == "LowerWhen") s.OnVoice = v.Equals("voice", StringComparison.OrdinalIgnoreCase);
                    else if (k == "VoiceMargin")
                    {
                        float m;
                        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out m)) s.VoiceMargin = Math.Max(1.2f, Math.Min(50, m));
                    }
                    else if (k == "IgnoreMic") s.IgnoreMic = Set(v);
                    else if (k == "NeverLower") s.NeverLower = Set(v);
                    else if (k == "Browsers") s.Browsers = Set(v);
                }
            }
            catch (Exception ex) { Log.Write("settings: " + ex.Message); }
            // What Normal and Fast were in earlier versions
            if ((s.HoldMs == 500 && s.FadeUpMs == 600) || (s.HoldMs == 1300 && s.FadeUpMs == 300)) { s.HoldMs = 500; s.FadeUpMs = 1100; }
            if (s.HoldMs == 200 && s.FadeUpMs == 250) { s.HoldMs = 100; s.FadeUpMs = 350; }
            return s;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(File_, new[] {
                    "# MicDucker settings. Restart MicDucker after editing by hand.",
                    "Enabled=" + (Enabled ? "1" : "0"),
                    "Level=" + Level,
                    "FadeDownMs=" + FadeDownMs,
                    "FadeUpMs=" + FadeUpMs,
                    "HoldMs=" + HoldMs,
                    "# mic = lower while the mic is on, voice = only while you speak:",
                    "LowerWhen=" + (OnVoice ? "voice" : "mic"),
                    "# How many times louder than the background counts as speaking. Raise it if noise lowers the music:",
                    "VoiceMargin=" + VoiceMargin.ToString("0.##", CultureInfo.InvariantCulture),
                    "# Apps that hold the mic open and should NOT lower the music:",
                    "IgnoreMic=" + string.Join(",", IgnoreMic),
                    "# Apps whose sound is never lowered:",
                    "NeverLower=" + string.Join(",", NeverLower),
                    "# Browsers are lowered even when the browser itself uses the mic:",
                    "Browsers=" + string.Join(",", Browsers) });
            }
            catch (Exception ex) { Log.Write("settings: " + ex.Message); }
        }
    }

    static class Log
    {
        static readonly string File_ = Path.Combine(Settings.Dir, "log.txt");
        static readonly object gate = new object();
        public static void Write(string s)
        {
            lock (gate)
            {
                try
                {
                    FileInfo f = new FileInfo(File_);
                    if (f.Exists && f.Length > 200000) f.Delete();
                    File.AppendAllText(File_, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + Environment.NewLine);
                }
                catch { }
            }
        }
    }

    // Original volumes of lowered apps, kept on disk so a crash or a closed app can never leave music stuck low.
    class Saved
    {
        public class Entry { public float Original; public float Ducked; }
        static readonly string File_ = Path.Combine(Settings.Dir, "restore.dat");
        public readonly Dictionary<string, Entry> Map = new Dictionary<string, Entry>();

        public Saved()
        {
            try
            {
                if (File.Exists(File_))
                    foreach (string l in File.ReadAllLines(File_))
                    {
                        string[] p = l.Split('\t');
                        if (p.Length != 3) continue;
                        Entry e = new Entry();
                        e.Original = float.Parse(p[0], CultureInfo.InvariantCulture);
                        e.Ducked = float.Parse(p[1], CultureInfo.InvariantCulture);
                        Map[p[2]] = e;
                    }
            }
            catch (Exception ex) { Log.Write("restore.dat: " + ex.Message); }
        }

        public void Write()
        {
            try
            {
                if (Map.Count == 0) { File.Delete(File_); return; }
                File.WriteAllLines(File_, Map.Select(k =>
                    k.Value.Original.ToString("R", CultureInfo.InvariantCulture) + "\t" +
                    k.Value.Ducked.ToString("R", CultureInfo.InvariantCulture) + "\t" + k.Key));
            }
            catch (Exception ex) { Log.Write("restore.dat: " + ex.Message); }
        }
    }

    // ---------------------------------------------------------------- the engine (runs on one MTA thread)
    class Session
    {
        public object Com;
        public IAudioSessionControl2 Ctl;
        public ISimpleAudioVolume Vol;
        public string Id, Instance;
        public AppInfo App;
        public int State;
        public float Original, Target, Last;
        public void Release() { try { Marshal.ReleaseComObject(Com); } catch { } }
    }

    // Tells speech from background using only the mic's loudness, fed in about 65 times a second.
    class VoiceGate
    {
        const float Least = 0.008f;                 // below this it is silence on any mic
        const int History = 400;                     // about 6 s
        const int Recent = 16, Start = 14, Stay = 5; // of the last 16 readings (250 ms), how many must be loud
        readonly float[] levels = new float[History], sorted = new float[History];
        int count, at, recent;
        float floor;
        public bool Speaking { get; private set; }

        public void Feed(float level, bool lowered, float margin)
        {
            levels[at] = level; at = (at + 1) % History;
            if (count < History) count++;
            // Background = the quietest tenth of the last seconds. Even fast talkers pause that much.
            Array.Copy(levels, sorted, count);
            Array.Sort(sorted, 0, count);
            float quiet = sorted[count / 10];
            if (count < 80) quiet = Math.Min(quiet, 0.01f); // just opened: you may already be talking
            // Music from speakers is part of the background and drops when lowered. Following it down would set off a loop.
            if (!lowered || quiet > floor) floor = quiet;

            float limit = Math.Max(Least, floor * margin) * (Speaking ? 0.6f : 1);
            recent = ((recent << 1) | (level > limit ? 1 : 0)) & ((1 << Recent) - 1);
            int loud = 0;
            for (int b = recent; b != 0; b &= b - 1) loud++;
            Speaking = loud >= (Speaking ? Stay : Start); // speech is sustained; typing leaves gaps
        }
    }

    class OpenMic
    {
        public Session S;
        public IAudioMeterInformation Meter;
        public readonly VoiceGate Gate = new VoiceGate();
    }

    class Playing { public string Name, Path; public float Volume; public bool Active; }

    class Engine
    {
        const float Eps = 0.015f;
        readonly Settings cfg;
        readonly Saved saved = new Saved();
        readonly List<Session> tracked = new List<Session>();
        readonly HashSet<string> handsOff = new HashSet<string>(); // user moved the slider while lowered
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        IMMDeviceEnumerator devices;
        List<IAudioSessionManager2> capture = new List<IAudioSessionManager2>(), render = new List<IAudioSessionManager2>();
        Thread thread;
        Guid ctx = new Guid("6f0f1c0e-6f5b-4b1e-9a51-3f8a7a0d9c11");
        float p; // 0 = normal, 1 = fully lowered

        const int VoicePauseMs = 200;                    // extra wait in voice mode, so gaps between words don't bring music back
        readonly Dictionary<string, OpenMic> open = new Dictionary<string, OpenMic>(); // mics in use, by session

        public volatile bool Ducked, Heard;          // lowered right now; heard you speak just now
        public volatile string MicApps = "";
        public volatile bool WindowOpen;                 // only collect the lists below while someone is looking
        public volatile Playing[] Now = new Playing[0];
        public volatile float Live;                      // loudest volume right now among the apps we lower
        public readonly SortedDictionary<string, string> MicKnown = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase); // name -> path, lock before use
        static readonly string KnownFile = Path.Combine(Settings.Dir, "mic-apps.txt");
        long previewUntil;

        // Lower the music briefly without the mic, so a level can be heard while it is being set.
        public void Preview(int ms) { Interlocked.Exchange(ref previewUntil, DateTime.UtcNow.AddMilliseconds(ms).Ticks); }
        bool Previewing { get { return Interlocked.Read(ref previewUntil) > DateTime.UtcNow.Ticks; } }

        void Know(string name, string path)
        {
            if (Apps.Hidden(name, path)) return;
            lock (MicKnown)
            {
                string old;
                if (MicKnown.TryGetValue(name, out old) && old == path) return;
                MicKnown[name] = path;
                try { File.WriteAllLines(KnownFile, MicKnown.Select(k => k.Key + "\t" + k.Value)); } catch { }
            }
        }

        // Fill the mic list with apps Windows says used the mic lately, so it is useful on first open.
        void LoadKnown()
        {
            try
            {
                if (File.Exists(KnownFile))
                    foreach (string l in File.ReadAllLines(KnownFile))
                    {
                        string[] f = l.Split('\t');
                        if (f.Length == 2 && File.Exists(f[1])) lock (MicKnown) MicKnown[f[0]] = f[1];
                    }
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged"))
                    if (k != null)
                        foreach (string n in k.GetSubKeyNames())
                            using (RegistryKey a = k.OpenSubKey(n))
                            {
                                object t = a.GetValue("LastUsedTimeStart");
                                string path = n.Replace('#', '\\');
                                if (t is long && (DateTime.UtcNow - DateTime.FromFileTimeUtc((long)t)).TotalDays < 60 && File.Exists(path))
                                    Know(Path.GetFileNameWithoutExtension(path), path);
                            }
                foreach (Process w in Process.GetProcessesByName("WhatsApp.Root")) Know("WhatsApp.Root", Apps.Get((uint)w.Id).Path);
            }
            catch (Exception ex) { Log.Write("known apps: " + ex.Message); }
        }

        void Snapshot()
        {
            foreach (Session s in Sessions(capture, false)) { Know(s.App.Name, s.App.Path); s.Release(); }
            Dictionary<string, Playing> all = new Dictionary<string, Playing>(StringComparer.OrdinalIgnoreCase);
            float live = 0;
            foreach (Session s in Sessions(render, false))
            {
                try
                {
                    if (!Apps.Hidden(s.App.Name, s.App.Path))
                    {
                        Playing a;
                        if (!all.TryGetValue(s.App.Name, out a)) { a = new Playing(); a.Name = s.App.Name; a.Path = s.App.Path; all[a.Name] = a; }
                        float v = Get(s);
                        if (s.State == 1 || !a.Active) a.Volume = s.State == 1 && a.Active ? Math.Max(a.Volume, v) : v;
                        if (s.State == 1) { a.Active = true; if (!cfg.NeverLower.Contains(a.Name)) live = Math.Max(live, v); }
                    }
                }
                catch { }
                s.Release();
            }
            Now = all.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (tracked.Count == 0) Live = live;
        }

        public Engine(Settings s) { cfg = s; }

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            stop.Set();
            if (thread != null && thread != Thread.CurrentThread) thread.Join(3000);
        }

        List<IAudioSessionManager2> Managers(int flow)
        {
            List<IAudioSessionManager2> list = new List<IAudioSessionManager2>();
            IMMDeviceCollection col;
            devices.EnumAudioEndpoints(flow, 1, out col);
            int n; col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    IMMDevice d; col.Item(i, out d);
                    Guid iid = typeof(IAudioSessionManager2).GUID;
                    object o; d.Activate(ref iid, 23, IntPtr.Zero, out o);
                    list.Add((IAudioSessionManager2)o);
                    Marshal.ReleaseComObject(d);
                }
                catch (Exception ex) { Log.Write("device skipped: " + ex.Message); }
            }
            Marshal.ReleaseComObject(col);
            return list;
        }

        void RefreshDevices()
        {
            List<IAudioSessionManager2> oldC = capture, oldR = render;
            capture = Managers(1);
            render = Managers(0);
            foreach (IAudioSessionManager2 m in oldC.Concat(oldR)) Marshal.ReleaseComObject(m);
        }

        // Caller owns the returned sessions and must Release() them.
        static List<Session> Sessions(List<IAudioSessionManager2> managers, bool activeOnly)
        {
            List<Session> list = new List<Session>();
            foreach (IAudioSessionManager2 m in managers)
            {
                IAudioSessionEnumerator en = null;
                try
                {
                    m.GetSessionEnumerator(out en);
                    int n; en.GetCount(out n);
                    for (int i = 0; i < n; i++)
                    {
                        object o = null;
                        try
                        {
                            en.GetSession(i, out o);
                            Session s = new Session();
                            s.Com = o;
                            s.Ctl = (IAudioSessionControl2)o;
                            s.Ctl.GetState(out s.State);
                            uint pid; s.Ctl.GetProcessId(out pid);
                            if (s.State == 2 || (activeOnly && s.State != 1) || pid == 0 || s.Ctl.IsSystemSoundsSession() == 0)
                            {
                                s.Release();
                                continue;
                            }
                            s.App = Apps.Get(pid);
                            s.Ctl.GetSessionIdentifier(out s.Id);
                            s.Ctl.GetSessionInstanceIdentifier(out s.Instance);
                            s.Vol = (ISimpleAudioVolume)o;
                            list.Add(s);
                        }
                        catch { if (o != null) Marshal.ReleaseComObject(o); }
                    }
                }
                catch { } // device went away; the next refresh drops it
                finally { if (en != null) Marshal.ReleaseComObject(en); }
            }
            return list;
        }

        HashSet<string> MicUsers()
        {
            HashSet<string> users = new HashSet<string>(StringComparer.OrdinalIgnoreCase), seen = new HashSet<string>();
            foreach (Session s in Sessions(capture, true))
            {
                bool keep = false;
                if (s.App.Name != "" && !Apps.IsGame(s.App.Path))
                {
                    Know(s.App.Name, s.App.Path);
                    if (!cfg.IgnoreMic.Contains(s.App.Name))
                    {
                        users.Add(s.App.Name);
                        seen.Add(s.Instance);
                        if (cfg.OnVoice && !open.ContainsKey(s.Instance))
                        {
                            OpenMic m = new OpenMic();
                            m.S = s; m.Meter = (IAudioMeterInformation)s.Com;
                            open[s.Instance] = m;
                            keep = true;
                        }
                    }
                }
                if (!keep) s.Release();
            }
            foreach (string gone in open.Keys.Where(k => !cfg.OnVoice || !seen.Contains(k)).ToList()) { open[gone].S.Release(); open.Remove(gone); }
            return users;
        }

        bool Speaking()
        {
            bool any = false;
            foreach (OpenMic m in open.Values)
            {
                float level;
                try { m.Meter.GetPeakValue(out level); } catch { continue; } // mic just closed; dropped on the next look
                m.Gate.Feed(level, p > 0, cfg.VoiceMargin);
                any |= m.Gate.Speaking;
            }
            return any;
        }

        static float Get(Session s) { float v; s.Vol.GetMasterVolume(out v); return v; }
        void Put(Session s, float v) { s.Vol.SetMasterVolume(v, ref ctx); s.Last = v; }

        // Start lowering any app that is playing and is not lowered yet.
        void Adopt(HashSet<string> micUsers)
        {
            float level = cfg.Level / 100f;
            bool changed = false;
            foreach (Session s in Sessions(render, true))
            {
                bool keep = false;
                try
                {
                    string name = s.App.Name;
                    bool skip = name == "" || cfg.NeverLower.Contains(name) || Apps.IsGame(s.App.Path)
                        || (micUsers.Contains(name) && !cfg.Browsers.Contains(name))
                        || handsOff.Contains(s.Id) || tracked.Any(t => t.Instance == s.Instance);
                    if (!skip)
                    {
                        float v = Get(s);
                        Saved.Entry e;
                        // A session opened by an already lowered app starts out low: use the app's real volume.
                        if (saved.Map.TryGetValue(s.Id, out e) && Math.Abs(v - e.Ducked) < Eps) v = e.Original;
                        if (v > level + Eps)
                        {
                            s.Original = v; s.Target = level; s.Last = Get(s);
                            e = new Saved.Entry(); e.Original = v; e.Ducked = level;
                            saved.Map[s.Id] = e;
                            tracked.Add(s);
                            keep = changed = true;
                            Log.Write(string.Format(CultureInfo.InvariantCulture, "lower {0}: {1:P0} -> {2:P0}", name, v, level));
                        }
                    }
                }
                catch (Exception ex) { Log.Write("adopt: " + ex.Message); }
                if (!keep) s.Release();
            }
            if (changed) saved.Write();
        }

        // The level or the app list was changed in the window while music is lowered.
        void Retarget()
        {
            float level = cfg.Level / 100f;
            bool changed = false;
            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                Session s = tracked[i];
                if (cfg.NeverLower.Contains(s.App.Name))
                {
                    try { Put(s, s.Original); saved.Map.Remove(s.Id); } catch { }
                    s.Release(); tracked.RemoveAt(i); changed = true;
                    continue;
                }
                float t = Math.Min(s.Original, level);
                if (Math.Abs(t - s.Target) < 0.001f) continue;
                s.Target = t;
                Saved.Entry e;
                if (saved.Map.TryGetValue(s.Id, out e)) { e.Ducked = t; changed = true; }
            }
            if (changed) saved.Write();
        }

        // Volume at p (0 = normal, 1 = lowered). Ears don't hear volume evenly: a straight line from 3 % to 100 % sounds like
        // a jump. So this moves evenly in heard loudness (about volume to the power 0.6) and eases in and out.
        static float Fade(float normal, float lowered, float p)
        {
            if (p <= 0) return normal;
            if (p >= 1) return lowered;
            double a = Math.Pow(normal, 0.6), b = Math.Pow(lowered, 0.6);
            return (float)Math.Pow(a + (b - a) * p * p * (3 - 2 * p), 1 / 0.6);
        }

        void Apply()
        {
            float live = 0;
            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                Session s = tracked[i];
                try
                {
                    float now = Get(s);
                    // Changed by someone else. Back at the original = the app re-applied its own volume, so lower again.
                    // Anything else = you moved the slider, so your choice stays.
                    if (Math.Abs(now - s.Last) > Eps && Math.Abs(now - s.Original) > Eps)
                    {
                        Log.Write(string.Format(CultureInfo.InvariantCulture, "{0} changed by hand to {1:P0}, leaving it", s.App.Name, now));
                        handsOff.Add(s.Id);
                        saved.Map.Remove(s.Id);
                        saved.Write();
                        s.Release();
                        tracked.RemoveAt(i);
                        continue;
                    }
                    float want = Fade(s.Original, s.Target, p);
                    if (Math.Abs(now - want) > 0.0005f) Put(s, want);
                    live = Math.Max(live, want);
                }
                catch { s.Release(); tracked.RemoveAt(i); } // app closed; restore.dat still has its volume
            }
            if (tracked.Count > 0) Live = live;
        }

        void Finish()
        {
            foreach (Session s in tracked)
            {
                bool ok = false;
                try
                {
                    int st; s.Ctl.GetState(out st);
                    ok = st != 2 && Math.Abs(Get(s) - s.Original) < Eps;
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "restore {0}: {1:P0}{2}", s.App.Name, s.Original, ok ? "" : " (when it plays again)"));
                }
                catch { }
                if (ok) saved.Map.Remove(s.Id);
                s.Release();
            }
            tracked.Clear();
            handsOff.Clear();
            saved.Write();
        }

        // Fix apps that closed (or MicDucker crashed) while they were lowered.
        void RestoreLeftovers()
        {
            if (saved.Map.Count == 0) return;
            bool changed = false;
            HashSet<string> done = new HashSet<string>();
            foreach (Session s in Sessions(render, false))
            {
                try
                {
                    Saved.Entry e;
                    if (saved.Map.TryGetValue(s.Id, out e))
                    {
                        if (Math.Abs(Get(s) - e.Ducked) < Eps)
                        {
                            Put(s, e.Original);
                            Log.Write(string.Format(CultureInfo.InvariantCulture, "recovered {0}: {1:P0}", s.App.Name, e.Original));
                        }
                        done.Add(s.Id);
                        changed = true;
                    }
                }
                catch { }
                s.Release();
            }
            foreach (string id in done) saved.Map.Remove(id);
            if (changed) saved.Write();
        }

        void Run()
        {
            Stopwatch clock = Stopwatch.StartNew();
            long lastVoice = -99999, lastDevices = -99999, lastMic = -99999, lastAdopt = -99999, lastFix = -99999, lastOn = -99999, lastUi = -99999, lastStep = 0;
            LoadKnown();
            HashSet<string> users = new HashSet<string>();
            string shown = "";
            while (true)
            {
                bool quitting = stop.WaitOne(0);
                try
                {
                    long now = clock.ElapsedMilliseconds;
                    if (devices == null) devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                    if (now - lastDevices > 3000) { lastDevices = now; RefreshDevices(); }
                    if (now - lastMic >= 80)
                    {
                        lastMic = now;
                        HashSet<string> u = MicUsers();
                        if (u.Count > 0) { users = u; if (!cfg.OnVoice) lastOn = now; }
                        string label = string.Join(", ", u);
                        if (label != shown) { shown = label; MicApps = label; Log.Write(label == "" ? "mic closed" : "mic in use by " + label); }
                    }
                    if (open.Count > 0 && now - lastVoice >= 14) { lastVoice = now; if (Speaking()) lastOn = now; }
                    int hold = cfg.HoldMs + (open.Count > 0 ? VoicePauseMs : 0); // once the mic closes there is no next word to wait for
                    bool preview = Previewing;
                    bool want = !quitting && (preview || (cfg.Enabled && now - lastOn <= (p > 0 || Ducked ? hold : 0) + 100));
                    Heard = open.Count > 0 && now - lastOn <= hold + 100;
                    if (tracked.Count > 0) Retarget();
                    if (want && now - lastAdopt >= 250) { lastAdopt = now; Adopt(users); }

                    float dt = Math.Min(100, now - lastStep);
                    lastStep = now;
                    float old = p;
                    if (want) p = Math.Min(1, p + dt / cfg.FadeDownMs);
                    else p = quitting ? 0 : Math.Max(0, p - dt / cfg.FadeUpMs);
                    Ducked = want;
                    if (tracked.Count > 0) Apply();
                    if (!want && p == 0 && (tracked.Count > 0 || handsOff.Count > 0)) Finish();
                    if (!want && p == 0 && now - lastFix > 2000) { lastFix = now; RestoreLeftovers(); }
                    if (WindowOpen && now - lastUi >= 250) { lastUi = now; Snapshot(); }
                    if (quitting) return;
                    int wait = preview || p != old || (p > 0 && p < 1) ? 12 : 80;
                    if (open.Count > 0) wait = (int)Math.Max(1, Math.Min(wait, 15 - (clock.ElapsedMilliseconds - lastVoice)));
                    stop.WaitOne(wait);
                }
                catch (Exception ex)
                {
                    Log.Write("retrying after: " + ex.Message); // e.g. the Windows audio service restarted
                    if (quitting) return;
                    capture.Clear(); render.Clear(); open.Clear(); devices = null; lastDevices = -99999;
                    stop.WaitOne(1000);
                }
            }
        }

        public static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            Thread t = new Thread(delegate()
            {
                Engine e = new Engine(new Settings());
                e.devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                e.RefreshDevices();
                for (int k = 0; k < 2; k++)
                    foreach (Session s in Sessions(k == 0 ? e.capture : e.render, false))
                    {
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1,-8} {2,-22} {3:0.000}", k == 0 ? "MIC " : "PLAY", s.State == 1 ? "active" : "idle", s.App.Name, Get(s)));
                        s.Release();
                    }
            });
            t.SetApartmentState(ApartmentState.MTA);
            t.Start(); t.Join();
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- start with Windows
    static class Startup
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Audio = @"Software\Microsoft\Multimedia\Audio";
        static readonly string Exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
        static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MicDucker.lnk");

        public static void StartMenu(bool add)
        {
            if (!add) { File.Delete(Link); return; }
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(t);
            dynamic l = shell.CreateShortcut(Link);
            l.TargetPath = Exe; l.WorkingDirectory = Settings.Dir; l.Description = "Lowers music while your mic is on or while you speak";
            l.Save();
        }

        // Lists MicDucker under Settings > Apps, with a working Uninstall button.
        public static void AppEntry(bool add)
        {
            const string key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MicDucker";
            if (!add) { Registry.CurrentUser.DeleteSubKeyTree(key, false); return; }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key))
            {
                k.SetValue("DisplayName", "MicDucker");
                k.SetValue("DisplayVersion", "1.2.3");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Settings.Dir);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // Only MicDucker's own files; the src folder stays. The exe goes a moment later, once this process has ended.
        public static void DeleteFiles()
        {
            foreach (string f in new[] { "settings.ini", "mic-apps.txt", "restore.dat", "log.txt" })
                try { File.Delete(Path.Combine(Settings.Dir, f)); } catch { }
            ProcessStartInfo p = new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Exe + "\"");
            p.CreateNoWindow = true; p.UseShellExecute = false;
            Process.Start(p);
        }

        public static bool On
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Run)) return k != null && k.GetValue("MicDucker") != null; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Run))
                    if (value) k.SetValue("MicDucker", "\"" + Exe + "\" --tray");
                    else k.DeleteValue("MicDucker", false);
            }
        }
        // Windows has its own "reduce other sounds by 80%" during calls. Stacked on top of ours, 20% would become 4%.
        public static void WindowsDucking(bool off)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Audio))
                if (off) k.SetValue("UserDuckingPreference", 3, RegistryValueKind.DWord);
                else k.DeleteValue("UserDuckingPreference", false);
        }
    }
}
