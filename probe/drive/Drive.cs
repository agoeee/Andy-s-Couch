using System.Diagnostics; using Bitmap = System.Drawing.Bitmap; using Graphics = System.Drawing.Graphics; using System.Runtime.InteropServices; using System.Text; using System.Windows.Automation; using System.Windows.Threading;
using AndysCouch.Platform;
namespace AndysCouch {
static class App { public static void Log(Exception e) => Console.WriteLine("LOG " + e); }
static class Drive {
    [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l); delegate bool P(IntPtr h, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int c, uint f);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    static IntPtr FindTitle(string t) { IntPtr f = default; EnumWindows((h, _) => { var s = new StringBuilder(300); GetWindowText(h, s, 300); if (IsWindowVisible(h) && s.ToString().Contains(t)) { f = h; return false; } return true; }, default); return f; }
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static readonly string[] a0 = { "plex1.5-old-02D", "plex1.5-old-04R", "plex1.5-new-02R", "plex1.5-new-04R", "plex1.5-new-12D", "edge1-new-10D" };
    static void Shot(string n) { var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds; using var i = new Bitmap(b.Width, b.Height); using var g = Graphics.FromImage(i); g.CopyFromScreen(0, 0, 0, 0, i.Size); i.Save(n + ".png");
        if (a0.Contains(System.IO.Path.GetFileName(n))) { using var t = new Bitmap(i, 768, 576); using var m = new System.IO.MemoryStream(); t.Save(m, System.Drawing.Imaging.ImageFormat.Jpeg); Console.WriteLine($"IMG {System.IO.Path.GetFileName(n)} {Convert.ToBase64String(m.ToArray())}"); } }
    [STAThread] static void Main(string[] a) {
        // title, out prefix, keys: LRUD E(nter)
        IntPtr w = default; for (int i = 0; i < 40 && w == default; i++) { w = FindTitle(a[0]); Thread.Sleep(500); }
        var c = new StringBuilder(200); GetClassName(w, c, 200); Console.WriteLine($"window {w} class {c} {AppWindows.Bounds(w)}"); if (w == default) { Shot(a[1] + "-none"); return; }
        WindowFocus.Bring(w); Pump(1500);
        if (a[0] == "Plex") {
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds; SetWindowLongPtr(w, -16, new IntPtr(0x96000000L)); SetWindowPos(w, default, 0, 0, b.Width, b.Height, 0x20); Pump(5000);
            var no = AutomationElement.FromHandle(w).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "I Do Not Agree"));
            if (no != null) { ((InvokePattern)no.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); Pump(4000); }
            WindowFocus.Bring(w); Pump(1000);
        }
        var nav = new AppNavigator(); nav.NowhereBack += () => Console.WriteLine("   (nowhere back)");
        nav.SetTarget(w); Pump(3000); int n = 0;
        foreach (char k in a[2]) {
            int key = k switch { 'L' => RemoteKeys.Left, 'R' => RemoteKeys.Right, 'U' => RemoteKeys.Up, 'D' => RemoteKeys.Down, _ => RemoteKeys.Enter };
            bool took = nav.Take(key); Pump(1300);
            string f = "?"; try { var e = AutomationElement.FocusedElement.Current; f = $"{e.ControlType.ProgrammaticName[12..]} \"{e.Name}\" {e.BoundingRectangle}"; } catch (Exception x) { f = x.Message; }
            string box = "none"; EnumWindows((h, _) => { if (h == ((System.Windows.Interop.HwndSource?)null)?.Handle) return true; return true; }, default);
            foreach (System.Windows.Interop.HwndSource s in System.Windows.PresentationSource.CurrentSources) if (s.RootVisual is HighlightWindow { IsVisible: true }) box = AppWindows.Bounds(s.Handle) is var z ? $"{z.Left},{z.Top},{z.Width},{z.Height}" : "";
            Console.WriteLine($"{k} took={took} focus={f} box={box}"); Shot($"{a[1]}-{++n:00}{k}");
        }
        if (a.Length > 3) {
            foreach (AutomationElement e in AutomationElement.FromHandle(w).FindAll(TreeScope.Descendants, new OrCondition(new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document))))
                Console.WriteLine($"  {e.Current.ControlType.ProgrammaticName[12..]} \"{e.Current.Name}\" off={e.Current.IsOffscreen} {e.Current.BoundingRectangle}");
        }
        Environment.Exit(0);
    } } }
