using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml;
using Path = System.Windows.Shapes.Path;

namespace Pulselet
{
    internal static class Art
    {
        static readonly Dictionary<string, SolidColorBrush> Palette = new Dictionary<string, SolidColorBrush>();
        static readonly Dictionary<Provider, DrawingImage> Logos = new Dictionary<Provider, DrawingImage>();
        internal static readonly string[] Accent = { "#FF9977", "#79B8FF", "#65E1C2" };
        // Brushes are shared by the icon drawings, meters, and text in the single overlay.
        static readonly Dictionary<string,string> Day = new Dictionary<string,string> {
            {"#FF9977","#BD4922"}, {"#79B8FF","#1E62BF"}, {"#65E1C2","#04725D"},
            {"#F7F8FB","#151B29"}, {"#F6F7FA","#151B29"}, {"#E9E9ED","#192135"},
            {"#B9BDC8","#515F76"}, {"#B5B9C6","#465369"}, {"#AFB4C1","#536076"},
            {"#ADB1BF","#556078"}, {"#ABB2C2","#536076"}, {"#A4A8B4","#657286"},
            {"#FFAB96","#AD311E"}, {"#FFBA86","#914318"}, {"#F6BB84","#8C4119"},
            {"#FFB57A","#A84418"}, {"#75EDB7","#128768"}, {"#87C7FF","#1B5EAC"},
            {"#20FFFFFF","#DDE3EC"}, {"#38FFFFFF","#C9D3DF"}, {"#33FFFFFF","#CDD4DD"},
            {"#16FFFFFF","#DAE1EC"}, {"#10FFFFFF","#0F13294A"}, {"#1AFFFFFF","#1C13294A"},
            {"#1E1E20","#E9EEF6"}, {"#48484B","#B6C2D3"}, {"#244A6F","#C6DDF9"},
            {"#383D49","#D6E6FE"}, {"#535A68","#BCD3F3"}, {"#F7F9FF","#215FC0"}
        };
        static bool light;
        static Color Tone(string key) => (Color)ColorConverter.ConvertFromString(
            light && Day.TryGetValue(key,out string value) ? value : key);
        internal static void Theme(bool useLight)
        {
            if(light==useLight) return;
            light=useLight;
            foreach(var entry in Palette) entry.Value.Color=Tone(entry.Key);
        }
        internal static SolidColorBrush Brush(string hex)
        {
            if (Palette.TryGetValue(hex, out var brush)) return brush;
            brush = new SolidColorBrush(Tone(hex));
            Palette.Add(hex,brush);
            return brush;
        }
        internal static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        internal static Image Logo(Provider p, int size)
        {
            if (!Logos.TryGetValue(p, out DrawingImage logo))
            {
                var svg = new XmlDocument { XmlResolver = null };
                using(var s = Resource(p.ToString().ToLowerInvariant() + ".svg")) svg.Load(s);
                var group = new DrawingGroup();
                group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,24,24))));
                foreach (XmlElement path in svg.GetElementsByTagName("path"))
                {
                    // SVG allows the arc flags and endpoint to touch; separate them for WPF.
                    string d = Regex.Replace(path.GetAttribute("d"),
                        @"([aA]\s*[.\d]+\s+[.\d]+\s+0\s+)([01])([01])", "$1$2 $3 ");
                    var geom = Geometry.Parse(d);
                    group.Children.Add(new GeometryDrawing(Brush(Accent[(int)p]), null, geom));
                }
                logo = new DrawingImage(group);
                Logos.Add(p, logo);
            }
            return new Image { Source = logo, Width=size, Height=size, VerticalAlignment=VerticalAlignment.Center };
        }

        internal static TextBlock Label(double size, string color = "#F7F8FB", bool bold = false) =>
            new TextBlock { VerticalAlignment=VerticalAlignment.Center, FontSize=size, Foreground=Brush(color),
                FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming=TextTrimming.CharacterEllipsis };
    }

    // Draw one continuous edge from the bezel into the rounded base. The shoulders
    // stay the same size as the width and lower corner radius animate.
    internal sealed class IslandSurface : FrameworkElement
    {
        LinearGradientBrush surface;
        internal void Theme(bool light)
        {
            surface=light ? new LinearGradientBrush(Colors.White,Color.FromRgb(247,249,253),90) :
                new LinearGradientBrush(Colors.Black,Color.FromRgb(7,7,9),90);
            surface.Freeze();
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth, h=ActualHeight, s=Overlay.Shoulder;
            if (w < 80 || h < 24) return;
            double r=Math.Min(25, 16 + (h-Overlay.CompactHeight)*.055);
            const double k=.58;
            var shape=new StreamGeometry();
            using(var g=shape.Open())
            {
                g.BeginFigure(new Point(0,0), true, true);
                g.BezierTo(new Point(k*s,0),new Point(s,s*(1-k)),new Point(s,s),true,true);
                g.LineTo(new Point(s,h-r),true,true);
                g.BezierTo(new Point(s,h-r*(1-k)),new Point(s+r*(1-k),h),new Point(s+r,h),true,true);
                g.LineTo(new Point(w-s-r,h),true,true);
                g.BezierTo(new Point(w-s-r*(1-k),h),new Point(w-s,h-r*(1-k)),new Point(w-s,h-r),true,true);
                g.LineTo(new Point(w-s,s),true,true);
                g.BezierTo(new Point(w-s,s*(1-k)),new Point(w-k*s,0),new Point(w,0),true,true);
            }
            shape.Freeze();
            dc.DrawGeometry(surface,null,shape);
        }
    }

    internal sealed class MeterBar : FrameworkElement
    {
        readonly Brush fill;
        readonly bool small;
        double value = -1;
        public MeterBar(Provider provider, bool small=false)
        {
            this.small=small;
            Height=small ? 4 : 7;
            VerticalAlignment=VerticalAlignment.Center;
            fill=Art.Brush(Art.Accent[(int)provider]);
        }
        public void Show(double percent)
        {
            if (value == percent) return;
            value = percent;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            if(ActualWidth<=0 || ActualHeight<=0) return;
            if(small) {
                double radius=ActualHeight/2;
                dc.DrawRoundedRectangle(Art.Brush("#38FFFFFF"),null,new Rect(0,0,ActualWidth,ActualHeight),radius,radius);
                if(value>0) dc.DrawRoundedRectangle(fill,null,new Rect(0,0,ActualWidth*value/100,ActualHeight),radius,radius);
                return;
            }
            double step = (ActualWidth+2)/40;
            if(step<3) return;
            for(int i=0; i<40; i++)
            {
                double fraction = Math.Max(0,Math.Min(1,value*.4-i));
                double x = Math.Round(i*step);
                double w = Math.Round((i+1)*step)-2-x;
                dc.DrawRoundedRectangle(Art.Brush("#20FFFFFF"),null,new Rect(x,0,w,ActualHeight),1,1);
                if (fraction>0) dc.DrawRoundedRectangle(fill,null,new Rect(x,0,w*fraction,ActualHeight),1,1);
            }
        }
    }

    internal sealed class UsageRow
    {
        public readonly Button Button;
        readonly TextBlock title, sub, right, number, badge, secondaryLabel;
        readonly MeterBar bar, secondaryBar;
        public UsageRow(Provider provider, bool overview)
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(19) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
            var line = new DockPanel();
            number = Art.Label(18, bold:true);
            DockPanel.SetDock(number,Dock.Right);
            line.Children.Add(number);
            if (overview) {
                var pic = Art.Logo(provider,21);
                pic.Margin=new Thickness(0,0,10,0);
                line.Children.Add(pic);
            }
            title=Art.Label(15,bold:true);
            title.MaxWidth=205;
            line.Children.Add(title);
            badge=Art.Label(11.5,"#AFB4C1");
            badge.Margin=new Thickness(9,2,4,0);
            line.Children.Add(badge);
            bar = new MeterBar(provider);
            var description = new DockPanel();
            right = Art.Label(12,"#B5B9C6");
            DockPanel.SetDock(right,Dock.Right);
            description.Children.Add(right);
            secondaryBar=new MeterBar(provider,true) { Width=54, Margin=new Thickness(8,0,8,0) };
            secondaryLabel=Art.Label(12,"#B5B9C6");
            DockPanel.SetDock(secondaryBar,Dock.Right);
            DockPanel.SetDock(secondaryLabel,Dock.Right);
            description.Children.Add(secondaryBar);
            description.Children.Add(secondaryLabel);
            sub = Art.Label(12,"#B5B9C6");
            sub.Margin = new Thickness(0,0,6,0);
            description.Children.Add(sub);
            Grid.SetRow(bar,1);
            Grid.SetRow(description,2);
            root.Children.Add(line);
            root.Children.Add(bar);
            root.Children.Add(description);
            Button = new Button { Content=root, Height=77, Padding=new Thickness(11,0,11,0) };
        }

        public void Render(Feed feed, Meter m, bool used, bool overview)
        {
            bool selected = !overview && m == feed.Main;
            var color = Art.Brush(Art.Accent[(int)feed.Provider]);
            title.Text = overview ? feed.Provider.ToString() : m?.Caption;
            badge.Text = overview ? m?.Group : (selected ? "On strip" : "");
            badge.Foreground = selected ? color : Art.Brush("#AFB4C1");
            number.Text = m == null ? (feed.Busy ? "···" : "—") : m.Value(used);
            bool stale = feed.Stale || m == null || m.Expired;
            number.Foreground = Art.Brush(stale ? "#A4A8B4" : "#F7F8FB");
            bar.Show(m == null || m.Expired ? -1 : used ? 100 - m.Remaining : m.Remaining);
            bar.Opacity = stale ? .42 : 1;
            string leftText;
            Meter other=null;
            right.Text = "";
            if (m == null || m.Expired) {
                leftText = feed.Problem ?? (m == null ? "Checking quota…" : "Waiting for a new limit…");
            } else if (overview) {
                other = feed.Meters.Find(v => v != m && v.Group == m.Group && !v.Expired);
                leftText = m.Reset.HasValue ? "Resets in " + m.Countdown() : "No reset scheduled";
                if (other != null) {
                    leftText = m.Window + "  ·  " + leftText;
                    right.Text = other.Value(used);
                } else right.Text = m.Window;
                if (feed.Stale) leftText = "Last reading " + feed.Age;
            } else {
                leftText = m.Reset.HasValue ? "Resets " + m.Reset.Value.LocalDateTime.ToString("ddd, MMM d  ·  HH:mm") : "No reset scheduled";
                right.Text = m.Reset.HasValue ? "In " + m.Countdown() : "";
            }
            secondaryLabel.Visibility=secondaryBar.Visibility=other==null ? Visibility.Collapsed : Visibility.Visible;
            secondaryLabel.Text=other?.Window ?? "";
            right.Foreground=other!=null && !stale ? color : Art.Brush("#B5B9C6");
            right.FontWeight=other!=null ? FontWeights.SemiBold : FontWeights.Normal;
            if(other!=null) {
                secondaryBar.Show(used ? 100-other.Remaining : other.Remaining);
                secondaryBar.Opacity=stale ? .42 : 1;
            }
            sub.Text = leftText;
            sub.Foreground = Art.Brush(feed.Problem == null ? "#B5B9C6" : "#FFBA86");
            string accessible = title.Text + ", " + badge.Text + " " + number.Text + ", " + leftText + " " + secondaryLabel.Text + " " + right.Text;
            System.Windows.Automation.AutomationProperties.SetName(Button, accessible);
        }
        internal bool ShowsSecondary => secondaryBar.Visibility==Visibility.Visible;
    }
}
