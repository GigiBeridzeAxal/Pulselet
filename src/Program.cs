using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("Pulselet")]
[assembly: AssemblyDescription("At-a-glance AI quota monitor")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace Pulselet
{
    internal static class Program
    {
        [STAThread] public static void Main(string[] args)
        {
            if (args.Length==2 && args[0]=="--apply-update") {
                Installer.Apply(args[1]);
                return;
            }
            using (var mutex = new Mutex(true, @"Local\Pulselet.1", out bool first))
            using (var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pulselet.Show.1"))
            {
                if (!first) { reveal.Set(); return; }
                // On this small surface software rendering avoids a large per-window graphics
                // allocation. See the reproducible animation comparison in Research.md.
                System.Windows.Media.RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                using (var monitor = new Monitor())
                {
                    var overlay = new Overlay(monitor);
                    if(args.Length==2 && args[0]=="--updated")
                        overlay.ContentRendered += (s,e)=>Installer.Confirm(args[1]);
                    var registration = ThreadPool.RegisterWaitForSingleObject(reveal, (s,t) =>
                        overlay.Dispatcher.BeginInvoke(new Action(overlay.Reveal)), null, Timeout.Infinite, false);
                    try { app.Run(overlay); }
                    finally { registration.Unregister(null); }
                }
            }
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct PointXY { public int X,Y; }
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out PointXY p);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,int flags);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr hwnd);
        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        // Check modifier state only. Leave keyboard shortcuts with the foreground application.
        internal static bool ControlHeld => Down(0x11) && !Down(0x12) && !Down(0x5B) && !Down(0x5C) && !Down(0x10);
        internal static bool MouseButtonHeld => Down(1) || Down(2) || Down(4) || Down(5) || Down(6);

        public static void Style(IntPtr handle, bool interactive)
        {
            const int exStyle = -20, toolWindow = 0x80, noActivate = 0x08000000, transparent = 0x20;
            int style = GetWindowLong(handle,exStyle) | toolWindow | noActivate;
            // WS_EX_TRANSPARENT on a layered window passes even its opaque pixels to other apps.
            SetWindowLong(handle,exStyle,interactive ? style & ~transparent : style | transparent);
            const int frameChanged=0x20, noActivatePos=0x10, keepZOrder=4, noMove=2, noSize=1;
            SetWindowPos(handle,IntPtr.Zero,0,0,0,0,frameChanged | noActivatePos | keepZOrder | noMove | noSize);
        }
        public static void Center(IntPtr handle, double scale, int w, int h)
        {
            var area=Forms.Screen.PrimaryScreen.Bounds;
            int width=(int)Math.Ceiling(w*scale);
            SetWindowPos(handle, new IntPtr(-1),area.Left+(area.Width-width)/2,
                area.Top,width,(int)Math.Ceiling(h*scale),0x10);
        }
    }

    internal sealed class Preferences
    {
        readonly string file;
        internal Preferences(string path=null)
        {
            file=path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Pulselet","preferences.txt");
        }
        public bool Used;
        public bool Light;
        public int Radius = 26;
        public void Load(Feed[] feeds)
        {
            try {
                if (!File.Exists(file)) return;
                var lines = File.ReadAllLines(file);
                if (lines.Length < 5) return;
                Used = lines[0]=="used";
                Light = lines.Length >= 6 && lines[5]=="light";
                if (int.TryParse(lines[1],out int r) && (r==0 || r==26 || r==55)) Radius=r;
                for(int i=0;i<3;i++) feeds[i].Selected=lines[2+i];
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
        public void Save(Feed[] feeds)
        {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file,new[]{ Used ? "used" : "remaining", Radius.ToString(),
                    feeds[0].Selected, feeds[1].Selected, feeds[2].Selected, Light ? "light" : "dark" });
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }

    internal sealed class Tray : IDisposable
    {
        readonly Forms.NotifyIcon icon;
        readonly Drawing.Icon image;
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        public Tray(Overlay overlay)
        {
            image=Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            menu.Items.Add("Show Pulselet", null, (s,e)=>overlay.Reveal());
            menu.Items.Add("Recheck subscriptions", null, (s,e)=>overlay.Recheck());
            var update=menu.Items.Add("Check for updates", null, (s,e)=>overlay.UpdateAction());
            overlay.Updates.Changed+=()=> {
                update.Text=overlay.Updates.Title+"  ·  "+overlay.Updates.Note;
                update.Enabled=!overlay.Updates.Busy;
            };
            menu.Items.Add("Hide until reopened", null, (s,e)=>overlay.HideOverlay());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit Pulselet", null, (s,e)=>overlay.Close());
            icon = new Forms.NotifyIcon { Icon=image, Text="Pulselet · Hold Ctrl near the top edge", ContextMenuStrip=menu, Visible=true };
            icon.MouseClick += (s,e) => { if (e.Button == Forms.MouseButtons.Left) overlay.Reveal(); };
        }

        public void Dispose()
        {
            icon.Visible=false;
            icon.Dispose();
            image.Dispose();
            menu.Dispose();
        }
    }
}
