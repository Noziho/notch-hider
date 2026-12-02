// Hides NotchPixel's bottom taskbar and top island until the mouse touches their screen edge.
// The island also comes out by itself for short alerts (volume, notifications, caps lock...).
// NotchHider.exe          start
// NotchHider.exe --stop   stop and put everything back
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class NotchHider
{
    // Settings
    const int EdgePx = 2;          // distance from the screen edge that reveals the bar or island
    const int StayPx = 64;         // the bar stays while the mouse is this close to the bottom
    const int HideDelayMs = 400;   // wait after the mouse leaves
    const double SlideMs = 160;    // slide duration
    const int LookMs = 250;        // how often the island is checked for an alert
    const int LearnMs = 8000;      // something shown longer than this (a call) is not an alert: hide it

    const string MutexName = "NotchHider.Running";
    const string StopName = "NotchHider.Stop";

    class Panel
    {
        public IntPtr Handle;
        public Rect Screen;
        public uint Pid;
        public double Hidden;      // 0 = shown, 1 = hidden
        public bool Show;
        public long LastWanted;
    }

    class Island : Panel
    {
        public int HomeTop;
        public Bitmap Canvas;
        public Rect Shape, Rest;   // what is drawn now / what is drawn when there is no alert
        public bool Looked, HasRest, Alert;
        public long LastLook = -10000, ShapeSince;
    }

    static readonly Dictionary<IntPtr, Panel> bars = new Dictionary<IntPtr, Panel>();
    static readonly Dictionary<IntPtr, Island> islands = new Dictionary<IntPtr, Island>();

    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: real pixels

        if (args.Length > 0 && args[0] == "--stop")
        {
            EventWaitHandle running;
            if (EventWaitHandle.TryOpenExisting(StopName, out running))
            {
                running.Set();
                Thread.Sleep(500);
            }
            // Also repairs the windows if an earlier run was killed.
            FindWindows();
            RestoreAll();
            return;
        }

        bool first;
        using (var mutex = new Mutex(true, MutexName, out first))
        {
            if (!first) return;
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName))
            {
                AppDomain.CurrentDomain.ProcessExit += delegate { RestoreAll(); };
                try { Run(stop); }
                finally { RestoreAll(); }
            }
        }
    }

    static void Run(EventWaitHandle stop)
    {
        var clock = Stopwatch.StartNew();
        long lastScan = -10000, last = 0;
        bool moving = false;

        while (!stop.WaitOne(moving ? 8 : 30))
        {
            long now = clock.ElapsedMilliseconds;
            double step = Math.Min(now - last, 40) / SlideMs;
            last = now;

            // NotchPixel can restart or screens can change, so look again regularly.
            if (now - lastScan > 1000) { FindWindows(); lastScan = now; }

            Pt cursor;
            if (!GetCursorPos(out cursor)) continue; // lock screen

            moving = false;
            foreach (var bar in bars.Values)
            {
                moving |= Slide(bar, WantsBar(bar, cursor), now, step);
                PlaceBar(bar);
            }
            foreach (var island in islands.Values)
            {
                if (now - island.LastLook >= LookMs) { island.LastLook = now; Look(island, now); }
                moving |= Slide(island, island.Alert || WantsIsland(island, cursor), now, step);
                PlaceIsland(island);
            }
        }
    }

    // Moves one step towards shown or hidden. Returns true while still sliding.
    static bool Slide(Panel p, bool wanted, long now, double step)
    {
        if (wanted) { p.Show = true; p.LastWanted = now; }
        else if (p.Show && now - p.LastWanted > HideDelayMs) p.Show = false;

        double target = p.Show ? 0 : 1;
        if (p.Hidden < target) p.Hidden = Math.Min(target, p.Hidden + step);
        else if (p.Hidden > target) p.Hidden = Math.Max(target, p.Hidden - step);
        return p.Hidden != target;
    }

    static double Ease(double t) { return t * t * (3 - 2 * t); }

    static bool Contains(Rect s, Pt c)
    {
        return c.X >= s.Left && c.X < s.Right && c.Y >= s.Top && c.Y < s.Bottom;
    }

    // ---- Bottom bar ----

    static bool WantsBar(Panel bar, Pt c)
    {
        Rect s = bar.Screen;
        if (!Contains(s, c)) return false;
        if (c.Y >= s.Bottom - EdgePx) return true;
        if (!bar.Show) return false;
        if (c.Y >= s.Bottom - StayPx) return true;

        // Keep the bar while the mouse is in one of its pop-ups (previews, tray, quick settings).
        IntPtr under = GetAncestor(WindowFromPoint(c), 2);
        uint pid;
        GetWindowThreadProcessId(under, out pid);
        Rect r;
        return pid == bar.Pid && GetWindowRect(under, out r)
            && r.Top > s.Top + 5 && r.Bottom >= s.Bottom - 140;
    }

    static void PlaceBar(Panel bar)
    {
        Rect r;
        if (!GetWindowRect(bar.Handle, out r)) return;
        int height = r.Bottom - r.Top;
        int top = bar.Screen.Bottom - height + (int)Math.Round(Ease(bar.Hidden) * (height + 2));
        if (r.Top != top || r.Left != bar.Screen.Left) Move(bar.Handle, bar.Screen.Left, top);
    }

    // ---- Top island ----

    static bool WantsIsland(Island i, Pt c)
    {
        Rect r;
        if (!Contains(i.Screen, c) || !GetWindowRect(i.Handle, out r)) return false;
        bool over = Math.Abs(c.X - (r.Left + r.Right) / 2) <= (r.Right - r.Left) / 4;
        if (over && c.Y < i.Screen.Top + EdgePx) return true;
        if (!i.Show) return false;
        if (over && c.Y < i.HomeTop + Math.Max(i.Shape.Bottom, 36) + 8) return true;
        return GetAncestor(WindowFromPoint(c), 2) == i.Handle; // inside the open card
    }

    // Reads the island's own picture (works off-screen too) and decides whether it is an alert.
    static void Look(Island i, long now)
    {
        Rect d;
        if (!ReadShape(i, out d)) { i.Alert = false; return; }
        bool firstLook = !i.Looked;
        i.Looked = true;
        int height = i.Canvas.Height;

        if (!Same(d, i.Shape)) { i.Shape = d; i.ShapeSince = now; }

        // Nothing drawn, or only the slim strip NotchPixel leaves over windows.
        if (d.Bottom < height / 15) { i.Alert = false; return; }

        bool card = d.Bottom > height / 4; // an open card is never learned as "at rest"
        if (!card && (firstLook || now - i.ShapeSince > LearnMs)) { i.Rest = d; i.HasRest = true; }
        i.Alert = !i.HasRest || !Same(d, i.Rest);
    }

    static bool Same(Rect a, Rect b)
    {
        return Math.Abs(a.Left - b.Left) <= 8 && Math.Abs(a.Right - b.Right) <= 8
            && Math.Abs(a.Bottom - b.Bottom) <= 8;
    }

    static bool ReadShape(Island i, out Rect d)
    {
        d = new Rect();
        Rect r;
        if (!IsWindowVisible(i.Handle) || !GetWindowRect(i.Handle, out r)) return false;
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0) return false;
        if (i.Canvas == null || i.Canvas.Width != w || i.Canvas.Height != h)
        {
            if (i.Canvas != null) i.Canvas.Dispose();
            i.Canvas = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        }
        using (Graphics g = Graphics.FromImage(i.Canvas))
        {
            IntPtr dc = g.GetHdc();
            bool ok = PrintWindow(i.Handle, dc, 2); // 2 = include GPU-drawn content
            g.ReleaseHdc(dc);
            if (!ok) return false;
        }

        BitmapData data = i.Canvas.LockBits(new Rectangle(0, 0, w, h),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var row = new int[w];
        int left = w, right = -1, bottom = 0;
        for (int y = 0; y < h; y += 2)
        {
            Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row, 0, w);
            for (int x = 0; x < w; x += 2)
            {
                int p = row[x];
                if ((p & 255) + ((p >> 8) & 255) + ((p >> 16) & 255) <= 12) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                bottom = y;
            }
        }
        i.Canvas.UnlockBits(data);
        if (right >= 0) { d.Left = left; d.Right = right; d.Bottom = bottom; }
        return true;
    }

    static void PlaceIsland(Island i)
    {
        Rect r;
        if (!GetWindowRect(i.Handle, out r)) return;
        // Slide only the drawn part, then move the whole window away.
        int top = i.Hidden >= 1
            ? i.Screen.Top - (r.Bottom - r.Top) - 2
            : i.HomeTop - (int)Math.Round(Ease(i.Hidden) * (Math.Max(i.Shape.Bottom, 36) + 6));
        if (r.Top != top) Move(i.Handle, r.Left, top);
    }

    // ---- Windows ----

    static void Move(IntPtr h, int x, int y)
    {
        // NOSIZE | NOZORDER | NOACTIVATE | ASYNCWINDOWPOS
        SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x4015);
    }

    static void RestoreAll()
    {
        foreach (var bar in bars.Values) { bar.Hidden = 0; PlaceBar(bar); }
        foreach (var island in islands.Values) { island.Hidden = 0; PlaceIsland(island); }
    }

    static void FindWindows()
    {
        var screens = new List<Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            delegate(IntPtr m, IntPtr dc, ref Rect r, IntPtr l) { screens.Add(r); return true; }, IntPtr.Zero);

        var found = new HashSet<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            Rect r;
            if (name.ToString() != "NotchPixel.Overlay" || !GetWindowRect(h, out r)) return true;
            int height = r.Bottom - r.Top;
            if (height <= 0) return true;

            foreach (Rect s in screens)
            {
                // The bar is as wide as its screen and sits at the bottom, or just below when hidden.
                if (height <= 250 && r.Left == s.Left && r.Right == s.Right
                    && r.Top >= s.Bottom - height - 2 && r.Top <= s.Bottom + 20)
                {
                    Panel bar;
                    if (!bars.TryGetValue(h, out bar)) bars[h] = bar = new Panel { Handle = h };
                    bar.Screen = s;
                    GetWindowThreadProcessId(h, out bar.Pid);
                    found.Add(h);
                    break;
                }

                // The island is narrow, centred on the top edge, or just above it when hidden.
                if (r.Right - r.Left < (s.Right - s.Left) / 2
                    && Math.Abs(r.Left + r.Right - s.Left - s.Right) <= 8
                    && r.Top >= s.Top - height - 2 && r.Top <= s.Top + 20)
                {
                    Island island;
                    if (!islands.TryGetValue(h, out island))
                    {
                        if (!IsWindowVisible(h)) break;
                        islands[h] = island = new Island { Handle = h, HomeTop = Math.Max(r.Top, s.Top) };
                    }
                    island.Screen = s;
                    found.Add(h);
                    break;
                }
            }
            return true;
        }, IntPtr.Zero);

        foreach (IntPtr h in new List<IntPtr>(bars.Keys))
            if (!found.Contains(h)) bars.Remove(h);
        foreach (IntPtr h in new List<IntPtr>(islands.Keys))
            if (!found.Contains(h)) islands.Remove(h);
    }

    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    delegate bool MonitorProc(IntPtr m, IntPtr dc, ref Rect r, IntPtr l);

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pt p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
}
