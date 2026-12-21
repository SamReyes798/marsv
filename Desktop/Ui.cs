using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Path = System.Windows.Shapes.Path;

namespace MarsV
{
    internal static class Ui
    {
        internal const string Ink = "#183D35", Accent = "#116F56", Muted = "#607971",
            Line = "#E0E9E5", Surface = "#F5F8F7", Danger = "#B94C37";
        internal const string Family = "Segoe UI, Microsoft YaHei UI";
        internal static object Xaml(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(stream);
        }
        internal static SolidColorBrush Color(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        internal static T Place<T>(Panel parent, T item, double x, double y) where T : FrameworkElement
        {
            Canvas.SetLeft(item,x); Canvas.SetTop(item,y);
            parent.Children.Add(item);
            return item;
        }
        internal static TextBlock Text(string label, double size, string color = Ink, bool bold = false)
        {
            return new TextBlock { Text=label, FontSize=size, Foreground=Color(color),
                FontFamily = new FontFamily(Family), FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center };
        }
        internal static StackPanel Row(params UIElement[] children)
        {
            var panel = new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
            foreach (var e in children) panel.Children.Add(e);
            return panel;
        }
        internal static Path Shape(string d, string color, double stroke = 0)
        {
            var p = new Path { Data=Geometry.Parse(d), StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round, VerticalAlignment=VerticalAlignment.Center };
            if (stroke == 0) p.Fill=Color(color);
            else { p.Stroke=Color(color); p.StrokeThickness=stroke; }
            return p;
        }
        internal static Path Icon(string name, string color = Ink, double size = 16)
        {
            var p = Text(name, size, color);
            p.FontFamily = new FontFamily("Segoe MDL2 Assets");
            var type = new Typeface(p.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
            var fmt = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, type, size, p.Foreground, 1);
            return new Path { Data=fmt.BuildGeometry(new Point()), Fill=p.Foreground,
                VerticalAlignment=VerticalAlignment.Center };
        }
        internal static Button Button(string label, Action click, string glyph=null, bool main=false, bool flat=false, bool danger=false)
        {
            string color = main ? "#FFFFFF" : danger ? Danger : flat ? "#445F57" : Accent;
            var caption = Text(label,14,color, main);
            object content = caption;
            if (glyph != null)
            {
                var icon = Icon(glyph,color);
                if (label.Length > 0) icon.Margin=new Thickness(0,0,8,0);
                content = Row(icon,caption);
            }
            var b = new Button { Content=content, Background=Color(main ? danger ? Danger : Accent : flat ? "#00FFFFFF" : "#FFFFFF"),
                BorderThickness = new Thickness(main || flat ? 0 : 1) };
            b.Click += delegate { click(); };
            AutomationProperties.SetName(b, label);
            return b;
        }
        internal static Border Box(double w, double h, string color, double round=0, bool outline=false)
        {
            return new Border { Width=w,Height=h,Background=Color(color),CornerRadius=new CornerRadius(round),
                BorderThickness=new Thickness(outline ? 1 : 0), BorderBrush=Color(Line) };
        }
        internal static Button Tool(string glyph, string hint, Action click)
        {
            var b = Button("",click,glyph,false,true);
            b.ToolTip=hint; b.Width=36; b.Height=34; b.Padding=new Thickness(0);
            AutomationProperties.SetName(b, hint);
            return b;
        }
        internal static Canvas Frame(Window win, double width, double height, bool desktop=false)
        {
            win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            win.FontFamily = new FontFamily(Family);
            win.FontSize=14;
            win.Title = Lang.Pick("MarsV  ·  网站时间管理","MarsV · Website time limits");
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = desktop ? ResizeMode.CanMinimize : ResizeMode.NoResize;
            win.Background=Color("#FFFFFF");
            win.UseLayoutRounding=true;
            double scale = Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-12)/width,(SystemParameters.WorkArea.Height-12)/height));
            win.Width=Math.Round(width*scale);
            win.Height=Math.Round(height*scale);
            var area = new Canvas { Width=width,Height=height,Background=Color(desktop?Surface:"#FFFFFF") };
            win.Content = new Viewbox { Child=area };
            WindowChrome.SetWindowChrome(win, new WindowChrome { GlassFrameThickness=new Thickness(0),
                CaptionHeight=0, CornerRadius=new CornerRadius(0), ResizeBorderThickness=new Thickness(0), UseAeroCaptionButtons=false });
            var handle = Place(area, Box(width, desktop ? 70 : 50, "#00FFFFFF"),0,0);
            handle.MouseLeftButtonDown += delegate { if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) win.DragMove(); };
            Panel.SetZIndex(handle,10);
            return area;
        }
        internal static void Chrome(Canvas area, Window w, bool min=false)
        {
            var b = Place(area,Tool("\uE8BB",Lang.Pick("关闭","Close"),w.Close),area.Width-47,10);
            Panel.SetZIndex(b,11);
            if (!min) return;
            var m = Place(area,Tool("\uE921",Lang.Pick("最小化","Minimize"),()=> w.WindowState=WindowState.Minimized),area.Width-87,10);
            Panel.SetZIndex(m,11);
        }
        internal static void Brand(Canvas area, double x, double y)
        {
            var mark = Place(area,Box(36,36,Accent,11),x,y);
            var art = new Canvas();
            mark.Child=art;
            art.Children.Add(Shape("M18,6 L28,10 V17 Q28,25 18,30 Q8,25 8,17 V10Z","#FFFFFF",2.1));
            art.Children.Add(Shape("M13,17 L17,21 23,14","#FFFFFF",2.3));
            Place(area,Text("MarsV",22,Ink,true),x+46,y+1);
        }
        internal static Viewbox Lake(Canvas area, double x, double y, double width, double height, double r=18)
        {
            var v = (Viewbox)Xaml("Landscape.xaml");
            v.Width=width; v.Height=height;
            v.Clip=new RectangleGeometry(new Rect(0,0,width,height),r,r);
            return Place(area,v,x,y);
        }
    }
}
