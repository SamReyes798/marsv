using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace MarsV
{
    internal static class FlowerArt
    {
        const string Petals="M34,19 C36,-2 64,-2 66,19 C86,9 101,33 84,49 "
            +"C102,65 87,90 66,80 C63,102 37,102 34,80 C13,90 -2,65 16,49 C-1,33 14,9 34,19 Z";

        internal static FrameworkElement Create(double size,bool filled)
        {
            var art=new Canvas { Width=100,Height=100 };
            var face=Ui.Shape(Petals,"#FFF8F4");
            art.Children.Add(face);
            if (filled)
            {
                face.Fill=Gradient("#FF836F","#F1494E","#DB384C");
                face.Stroke=Ui.Color("#DC4350");
                face.StrokeThickness=1.4;
                art.Children.Add(Ui.Shape("M41,17 Q43,11 50,11 M16,32 Q18,24 26,24","#FFD3BC",3.8));
                Ui.Place(art,new Ellipse {
                    Width=41,Height=41,Fill=Gradient("#FFF1AE","#FFDA69","#FFBD4C"),
                    Stroke=Ui.Color("#E66739"),StrokeThickness=1.3
                },29.5,29.5);
                if (size>=24)
                {
                    art.Children.Add(Ui.Shape("M42,46 V49 M58,46 V49 M45,55 Q50,61 55,55","#783F30",3.1));
                    art.Children.Add(Ui.Shape("M37,52 H40 M60,52 H63","#FF9559",3.5));
                }
            }
            else
            {
                face.Stroke=Ui.Color("#E8BFB5");
                face.StrokeThickness=3;
                face.StrokeDashArray=new DoubleCollection { 1.7,2.4 };
                face.StrokeDashCap=PenLineCap.Round;
                Ui.Place(art,new Ellipse { Width=30,Height=30,Fill=Ui.Color("#F6E5DC") },35,35);
            }
            return new Viewbox { Width=size,Height=size,Child=art,IsHitTestVisible=false };
        }

        static Brush Gradient(string top,string middle,string bottom)
        {
            var fill=new LinearGradientBrush { StartPoint=new Point(.35,0), EndPoint=new Point(.55,1) };
            fill.GradientStops.Add(new GradientStop(Ui.Color(top).Color,0));
            fill.GradientStops.Add(new GradientStop(Ui.Color(middle).Color,.57));
            fill.GradientStops.Add(new GradientStop(Ui.Color(bottom).Color,1));
            return fill;
        }

        // One short bloom, only when the service confirms a new flower.
        internal static void Bloom(FrameworkElement flower)
        {
            if (flower==null || !SystemParameters.ClientAreaAnimation) return;
            var scale=new ScaleTransform(1,1);
            var tilt=new RotateTransform();
            var transform=new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(tilt);
            flower.RenderTransformOrigin=new Point(.5,.5);
            flower.RenderTransform=transform;
            var bounce=new DoubleAnimationUsingKeyFrames { FillBehavior=FillBehavior.Stop };
            bounce.KeyFrames.Add(new LinearDoubleKeyFrame(.4,TimeSpan.Zero));
            bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1.3,TimeSpan.FromMilliseconds(300),new KeySpline(.2,.85,.35,1)));
            bounce.KeyFrames.Add(new LinearDoubleKeyFrame(.93,TimeSpan.FromMilliseconds(460)));
            bounce.KeyFrames.Add(new LinearDoubleKeyFrame(1,TimeSpan.FromMilliseconds(570)));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,bounce);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,bounce);
            tilt.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(-20,0,TimeSpan.FromMilliseconds(480)) { FillBehavior=FillBehavior.Stop });
        }
    }
}
