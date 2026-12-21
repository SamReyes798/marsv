using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace MarsV
{
    // The cover has no actions. Only the normal window can display children's rewards.
    internal sealed class UsageWindow : Window
    {
        readonly TextBlock amount, label;
        string locale=Lang.Code;
        readonly Canvas page;
        readonly bool cover;
        readonly Func<Request,Reply> send;
        FlowerPanel flowers;
        Reply latest;
        int generation;
        bool submitting;
        string priorState;
        int lastSeconds = -1;

        internal UsageWindow(bool cover=false) : this(cover,null) {}

        internal UsageWindow(bool cover,Func<Request,Reply> send)
        {
            const int width=444, height=273;
            this.send=send;
            this.cover=cover;
            page=Ui.Frame(this,width,height);
            Title=Lang.Pick("MarsV · 今日使用时长","MarsV · Time today");
            page.ClipToBounds=true;
            // Frame the sailboat in the middle and let the sky blend into the reading area.
            Ui.Lake(page,-340,126,784,147,0);
            var sky=Ui.Place(page,Ui.Box(width,163,"White"),0,0);
            var fill=new LinearGradientBrush { StartPoint=new Point(.5,0), EndPoint=new Point(.5,1) };
            fill.GradientStops.Add(new GradientStop(Ui.Color("#F4FBF8").Color,0));
            fill.GradientStops.Add(new GradientStop(Ui.Color("#E3F3EE").Color,.77));
            fill.GradientStops.Add(new GradientStop(Ui.Color("#00E3F3EE").Color,1));
            sky.Background=fill;
            label=Ui.Place(page,Ui.Text(Lang.Pick("今日使用时长","Time today"),16,"#446C60",true),0,30);
            label.Width=width;
            label.TextAlignment=TextAlignment.Center;
            amount=Ui.Place(page,Ui.Text("—",48,Ui.Ink,true),12,54);
            amount.Width=width-24;
            amount.TextAlignment=TextAlignment.Center;
            Typography.SetNumeralAlignment(amount,FontNumeralAlignment.Tabular);
            if (cover)
            {
                // WindowCovers places this directly above its browser, below unrelated windows.
                ShowActivated=false;
                ShowInTaskbar=false;
                WindowStartupLocation=WindowStartupLocation.Manual;
                Background=Ui.Color("#E4F3EE");
                var picture=(Viewbox)Content;
                picture.StretchDirection=StretchDirection.DownOnly;
                picture.HorizontalAlignment=HorizontalAlignment.Center;
                picture.VerticalAlignment=VerticalAlignment.Center;
                foreach (var handle in page.Children.OfType<Border>().Where(b=>Panel.GetZIndex(b)==10))
                    handle.IsHitTestVisible=false;
            }
            else
            {
                Ui.Chrome(page,this);
                KeyDown+=delegate(object sender,KeyEventArgs e)
                {
                    if (e.Key!=Key.Escape) return;
                    if (flowers==null || !flowers.CancelConfirmation()) Close();
                    e.Handled=true;
                };
                IsVisibleChanged+=delegate { if (!IsVisible) Reset(); };
                Closing+=delegate { Reset(); };
            }
        }

        void Reset()
        {
            generation++;
            priorState=null;
            if (flowers!=null) flowers.Reset();
        }

        internal void Paint(Reply reply)
        {
            Lang.Use(reply);
            if (locale!=Lang.Code)
            {
                locale=Lang.Code;
                Title=Lang.Pick("MarsV · 今日使用时长","MarsV · Time today");
                label.Text=Lang.Pick("今日使用时长","Time today");
                lastSeconds=-1;
                Reset();
                if (!cover)
                {
                    var close=page.Children.OfType<Button>().Single();
                    close.ToolTip=Lang.Pick("关闭","Close");
                    System.Windows.Automation.AutomationProperties.SetName(close,(string)close.ToolTip);
                }
            }
            if (cover) { PaintTime(reply); return; }
            // Dashboard issues at most one status request at a time. Its previous read can
            // complete just after a successful action. Don't briefly re-enable that action.
            if (priorState!=null)
            {
                bool stale=priorState==StateOf(reply);
                priorState=null;
                if (stale) return;
            }
            if (submitting)
            {
                if (reply.Ok && latest!=null && latest.Day==reply.Day &&
                    reply.Rewards!=null && reply.Rewards.Enabled) return;
                generation++;
            }
            bool earned=IsVisible && latest!=null && latest.Ok && latest.Day==reply.Day &&
                latest.Rewards!=null && !latest.Rewards.EarnedToday && reply.Rewards!=null &&
                reply.Rewards.EarnedToday && reply.Rewards.Flowers>latest.Rewards.Flowers;
            ShowReply(reply,null,earned);
        }

        static string StateOf(Reply reply)
        {
            if (!reply.Ok || reply.Rewards==null) return null;
            var reward=reply.Rewards;
            return String.Join("|",reply.Day,reply.CanFinish,reward.Enabled,reward.Flowers,reward.FinishedToday,
                reward.Goal,reward.Minutes,reward.Deferred,reward.PendingId);
        }

        void ShowReply(Reply reply,string error,bool bloom)
        {
            PaintTime(reply);
            latest=reply;
            bool enabled=reply.Ok && reply.Rewards!=null && reply.Rewards.Enabled;
            if (enabled!=(flowers!=null))
            {
                if (enabled) flowers=Ui.Place(page,new FlowerPanel(Submit),0,FlowerPanel.Top);
                else { page.Children.Remove(flowers); flowers=null; }
                Resize(enabled ? FlowerPanel.Top+FlowerPanel.PanelHeight : 273);
            }
            if (flowers!=null) flowers.Paint(reply,submitting,error,bloom);
        }

        void Resize(int height)
        {
            Rect area=SystemParameters.WorkArea;
            double scale=Math.Min(1,Math.Min((area.Width-12)/page.Width,(area.Height-12)/height));
            double oldHeight=Height;
            page.Height=height;
            Width=Math.Round(page.Width*scale);
            Height=Math.Round(height*scale);
            if (IsVisible && Top>=area.Top && Top<area.Bottom && Left>=area.Left && Left<area.Right)
                Top=Math.Max(area.Top,Math.Min(Top+(oldHeight-Height)/2,area.Bottom-Height));
        }

        async void Submit(Request request)
        {
            if (submitting || flowers==null || !latest.Ok || request.Day!=latest.Day) return;
            int ticket=++generation;
            string before=StateOf(latest);
            bool earned=latest.Rewards.EarnedToday;
            submitting=true;
            flowers.Paint(latest,true);
            Reply result;
            try
            {
                result=await Task.Run(()=>
                {
                    if (send!=null) return send(request);
                    Reply response=Channel.Send(request);
                    if (response.Ok && request.Action=="finish") Observer.NotifyFinish();
                    return response;
                });
            }
            catch (Exception) { result=null; }
            submitting=false;
            if (ticket!=generation || flowers==null)
            {
                if (flowers!=null) flowers.Paint(latest,false);
                return;
            }
            if (result==null || !result.Ok)
            {
                string error=result==null ? null : result.Error;
                if (String.IsNullOrEmpty(error) || error.Length>27) error=Lang.Pick("没能确认结果，请稍后再试。","Please try again in a moment.");
                flowers.Paint(latest,false,Lang.Message(error));
                return;
            }
            if (result.Day!=request.Day || result.Rewards==null)
            {
                flowers.Paint(latest,false,Lang.Pick("日期已变更，请稍后再试。","It’s a new day. Please try again."));
                return;
            }
            priorState=before;
            ShowReply(result,null,!earned && result.Rewards.EarnedToday && request.Action=="finish");
        }

        void PaintTime(Reply reply)
        {
            int seconds=reply.Ok ? reply.Sites.Sum(site=>site.Seconds) : -1;
            if (lastSeconds==seconds) return;
            lastSeconds=seconds;
            if (seconds<0) { amount.Text="—"; return; }
            amount.Inlines.Clear();
            if (seconds>=3600) Unit(seconds/3600,Lang.Pick("小时","hr"));
            Unit(seconds/60%60,Lang.Pick("分","min"));
            Unit(seconds%60,Lang.Pick("秒","sec"));
        }

        void Unit(int value,string unit)
        {
            if (amount.Inlines.Count!=0) amount.Inlines.Add(new Run(" ") { FontSize=30 });
            amount.Inlines.Add(new Run(value.ToString()));
            amount.Inlines.Add(new Run(" "+unit) {
                FontSize=18, FontWeight=FontWeights.Normal, Foreground=Ui.Color("#446C60")
            });
        }
    }
}
