using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Pulselet
{
    internal static class Checks
    {
        static void Expect(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine("PASS  " + name);
        }

        [STAThread] static int Main(string[] args)
        {
            try
            {
                if(!args.Contains("bench") || args.Contains("software"))
                    RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
                var claude = Quota.Claude(Quota.Json(@"{""rate_limits"":{""five_hour"":{""utilization"":12,""resets_at"":""2099-01-01T00:00:00Z""},""seven_day"":{""utilization"":100,""utilization_precise"":99.8}}}"));
                Expect(claude.Count==2 && claude[0].Remaining==88 && claude[1].Remaining==0, "Claude blocking limit overrides display rounding");
                var row = new UsageRow(Provider.Claude,true);
                var feed = new Feed(Provider.Claude) { Meters=claude, LastRead=DateTimeOffset.UtcNow };
                row.Render(feed,feed.Main,false,true);
                Expect(row.ShowsSecondary, "Weekly meter stays visible at zero remaining");
                var codex = Quota.Codex(Quota.Json(@"{""rateLimitsByLimitId"":{""codex"":{""primary"":{""usedPercent"":36,""windowDurationMins"":10080,""resetsAt"":1880000000}}}}"));
                Expect(codex.Single().Window=="Weekly" && codex[0].Remaining==64, "Codex weekly-only account");
                feed.Meters=codex;
                row.Render(feed,feed.Main,true,true);
                Expect(!row.ShowsSecondary,"Single window has no duplicate meter");
                var agy = Quota.Antigravity(Quota.Json(@"{""command"":{""data"":{""groups"":[{""name"":""Gemini Models"",""buckets"":[{""remaining_fraction"":0.1,""window"":""weekly""},{""remaining_fraction"":0.61,""window"":""5h""}]},{""name"":""Other"",""buckets"":[{""window"":""5h"",""remaining_fraction"":1}]}]}}}"));
                Expect(agy.Count==3 && agy[0].Group=="Gemini" && agy[0].Value(false)=="61%" && agy[0].Value(true)=="39%", "Antigravity groups, fractional limits and ordering");
                Expect(Quota.Codex(null).Count + Quota.Antigravity(null).Count + Quota.Claude(null).Count==0, "No invented values on missing data");
                TestSubscriptions();
                TestUpdates();
                Expect(new Meter("","Weekly",23,DateTimeOffset.UtcNow.AddMinutes(-1)).Value(false)=="—","Expired snapshots hidden");
                foreach(Provider p in Enum.GetValues(typeof(Provider))) Expect(Art.Logo(p, 21).Source != null, p + " icon");
                using (var stream = Art.Resource("View.xaml")) Expect(System.Windows.Markup.XamlReader.Load(stream) != null, "Widget layout");
                var monitor = new Monitor();
                var prefsFile=Path.GetTempFileName();
                try {
                    File.WriteAllLines(prefsFile,new[]{"used","55","a","b","c"});
                    var prefs=new Preferences(prefsFile);
                    prefs.Load(monitor.Feeds);
                    Expect(!prefs.Light && prefs.Used && prefs.Radius==55 && monitor.Feeds[1].Selected=="b",
                        "Preserve settings from before theme support");
                    prefs.Light=true;
                    prefs.Save(monitor.Feeds);
                    var saved=new Preferences(prefsFile);
                    saved.Load(monitor.Feeds);
                    Expect(saved.Light && saved.Used && saved.Radius==55 && monitor.Feeds[2].Selected=="c",
                        "Light theme survives restart alongside usage settings");
                } finally {
                    File.Delete(prefsFile);
                    foreach(var f in monitor.Feeds) f.Selected=null;
                }
                // Only these sample readings are used for the public product screenshots.
                var now=DateTimeOffset.UtcNow;
                monitor.Feeds[0].Meters.Add(new Meter("","5h",68,now.AddMinutes(134.5)));
                monitor.Feeds[0].Meters.Add(new Meter("","Weekly",81,now.AddDays(5)));
                monitor.Feeds[1].Meters.Add(new Meter("","5h",42,now.AddMinutes(48.5)));
                monitor.Feeds[1].Meters.Add(new Meter("","Weekly",63,now.AddDays(4)));
                monitor.Feeds[2].Meters.Add(new Meter("Gemini","5h",86,now.AddMinutes(186.5)));
                monitor.Feeds[2].Meters.Add(new Meter("Gemini","Weekly",57,now.AddDays(3)));
                monitor.Feeds[2].Meters.Add(new Meter("Claude + GPT","5h",100,null));
                monitor.Feeds[2].Meters.Add(new Meter("Claude + GPT","Weekly",92,now.AddDays(2)));
                if(!args.Contains("bench")) TestCombinations(monitor);
                if (args.Contains("live"))
                    Parallel.ForEach(new[]{Provider.Claude,Provider.Codex,Provider.Antigravity}, p=>{
                        var watch = Stopwatch.StartNew();
                        var all = Cli.Read(p, CancellationToken.None);
                        monitor.Feeds[(int)p].Meters=all;
                        Console.WriteLine($"{p} in {watch.Elapsed.TotalSeconds:F2}s: " + (all.Count==0 ? "hidden" : string.Join(", ",all.Select(m=>m.Caption + " " + m.Value(false) + " left"))));
                    });
                foreach(var f in monitor.Feeds) f.LastRead=DateTimeOffset.UtcNow;
                if(args.Contains("bench")) Bench(monitor);
                else if(monitor.Feeds.All(f=>f.Visible)) TestOverlay(monitor,args.Contains("live"));
                else {
                    var widget=new Overlay(monitor,true);
                    int count=monitor.Feeds.Count(f=>f.Visible);
                    Expect(((StackPanel)widget.View.FindName("Rows")).Children.Count==count, "Only subscribed accounts appear in the live overview");
                    widget.Close();
                }
                monitor.Dispose();
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        static void TestUpdates()
        {
            var metadata=Quota.Json(@"{""draft"":false,""prerelease"":false,""tag_name"":""v2.0.0"",""assets"":[{""name"":""Pulselet-2.0.0-windows-x64.zip"",""state"":""uploaded"",""browser_download_url"":""https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v2.0.0/Pulselet-2.0.0-windows-x64.zip""}]}");
            var asset=(System.Collections.Generic.Dictionary<string,object>)((object[])metadata["assets"])[0];
            byte[] bytes;
            using(var buffer=new MemoryStream()) {
                using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true)) {
                    using(var output=zip.CreateEntry("Pulselet-2.0.0-windows-x64/Pulselet.exe").Open()) output.WriteByte(42);
                    using(var output=zip.CreateEntry("other/file.txt").Open()) output.WriteByte(23);
                }
                bytes=buffer.ToArray();
            }
            asset["size"]=bytes.Length;
            using(var sha=SHA256.Create())
                asset["digest"]="sha256:"+BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            var current=new Version(1,3,0,0);
            var next=Release.Parse(metadata,current);
            Expect(next.Version==new Version(2,0,0,0) && next.Unpack(bytes).Single()==42,"Verified release reads only the expected executable");
            Expect(Release.Parse(metadata,next.Version)==null && Release.Parse(metadata,new Version(2,0,1,0))==null,"Skip current and older versions");
            bool Reject(Action check) {
                try {check();return false;} catch(InvalidDataException){return true;}
            }
            bytes[0]^=1;
            Expect(Reject(()=>next.Unpack(bytes)),"Changed download rejected");
            Expect(!Release.Trusted(new Uri("https://github.com.example.org/test")) &&
                !Release.Trusted(new Uri("http://github.com/test")) &&
                Release.Trusted(new Uri("https://release-assets.githubusercontent.com/file")),"Require GitHub HTTPS download hosts");
            metadata["prerelease"]=true;
            Expect(Reject(()=>Release.Parse(metadata,current)),"Ignore prereleases");
            metadata["prerelease"]=false;
            asset["browser_download_url"]="https://github.com/other/project/releases/download/v2.0.0/update.zip";
            Expect(Reject(()=>Release.Parse(metadata,current)),"Reject assets from a different repository");
        }

        static void TestSubscriptions()
        {
            var claude=Quota.Json(@"{""subscription_type"":""free"",""rate_limits"":{""five_hour"":{""utilization"":9}}}");
            Expect(Quota.Subscribed(Provider.Claude,claude).Count==0,"Free Claude plan hidden even with quota");
            claude["subscription_type"]="max";
            Expect(Quota.Subscribed(Provider.Claude,claude).Count==1,"Claude subscription visible");
            claude["rate_limits_available"]=false;
            Expect(Quota.Subscribed(Provider.Claude,claude).Count==0,"Unavailable plan limits hidden");
            var codex=Quota.Json(@"{""rateLimits"":{""primary"":{""usedPercent"":100,""windowDurationMins"":10080}}}");
            Expect(Quota.Subscribed(Provider.Codex,codex).Count==0 && Quota.Subscribed(Provider.Codex,codex,"free").Count==0,"Missing and free Codex plans hidden");
            Expect(Quota.Subscribed(Provider.Codex,codex,"prolite").Single().Remaining==0,"Exhausted subscription remains visible");
            codex.Part("rateLimits")["planType"]="free";
            Expect(Quota.Subscribed(Provider.Codex,codex,"plus").Count==0, "Explicit free tier overrides fallback");
            var google=Quota.Json(@"{""command"":{""data"":{""groups"":[{""name"":""Gemini"",""buckets"":[{""window"":""weekly"",""remaining_fraction"":1}]}]}}}");
            Expect(Quota.Subscribed(Provider.Antigravity,google).Count==0,"Weekly-only Google free tier hidden");
            google["plan_tier"]="Google AI Pro";
            Expect(Quota.Subscribed(Provider.Antigravity,google).Count==1,"Explicit Google subscription recognized");
            var windows=Quota.Json(@"{""command"":{""data"":{""groups"":[{""buckets"":[{""window"":""5h"",""remaining_fraction"":1},{""window"":""weekly"",""remaining_fraction"":1}]}]}}}");
            Expect(Quota.Subscribed(Provider.Antigravity,windows).Count==2,"Paired Antigravity subscription windows");
            windows["plan_tier"]="free";
            Expect(Quota.Subscribed(Provider.Antigravity,windows).Count==0,"Explicit Google free tier overrides quota pattern");
        }

        static void TestCombinations(Monitor monitor)
        {
            var original=monitor.Feeds.Select(f=>f.Meters).ToArray();
            var widget=new Overlay(monitor,true);
            var shell=(Border)widget.View.FindName("Shell");
            var rows=(StackPanel)widget.View.FindName("Rows");
            var heading=(TextBlock)widget.View.FindName("Heading");
            foreach(int mask in new[]{0,1,2,4,3,5,6,7})
            {
                for(int i=0;i<3;i++)
                    monitor.Feeds[i].Meters=(mask & (1<<i))==0 ? new System.Collections.Generic.List<Meter>() : original[i];
                widget.Render();
                var expected=monitor.Feeds.Where(f=>f.Visible).ToArray();
                int n=expected.Length;
                if(n==0) {
                    widget.Expand(true,true);
                    Expect(!widget.Opened && shell.Visibility==Visibility.Collapsed && rows.Children.Count==0,"No subscriptions means no strip or panel");
                    continue;
                }
                bool valid=shell.Visibility==Visibility.Visible && shell.Width==Overlay.StripWidth(n)
                    && widget.mini.Children.OfType<Grid>().Count(c=>c.Visibility==Visibility.Visible)==n;
                widget.Expand(true,true);
                valid &= rows.Children.Count==n && shell.Height==101+n*77;
                for(int i=0;i<n;i++) {
                    ((Button)rows.Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    valid &= heading.Text==expected[i].Provider.ToString() && rows.Children.Count==expected[i].Meters.Count;
                    widget.Navigate(Overlay.Summary);
                }
                widget.Expand(false,true);
                Expect(valid,"Dynamic strip, height and details for "+string.Join(", ",expected.Select(f=>f.Provider.ToString())));
            }
            widget.Expand(true,true);
            widget.Navigate((int)Provider.Codex);
            monitor.Feeds[1].Meters=new System.Collections.Generic.List<Meter>();
            widget.Render();
            Expect(rows.Children.Count==2 && heading.Text=="Remaining", "Sign-out closes removed provider details");
            foreach(var f in monitor.Feeds) f.Meters=new System.Collections.Generic.List<Meter>();
            widget.Render();
            Expect(!widget.Opened && shell.Visibility==Visibility.Collapsed, "Last sign-out removes the overlay");
            widget.Close();
            for(int i=0;i<3;i++) monitor.Feeds[i].Meters=original[i];
        }

        static void Bench(Monitor monitor)
        {
            var widget = new Overlay(monitor,true);
            widget.Show();
            Pump(450);
            int frames=0;
            var proc=System.Diagnostics.Process.GetCurrentProcess();
            TimeSpan cpu=proc.TotalProcessorTime;
            EventHandler frame=(s,e)=>frames++;
            for(int i=0; i<3;i++)
            {
                CompositionTarget.Rendering+=frame;
                widget.Expand(true);
                Pump(260);
                widget.Expand(false);
                Pump(225);
                CompositionTarget.Rendering-=frame;
            }
            Pump(300);
            proc.Refresh();
            Console.WriteLine($"{RenderOptions.ProcessRenderMode}: WS {proc.WorkingSet64/1048576.0:F1} MiB, Private {proc.PrivateMemorySize64/1048576.0:F1} MiB, animation CPU {(proc.TotalProcessorTime-cpu).TotalMilliseconds:F0} ms, {frames} frames");
            widget.Close();
        }

        static void TestOverlay(Monitor monitor, bool live)
        {
            var widget = new Overlay(monitor,true);
            var shell = (Border)widget.View.FindName("Shell");
            var stack = (StackPanel)widget.View.FindName("Rows");
            string path=live ? "design" : "tests";
            Directory.CreateDirectory(path);
            void Save(string name)
            {
                var size=new Size(Overlay.FullWidth,Overlay.CanvasHeight);
                widget.View.Measure(size);
                widget.View.Arrange(new Rect(size));
                widget.View.UpdateLayout();
                var bitmap=new RenderTargetBitmap(Overlay.FullWidth*2,(int)shell.Height*2,192,192,PixelFormats.Pbgra32);
                bitmap.Render(widget.View);
                int inset=(int)(Overlay.FullWidth-shell.Width);
                var crop=new CroppedBitmap(bitmap,new Int32Rect(inset,0,(int)shell.Width*2,bitmap.PixelHeight));
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(crop));
                using(var output=File.Create(Path.Combine(path,name+".png"))) png.Save(output);
            }
            Expect(Overlay.Near(135,25,26) && !Overlay.Near(135,25,0) && !Overlay.Near(0,99,26) && !Overlay.Near(0,-1,26),"Proximity threshold");
            Expect(((TextBlock)((Border)widget.View.FindName("CtrlKey")).Child).Text=="Ctrl","Compact keycap");
            Save("Compact");
            widget.Expand(true,true);
            Save("Expanded");
            var toggle=(Button)widget.View.FindName("Theme");
            using (var wav=Art.Resource("Theme.wav"))
                Expect(wav!=null && wav.Length>44,"Embedded switch audio");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Save("Light");
            var install=(Button)widget.View.FindName("Install");
            install.Visibility=Visibility.Visible;
            widget.Navigate(2);
            Save("LightUpdate");
            var title=(TextBlock)widget.View.FindName("Heading");
            Expect(title.ActualWidth>=82 && title.Text=="Antigravity","Longest heading fits beside Update and theme switch");
            install.Visibility=Visibility.Collapsed;
            widget.Navigate(Overlay.Summary);
            Expect(((Grid)widget.View.FindName("Sun")).Visibility==Visibility.Visible &&
                Art.Brush("#F7F8FB").Color.R<50,"Switch to light palette");
            widget.Navigate(Overlay.Options);
            Save("LightOptions");
            widget.Navigate(Overlay.Summary);
            widget.Expand(false,true);
            Save("LightCompact");
            widget.Expand(true,true);
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Expect(Art.Brush("#F7F8FB").Color.R>240 && ((Grid)widget.View.FindName("Sun")).Visibility==Visibility.Collapsed,
                "Restore dark palette");
            Expect(shell.Width==Overlay.FullWidth && widget.Opened && stack.Children.Count==3,"Expand into three providers");
            ((Button)stack.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Save("Details");
            Expect(stack.Children.Count==monitor.Feeds[2].Meters.Count,"Open model group details");
            ((Button)stack.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Expect(monitor.Feeds[2].Main==monitor.Feeds[2].Meters[1],"Select another primary window");
            widget.Navigate(Overlay.Options);
            Save("Options");
            Expect(stack.Children.Count==6 && widget.Updates.Title=="Check for updates","Options includes manual release check");
            ((Button)stack.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            widget.Navigate(Overlay.Summary);
            Expect(((TextBlock)widget.View.FindName("Heading")).Text=="Used","Switch to used mode");
            widget.Expand(false,true);
            Expect(shell.Width==Overlay.CompactWidth && !widget.Opened,"Collapse to strip");
            if(live || Environment.GetEnvironmentVariable("PULSELET_TEST_WINDOW")=="1") CheckWindowsBehavior(widget,shell);
            widget.Close();
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.PointXY point);
        static void Pump(int delay)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(delay)};
            timer.Tick += (s,e)=>{timer.Stop();frame.Continue=false;};
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        static void CheckWindowsBehavior(Overlay widget, Border shell)
        {
            widget.Show();
            Pump(500);
            var handle=new WindowInteropHelper(widget).Handle;
            bool Hit(double x,double y) {
                var screen=widget.PointToScreen(new Point(x,y));
                return WindowFromPoint(new Native.PointXY{X=(int)screen.X,Y=(int)screen.Y})==handle;
            }
            Expect(GetForegroundWindow()!=handle, "Overlay does not take focus");
            var origin=widget.PointToScreen(new Point(Overlay.FullWidth/2,0));
            var screen=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            Expect(Math.Abs(origin.Y-screen.Top)<1 && Math.Abs(origin.X-screen.Left-screen.Width/2)<=1, "Centered against the physical top edge");
            Expect(!Hit(190,1) && !Hit(190,18) && !Hit(190,160) && !Hit(5,18),"Even the opaque compact strip passes clicks through");
            widget.HandlePointer(0,12,false);
            Pump(240);
            widget.HandlePointer(0,12,false);
            Expect(!widget.Opened && !Hit(190,12) && shell.Opacity<.25, "Ordinary hover fades the strip and never opens it");
            widget.HandlePointer(0,12,true);
            widget.HandlePointer(0,12,true,true);
            Pump(210);
            widget.HandlePointer(0,12,true);
            Expect(!widget.Opened && !Hit(190,12),"Ctrl-click or drag before the dwell does not open the strip");
            widget.HandlePointer(0,12,false);
            widget.HandlePointer(290,490,true);
            Pump(210);
            widget.HandlePointer(290,490,true);
            Expect(!widget.Opened, "Ctrl away from the strip leaves it closed");
            void Approach()
            {
                widget.HandlePointer(128,49,true);
                Expect(!widget.Opened,"Quick Ctrl press stays passive");
                Pump(Overlay.HoldDelay+45);
                widget.HandlePointer(128,49,true);
                Pump(420);
            }
            Approach();
            Expect(widget.Opened && Math.Abs(shell.ActualWidth-Overlay.FullWidth)<1 && Hit(190,160),"Ctrl and proximity open interactive details");
            Expect(GetForegroundWindow()!=handle,"Opening leaves keyboard focus alone");
            var theme=(Button)widget.View.FindName("Theme");
            var thumb=(TranslateTransform)((Grid)widget.View.FindName("Thumb")).RenderTransform;
            theme.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(550);
            Expect(Math.Abs(thumb.X-18)<.01 && widget.Opened && Hit(190,160),
                "Light switch settles without closing the panel");
            theme.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(550);
            Expect(Math.Abs(thumb.X)<.01 && GetForegroundWindow()!=handle,
                "Dark switch settles without taking focus");
            widget.HandlePointer(0,12,false);
            Expect(!widget.Opened && !Hit(190,12) && !Hit(190,160),"Releasing Ctrl immediately passes through even during the closing animation");
            Pump(420);
            Approach();
            var pin=(Button)widget.View.FindName("Pin");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            widget.HandlePointer(290,490,false);
            Pump(340);
            Expect(widget.Opened && !Hit(190,160), "Pin keeps the panel visible and click-through without Ctrl");
            widget.HandlePointer(0,12,true);
            Expect(Hit(190,160), "Holding Ctrl restores pinned controls");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            widget.HandlePointer(290,490,true);
            Pump(420);
            widget.HandlePointer(290,490,true);
            Pump(360);
            // Logical widths can round to a neighboring physical pixel at fractional display scales.
            var deadline=Stopwatch.StartNew();
            while ((shell.ActualWidth>Overlay.CompactWidth+1 || Hit(190,160)) && deadline.ElapsedMilliseconds<1500) Pump(50);
            Expect(!widget.Opened, "Departure dismisses unpinned widget");
            Expect(Math.Abs(shell.ActualWidth-Overlay.CompactWidth)<1,"Strip returns to compact width at system DPI");
            Expect(!Hit(190,160) && !Hit(190,10),"Animated departure restores click-through");
            widget.HideOverlay();
            widget.Reveal();
            Pump(300);
            Expect(widget.IsVisible && !widget.Opened && !Hit(190,10),"Tray restores a passive strip");
        }
    }
}
