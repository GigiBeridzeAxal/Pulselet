using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Pulselet
{
    internal sealed class Overlay : Window
    {
        internal const int Shoulder=10, CompactWidth=248+2*Shoulder, CompactHeight=31, FullWidth=360+2*Shoulder, CanvasHeight=486;
        internal const int HoldDelay=145;
        internal const int Summary=-1, Options=-2;
        readonly Monitor monitor;
        internal readonly UpdateService Updates=new UpdateService();
        internal readonly Grid View, mini, panel;
        readonly Border shell, ctrlKey;
        readonly IslandSurface surface=new IslandSurface();
        readonly System.Media.SoundPlayer themeSound;
        readonly StackPanel rows;
        readonly TextBlock status, heading, signature;
        readonly Ellipse dot;
        readonly Button pin, back, refresh;
        readonly RotateTransform spinner;
        readonly DispatcherTimer pointer = new DispatcherTimer(DispatcherPriority.Input);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Preferences preferences = new Preferences();
        readonly TextBlock[] compact = new TextBlock[3];
        readonly Grid[] slots = new Grid[3];
        readonly Border[] dividers = new Border[3];
        Feed[] visible = Array.Empty<Feed>();
        int lastMask = -1;
        internal static int StripWidth(int count) => count==0 ? 0 : CompactWidth-(3-count)*66;
        readonly List<UsageRow> cards = new List<UsageRow>();
        readonly bool testing;
        Tray tray;
        IntPtr handle;
        long departed=-1, armedAt=-1, messageUntil;
        string message;
        int state=Summary, animation, fullHeight=332;
        bool pinned, spinning, interactive, fading, suppressUntilRelease;
        double dpi=1;
        public bool Opened { get; private set; }

        T Find<T>(string name) where T:class => (T)View.FindName(name);

        internal Overlay(Monitor monitor, bool testing=false)
        {
            this.monitor=monitor;
            this.testing=testing;
            Title="Pulselet";
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            Topmost=true;
            ShowInTaskbar=false;
            ShowActivated=false;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Left=(SystemParameters.PrimaryScreenWidth-FullWidth)/2;
            Top=0;
            Width=FullWidth;
            Height=CanvasHeight;
            if (!testing) preferences.Load(monitor.Feeds);

            Art.Theme(preferences.Light);
            using(var stream=Art.Resource("View.xaml")) View=(Grid)XamlReader.Load(stream);
            Content=View;
            mini=Find<Grid>("Mini");
            panel=Find<Grid>("Panel");
            shell=Find<Border>("Shell");
            ctrlKey=Find<Border>("CtrlKey");
            ((Grid)shell.Child).Children.Insert(0,surface);
            if(!testing) themeSound=new System.Media.SoundPlayer(Art.Resource("Theme.wav"));
            Find<Button>("Theme").Click+=(s,e)=>{
                preferences.Light=!preferences.Light;
                ApplyTheme(true);
                Save();
            };
            ApplyTheme(false);
            panel.IsHitTestVisible=false;
            rows=Find<StackPanel>("Rows");
            status=Find<TextBlock>("Status");
            heading=Find<TextBlock>("Heading");
            signature=Find<TextBlock>("Signature");
            dot=Find<Ellipse>("StatusLight");
            pin=Find<Button>("Pin");
            back=Find<Button>("Back");
            refresh=Find<Button>("Refresh");
            spinner=(RotateTransform)Find<Grid>("RefreshIcon").RenderTransform;
            var install=Find<Button>("Install");
            install.Click+=(s,e)=>UpdateAction();
            Updates.Changed+=()=>{
                install.Visibility=Updates.Available ? Visibility.Visible : Visibility.Collapsed;
                install.IsEnabled=!Updates.Busy;
                install.ToolTip=Updates.Title+" · "+Updates.Note;
                if(state==Options) Navigate(Options);
            };
            Updates.Restart+=Close;
            for(int i=0;i<3;i++)
            {
                var group=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center };
                var icon=Art.Logo((Provider)i,16);
                icon.Margin=new Thickness(0,0,6,0);
                group.Children.Add(icon);
                compact[i]=Art.Label(12.5,bold:true);
                group.Children.Add(compact[i]);
                var slot=slots[i]=new Grid();
                dividers[i]=new Border { Height=13, Width=1, HorizontalAlignment=HorizontalAlignment.Left, Background=Art.Brush("#33FFFFFF") };
                slot.Children.Add(dividers[i]);
                slot.Children.Add(group);
                Grid.SetColumn(slot,i);
                mini.Children.Add(slot);
            }
            pin.Click += (s,e) => Pin(!pinned);
            refresh.Click += (s,e) => {
                RefreshFeedback();
                monitor.Tick(true,state);
            };
            back.Click += (s,e) => Navigate(Summary);
            Find<Button>("More").Click += (s,e) => Navigate(state==Options ? Summary : Options);
            MouseRightButtonUp += (s,e) => { if (interactive) Navigate(state==Options ? Summary : Options); };
            monitor.Changed += Render;
            pointer.Interval=TimeSpan.FromMilliseconds(50);
            pointer.Tick += (s,e) => Proximity();
            Render();

            SourceInitialized += (s,e) => {
                handle=new WindowInteropHelper(this).Handle;
                Native.Style(handle,false);
                if(!testing) HwndSource.FromHwnd(handle).AddHook(GuardInput);
                Center();
            };
            DpiChanged += (s,e) => Dispatcher.BeginInvoke(new Action(Center));
            Loaded += (s,e) => {
                Center();
                if(testing || tray!=null) return;
                SystemEvents.DisplaySettingsChanged += DisplayChanged;
                tray=new Tray(this);
                pointer.Start();
                monitor.Start();
                Updates.Start();
            };
            Closed += (s,e) => {
                SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                pointer.Stop();
                tray?.Dispose();
                themeSound?.Dispose();
                Updates.Dispose();
                monitor.Changed -= Render;
            };
        }

        void ApplyTheme(bool clicked)
        {
            bool light=preferences.Light;
            Art.Theme(light);
            // XAML resources can be frozen during template expansion. Keep their copies
            // separate from the live brushes shared by drawings and generated rows.
            var palette=new Dictionary<string,string> {
                {"Primary","#F6F7FA"}, {"ToolText","#B9BDC8"}, {"Muted","#ADB1BF"},
                {"Hover","#10FFFFFF"}, {"Press","#1AFFFFFF"}, {"Separator","#16FFFFFF"},
                {"KeyBG","#1E1E20"}, {"KeyLine","#48484B"}, {"KeyText","#E9E9ED"},
                {"Track","#383D49"}, {"TrackLine","#535A68"}, {"ThumbFill","#F7F9FF"}
            };
            foreach(var pair in palette) View.Resources[pair.Key]=Art.Brush(pair.Value).Clone();
            surface.Theme(light);
            var toggle=Find<Button>("Theme");
            string label=light ? "Switch to dark mode" : "Switch to light mode";
            toggle.ToolTip=label;
            System.Windows.Automation.AutomationProperties.SetName(toggle,label);
            Find<Path>("Moon").Visibility=light ? Visibility.Collapsed : Visibility.Visible;
            Find<Grid>("Sun").Visibility=light ? Visibility.Visible : Visibility.Collapsed;
            var move=(TranslateTransform)Find<Grid>("Thumb").RenderTransform;
            double from=move.X;
            move.BeginAnimation(TranslateTransform.XProperty,null);
            move.X=light ? 18 : 0;
            if(!clicked || !IsVisible) return;
            if(SystemParameters.ClientAreaAnimation) {
                var motion=new DoubleAnimationUsingKeyFrames { FillBehavior=FillBehavior.Stop };
                void Frame(double x,int ms) => motion.KeyFrames.Add(new EasingDoubleKeyFrame(x,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)),
                    new CubicEase { EasingMode=EasingMode.EaseInOut }));
                Frame(from,0);
                Frame(move.X+(light ? .81 : -.81),210);
                Frame(move.X+(light ? -.14 : .14),320);
                Frame(move.X,418);
                move.BeginAnimation(TranslateTransform.XProperty,motion);
            }
            try { themeSound?.Play(); }
            catch(Exception e) when(e is System.IO.IOException || e is InvalidOperationException ||
                e is System.TimeoutException || e is System.ComponentModel.Win32Exception) { }
        }

        void DisplayChanged(object sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(Center));
        void Center()
        {
            if (handle==IntPtr.Zero) return;
            dpi=Native.GetDpiForWindow(handle)/96d;
            if(dpi<=0) dpi=1;
            Native.Center(handle,dpi,FullWidth,CanvasHeight);
        }

        internal static bool Near(double x, double y, int radius,int count=3) =>
            count>0 && Math.Abs(x) <= StripWidth(count)/2-Shoulder+radius && y>=0 && y<=CompactHeight+radius;

        IntPtr GuardInput(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            // Close the interval between physical Ctrl release and the next pointer tick.
            const int wmNcHitTest=0x84, wmMouseActivate=0x21;
            if(msg==wmNcHitTest && (!interactive || !Native.ControlHeld)) {
                SetInteractive(false);
                handled=true;
                return new IntPtr(-1); // HTTRANSPARENT
            }
            if(msg==wmMouseActivate) {
                handled=true;
                return new IntPtr(3); // MA_NOACTIVATE
            }
            return IntPtr.Zero;
        }

        void SetInteractive(bool value)
        {
            if(interactive==value) return;
            interactive=value;
            if(handle!=IntPtr.Zero) Native.Style(handle,value);
            panel.IsHitTestVisible=value;
            if(!value && IsMouseCaptureWithin) Mouse.Capture(null);
        }

        void Fade(bool value)
        {
            if(fading==value) return;
            fading=value;
            Animate(shell,OpacityProperty,value ? .14 : 1,SystemParameters.ClientAreaAnimation ? (value ? 95 : 145) : 0);
        }

        void Proximity()
        {
            if(!IsVisible || visible.Length==0) return;
            if(!Native.GetCursorPos(out var pos)) {
                HandlePointer(-1000,-1000,false);
                return;
            }
            var origin=PointToScreen(new Point(FullWidth/2,0));
            double x=(pos.X-origin.X)/dpi, y=(pos.Y-origin.Y)/dpi;
            bool ctrl=Native.ControlHeld;
            HandlePointer(x,y,ctrl,ctrl && Native.MouseButtonHeld);
            var interval=TimeSpan.FromMilliseconds(ctrl || interactive ? 20 : 50);
            if(pointer.Interval!=interval) pointer.Interval=interval;
        }

        internal void HandlePointer(double x,double y,bool ctrl,bool buttonDown=false)
        {
            if(visible.Length==0) return;
            bool overPanel=Math.Abs(x)<=FullWidth/2 && y>=0 && y<=fullHeight;
            bool near=Near(x,y,preferences.Radius,visible.Length);
            long now=clock.ElapsedMilliseconds;
            if(!ctrl) suppressUntilRelease=false;
            else if(!interactive && buttonDown) suppressUntilRelease=true;
            if(!ctrl || suppressUntilRelease) {
                Arm(false);
                SetInteractive(false);
                if(!pinned) Expand(false);
                Fade(pinned ? overPanel : Near(x,y,5,visible.Length));
                return;
            }
            Fade(false);
            if(!Opened) {
                Arm(near);
                if(armedAt<0 || now-armedAt<HoldDelay) return;
                Arm(false);
                Expand(true);
            }
            SetInteractive(true);
            if(pinned || overPanel || IsMouseCaptureWithin) departed=-1;
            else if(departed<0) departed=now;
            else if(now-departed>=230) Expand(false);
        }

        void Arm(bool value)
        {
            if((armedAt>=0)==value) return;
            armedAt=value ? clock.ElapsedMilliseconds : -1;
            ctrlKey.Background=Art.Brush(value ? "#244A6F" : "#1E1E20");
            ctrlKey.BorderBrush=Art.Brush(value ? "#79B8FF" : "#48484B");
        }
        public void Reveal()
        {
            if (!IsVisible) { Show(); Center(); if(!testing) pointer.Start(); }
            Fade(false);
            if(visible.Length==0 && !testing) monitor.Tick(true);
        }
        public void Recheck() => monitor.Tick(true);
        public void UpdateAction()
        {
            if(Updates.Available && Opened) Navigate(Options);
            Updates.Click();
        }
        public void HideOverlay()
        {
            Pin(false);
            Arm(false);
            SetInteractive(false);
            Expand(false);
            pointer.Stop();
            Hide();
        }
        void Pin(bool value)
        {
            pinned=value;
            pin.Background=value ? Art.Brush("#254CB7FA") : Brushes.Transparent;
            pin.Foreground=Art.Brush(value ? "#87C7FF" : "#B9BDC8");
            pin.ToolTip=value ? "Unpin" : "Keep visible · hold Ctrl to interact";
            Render();
        }

        static void Animate(FrameworkElement el, DependencyProperty prop, double target, int ms, Action done=null)
        {
            double from=(double)el.GetValue(prop);
            el.BeginAnimation(prop,null);
            el.SetValue(prop, target);
            if(ms==0) { done?.Invoke(); return; }
            var motion=new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(ms)) {
                EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop
            };
            if(done!=null) motion.Completed += (s,e)=>done();
            el.BeginAnimation(prop,motion);
        }

        internal void Expand(bool value, bool instant=false)
        {
            if(value==Opened || (value && visible.Length==0)) return;
            Opened=value;
            if(!value) SetInteractive(false);
            departed=-1;
            int id=++animation;
            monitor.Expanded=value;
            int ms=instant || !SystemParameters.ClientAreaAnimation ? 0 : value ? 245 : 180;
            if(value) {
                panel.Visibility=Visibility.Visible;
                if (!testing) monitor.Tick();
                Render();
            } else mini.Visibility=Visibility.Visible;
            Animate(shell,WidthProperty,value ? FullWidth : StripWidth(visible.Length),ms);
            Animate(shell,HeightProperty,value ? fullHeight : CompactHeight,ms,()=>{
                if (id!=animation) return;
                if (value) mini.Visibility=Visibility.Hidden;
                else {
                    panel.Visibility=Visibility.Hidden;
                    if (state!=Summary) Navigate(Summary);
                    Spin(false);
                }
            });
            Animate(mini,OpacityProperty,value ? 0 : 1,value ? ms/3 : ms);
            Animate(panel,OpacityProperty,value ? 1 : 0,value ? ms : ms/3);
        }

        void RefreshFeedback()
        {
            var feeds=state>=0 ? new[]{monitor.Feeds[state]} : visible;
            if(feeds.Length==0) return;
            var elapsed=feeds.Max(f=>(DateTimeOffset.UtcNow-f.LastAttempt).TotalSeconds);
            if(elapsed<8) {
                message="Checked recently · try in " + Math.Ceiling(8-elapsed) + "s";
                messageUntil=clock.ElapsedMilliseconds+1600;
            }
        }
        void Spin(bool active)
        {
            if(spinning==active) return;
            spinning=active;
            spinner.BeginAnimation(RotateTransform.AngleProperty, active && SystemParameters.ClientAreaAnimation ?
                new DoubleAnimation(0,360,TimeSpan.FromSeconds(1.1)) { RepeatBehavior=RepeatBehavior.Forever } : null);
        }

        internal void Navigate(int next)
        {
            state=next>=0 && !monitor.Feeds[next].Visible ? Summary : next;
            messageUntil=0;
            rows.Children.Clear();
            cards.Clear();
            Find<ScrollViewer>("Scroller").ScrollToTop();
            back.Visibility=state==Summary ? Visibility.Collapsed : Visibility.Visible;
            Find<Path>("Mark").Visibility=state==Summary ? Visibility.Visible : Visibility.Collapsed;
            refresh.Visibility=state==Options ? Visibility.Collapsed : Visibility.Visible;
            heading.Text=state==Summary ? (preferences.Used ? "Used" : "Remaining") :
                state==Options ? "Options" : ((Provider)state).ToString();
            if(state==Options) OptionsPage();
            else {
                int count=state==Summary ? visible.Length : monitor.Feeds[state].Meters.Count;
                for(int i=0;i<count;i++)
                {
                    int index=i;
                    var provider=state==Summary ? visible[i].Provider : (Provider)state;
                    var card=new UsageRow(provider,state==Summary);
                    card.Button.Click += (s,e) => {
                        if (state==Summary) Navigate((int)provider);
                        else if (state>=0 && index<monitor.Feeds[state].Meters.Count) {
                            var feed=monitor.Feeds[state];
                            feed.Selected=feed.Meters[index].Key;
                            Save();
                            Navigate(Summary);
                        }
                    };
                    cards.Add(card);
                    rows.Children.Add(card.Button);
                }
            }
            Find<ScrollViewer>("Scroller").VerticalScrollBarVisibility=cards.Count>5 ?
                ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            int oldHeight=fullHeight;
            fullHeight=state==Options ? 332 : 101+Math.Min(5,cards.Count)*77;
            panel.Height=fullHeight-2;
            if(Opened && fullHeight!=oldHeight)
                Animate(shell,HeightProperty,fullHeight,testing || !SystemParameters.ClientAreaAnimation ? 0 : 140);
            Render();
        }

        void Save() { if (!testing) preferences.Save(monitor.Feeds); }
        Button Option(string label,string note,Action action,bool danger=false)
        {
            var line=new DockPanel();
            var secondary=Art.Label(12,"#ABB2C2");
            secondary.Text=note;
            DockPanel.SetDock(secondary,Dock.Right);
            line.Children.Add(secondary);
            var title=Art.Label(14,danger ? "#FFAB96" : "#F6F7FA",true);
            title.Text=label;
            line.Children.Add(title);
            var button=new Button { Content=line, Height=39, Padding=new Thickness(11,0,11,0) };
            button.Click += (s,e) => action();
            rows.Children.Add(button);
            return button;
        }
        void OptionsPage()
        {
            Option("Display",preferences.Used ? "Quota used" : "Quota remaining",()=>{
                preferences.Used=!preferences.Used; Save(); Navigate(Options);
            });
            Option("Ctrl + hover",preferences.Radius==0 ? "On strip" : preferences.Radius==26 ? "Near · 26 px" : "Wide · 55 px",()=>{
                preferences.Radius=preferences.Radius==0 ? 26 : preferences.Radius==26 ? 55 : 0;
                Save(); Navigate(Options);
            });
            Option("Reset displayed limits","Default windows",()=>{
                foreach(var feed in monitor.Feeds) feed.Selected=null;
                Save(); Navigate(Summary);
            });
            var update=Option(Updates.Title,Updates.Note,UpdateAction);
            update.IsEnabled=!Updates.Busy;
            if(Updates.Available) update.Background=Art.Brush("#203D78C4");
            Option("Hide widget","Restore from tray",HideOverlay);
            Option("Quit Pulselet","Exit",Close,true);
        }

        void UpdateProviders()
        {
            visible=monitor.Feeds.Where(f=>f.Visible).ToArray();
            int count=visible.Length;
            int width=StripWidth(count);
            for(int i=0;i<slots.Length;i++)
            {
                bool show=monitor.Feeds[i].Visible;
                slots[i].Visibility=show ? Visibility.Visible : Visibility.Collapsed;
                mini.ColumnDefinitions[i].Width=show ? new GridLength(1,GridUnitType.Star) : new GridLength(0);
                dividers[i].Visibility=show && visible[0]!=monitor.Feeds[i] ? Visibility.Visible : Visibility.Collapsed;
                if(!show) compact[i].Text="";
            }
            if(count==0) {
                // Leave the tray and subscription checks alive. There is no hover target.
                if(pinned) Pin(false);
                Arm(false);
                SetInteractive(false);
                Expand(false,true);
                shell.Visibility=Visibility.Collapsed;
                state=Summary;
                rows.Children.Clear();
                cards.Clear();
                return;
            }
            mini.Width=width-28;
            shell.Visibility=Visibility.Visible;
            if(!Opened) Animate(shell,WidthProperty,width,0);
            Navigate(state);
        }

        internal void Render()
        {
            // The provider identity matters even if a swap leaves the same number of slots.
            int mask=0;
            foreach(var feed in monitor.Feeds) if(feed.Visible) mask|=1<<(int)feed.Provider;
            if(mask!=lastMask) {
                lastMask=mask;
                UpdateProviders();
                return;
            }
            if(visible.Length==0) return;
            foreach(var feed in visible)
            {
                int i=(int)feed.Provider;
                compact[i].Text=feed.Main?.Value(preferences.Used) ?? (feed.Busy ? "···" : "—");
                compact[i].Foreground=Art.Brush(feed.Stale ? "#F6BB84" : "#F7F8FB");
            }
            if (!Opened && !testing) return;
            if(state>=0 && cards.Count!=monitor.Feeds[state].Meters.Count) { Navigate(state); return; }
            for(int i=0;i<cards.Count;i++)
            {
                var feed=state==Summary ? visible[i] : monitor.Feeds[state];
                cards[i].Render(feed,state==Summary ? feed.Main : feed.Meters[i],preferences.Used,state==Summary);
            }
            var active=state>=0 ? new[]{monitor.Feeds[state]} : visible;
            bool busy=active.Any(f=>f.Busy);
            bool stale=active.Any(f=>f.Stale);
            Spin(state!=Options && busy && Opened);
            dot.Fill=Art.Brush(state==Options ? "#79B8FF" : stale ? "#FFB57A" : busy ? "#79B8FF" : "#75EDB7");
            signature.Text=state<0 ? (pinned ? "Hold Ctrl" : "Pulselet") : preferences.Used ? "Used" : "Remaining";
            string age=active.OrderBy(f=>f.LastRead).First().Age;
            if(state==Options) status.Text="Preferences saved on this PC";
            else if(messageUntil>clock.ElapsedMilliseconds) status.Text=message;
            else if(busy) status.Text="Refreshing usage…";
            else if(stale) status.Text=state==Summary ? "Some readings are out of date" : active[0].Problem ?? "Waiting for new limits";
            else status.Text=state==Summary ? "Updated " + age : (cards.Count>1 ? "Select a limit for the strip" : "Updated " + age);
        }
    }
}
