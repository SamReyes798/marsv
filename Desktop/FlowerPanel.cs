using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MarsV
{
    // This panel is never created in the cover shown over a blocked page.
    internal sealed class FlowerPanel : Canvas
    {
        internal const int Top=257, PanelHeight=265;
        const int Left=28, Lane=388, ActionsTop=195;
        readonly Action<Request> submit;
        Reply snapshot;
        string layout,notice;
        bool confirming,busy;

        internal FlowerPanel(Action<Request> submit)
        {
            this.submit=submit;
            Width=444;
            Height=PanelHeight;
        }

        internal bool CancelConfirmation()
        {
            if (!confirming || busy) return false;
            confirming=false;
            Draw(false);
            return true;
        }

        internal void Reset()
        {
            confirming=false;
            notice=layout=null;
            if (snapshot!=null) Draw(false);
        }

        internal void Paint(Reply value, bool sending, string error=null, bool bloom=false)
        {
            var rewards=value.Rewards;
            string key=String.Join("|",value.Day,value.CanFinish,rewards.Flowers,rewards.Goal,
                rewards.EarnedToday,rewards.FinishedToday,rewards.PendingId,rewards.Minutes,
                rewards.Deferred,value.Sites.Count,Reserved(value),value.PauseSeconds>0,Reopened(value),
                value.Sites.All(s=>s.Blocked),value.Sites.Any(s=>s.Seconds>0));
            bool changed=layout!=key;
            snapshot=value;
            if (changed || sending) { confirming=false; notice=null; }
            if (error!=null) notice=error;
            if (!changed && sending==busy && !bloom && error==null) return;
            layout=key;
            busy=sending;
            Draw(bloom);
        }

        static int Reserved(Reply state) { return state.Sites.Sum(s=>s.ReservedMinutes); }
        static bool Reopened(Reply state)
        {
            return state.Rewards.FinishedToday && state.Sites.Any(s=>!s.Blocked && !s.Finished);
        }

        static bool Eligible(Reply state)
        {
            var rewards=state.Rewards;
            return state.Ok && rewards.Enabled && state.Sites.Count!=0 && rewards.Goal>0 &&
                rewards.Minutes>0 && rewards.Flowers>=rewards.Goal && String.IsNullOrEmpty(rewards.PendingId);
        }

        void Draw(bool bloom)
        {
            Children.Clear();
            var sheet=Ui.Place(this,Ui.Box(Width,Height,"#FFFEFC"),0,0);
            sheet.CornerRadius=new CornerRadius(22,22,0,0);
            if (confirming) { Confirm(); return; }

            var rewards=snapshot.Rewards;
            bool pending=!String.IsNullOrEmpty(rewards.PendingId);
            bool ready=Eligible(snapshot);
            bool stop=snapshot.CanFinish;
            int reserved=Reserved(snapshot);
            bool ended=rewards.FinishedToday && !stop && !Reopened(snapshot);
            Ui.Place(this,Ui.Text(Lang.Pick("我的小红花","My red flowers"),19,Ui.Ink,true),Left,22);
            var count=Ui.Place(this,Ui.Text(rewards.Flowers.ToString(),22,"#CD3846",true),148,18);
            count.Width=268;
            count.TextAlignment=TextAlignment.Right;
            count.Inlines.Add(new System.Windows.Documents.Run("  /  "+rewards.Goal+Lang.Pick(" 朵","")) {
                FontSize=15,Foreground=Ui.Color(Ui.Muted),FontWeight=FontWeights.Normal
            });
            var newest=Progress(rewards.Flowers,rewards.Goal);
            if (bloom) FlowerArt.Bloom(newest);

            int needed=rewards.Goal-rewards.Flowers;
            string progress=Lang.Format("再集 {0} 朵，可申请 {1} 分钟",
                needed==1 ? "1 more flower to request {1} min" : "{0} more flowers to request {1} min",needed,rewards.Minutes);
            string headline=ended ? Lang.Pick("你做到了自己的约定！","You kept your promise!") :
                pending ? Lang.Format("已申请 {0} 分钟","You asked for {0} min",rewards.Minutes) :
                ready ? Lang.Pick("小红花集齐啦！","You reached your goal!") :
                rewards.EarnedToday ? Lang.Pick("今天收获了 1 朵小红花！","You earned a flower today!") :
                progress;
            string detail=ended && pending ? Lang.Format("已申请 {0} 分钟。","You asked for {0} min.",rewards.Minutes) :
                pending || ready ? Lang.Format("家长同意后，{0}可以多看 {1} 分钟。",
                    "If approved, you’ll get {1} extra min {0}.",rewards.Deferred ?
                    Lang.Pick("下次观看时","next time") : Lang.Pick("今天","today"),rewards.Minutes) :
                reserved>0 ? Lang.Format("已有 {0} 分钟留给下个观看日。","You have {0} min saved for next time.",reserved) :
                rewards.EarnedToday ? progress+Lang.Pick("。",".") :
                Lang.Pick("每天提前结束观看，可以得到 1 朵小红花。","Stop early to earn a flower, up to one a day.");
            if (snapshot.Sites.Count==0) { headline=Lang.Pick("小红花等你来收集","Your flowers are waiting"); detail=Lang.Pick("还没有设置观看网站。","No sites have been added yet."); }
            Center(headline,17,Ui.Ink,126,true);
            var message=Center(notice ?? detail,14,notice==null ? Ui.Muted : Ui.Danger,154);
            AutomationProperties.SetAutomationId(message,"FlowerMessage");
            if (busy)
            {
                Center(Lang.Pick("正在提交…","Sending…"),15,Ui.Accent,207,true);
                return;
            }
            if (stop)
                ActionButton("FinishToday",Lang.Pick("今天就看到这里","I’m done for today"),Left,ready ? 188 : Lane,!ready,StartFinish);
            if (ready)
                ActionButton("RequestReward",Lang.Format("申请 {0} 分钟","Request {0} min",rewards.Minutes),stop ? 228 : Left,stop ? 188 : Lane,true,Apply);
            if (!stop && !ready)
            {
                string status=pending ? Lang.Pick("正在等家长确认","Waiting for your parent") :
                    snapshot.PauseSeconds>0 ? Lang.Pick("已暂停计时","Timer paused") :
                    Reopened(snapshot) ? Lang.Pick("今天还可以继续观看","You can watch more today") :
                    rewards.FinishedToday ? Lang.Pick("今天就到这里，明天见！","All done. See you tomorrow!") :
                    snapshot.Sites.Count>0 && snapshot.Sites.All(s=>s.Blocked) ? Lang.Pick("今天的观看时间已用完","You’ve used all your time today") :
                    snapshot.Sites.Any(s=>s.Seconds>0) ? Lang.Pick("这次观看已结束","You’ve finished watching") :
                    Lang.Pick("今天还没有开始观看","You haven’t watched anything today");
                var mark=Ui.Place(this,Ui.Box(Lane,46,"#F0F7F3",11),Left,ActionsTop);
                var label=Ui.Text(status,15,"#3E7362",true);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                mark.Child=label;
            }
        }

        FrameworkElement Progress(int count,int goal)
        {
            if (goal>7)
            {
                var bloom=Ui.Place(this,FlowerArt.Create(55,count>0),Left,60);
                Ui.Place(this,Ui.Box(314,11,"#F5E5DD",6),102,82);
                Ui.Place(this,Ui.Box(314*Math.Min(1,count/(double)goal),11,"#F15B60",6),102,82);
                return bloom;
            }
            double pitch=Math.Min(78,Lane/(double)Math.Max(1,goal));
            double start=(Width-pitch*(goal-1))/2;
            double size=Math.Min(54,pitch-9);
            FrameworkElement newest=null;
            for (int i=0;i<goal;i++)
            {
                double x=start+i*pitch;
                var flower=Ui.Place(this,FlowerArt.Create(size,i<count),x-size/2,87-size/2);
                if (i<count) newest=flower;
                if (i>0 && pitch-size>20)
                    Ui.Place(this,Ui.Box(4,4,"#E4DCD4",2),x-pitch/2-2,85);
            }
            return newest;
        }

        void StartFinish()
        {
            if (busy || !snapshot.CanFinish || confirming) return;
            confirming=true;
            notice=null;
            Draw(false);
        }

        void Confirm()
        {
            bool earned=snapshot.Rewards.EarnedToday;
            Ui.Place(this,FlowerArt.Create(59,true),192.5,15);
            Center(Lang.Pick("今天就看到这里吗？","Done for today?"),21,Ui.Ink,79,true);
            Center(Lang.Pick("确认后，今天所有受管网站都会停播，也不能再打开。","All sites with limits will stop and stay closed today."),15,Ui.Ink,119);
            Center(earned ? Lang.Pick("今天已经领过小红花了，这次不会再得一朵。","You’ve already earned today’s flower.") :
                Lang.Pick("剩余时间不再保留，你会得到 1 朵小红花。","You’ll give up your remaining time and earn a flower."),14,Ui.Muted,148);
            ActionButton("CancelFinish",Lang.Pick("再想想","Let me think"),Left,144,false,()=>CancelConfirmation());
            ActionButton("ConfirmFinish",Lang.Pick("确认结束","Confirm"),184,232,true,()=>
            {
                if (busy || !confirming || !snapshot.CanFinish) return;
                submit(new Request { Action="finish", Day=snapshot.Day });
            });
        }

        void Apply()
        {
            if (busy || confirming || !Eligible(snapshot)) return;
            var rewards=snapshot.Rewards;
            submit(new Request { Action="requestReward", Day=snapshot.Day, Goal=rewards.Goal,
                Minutes=rewards.Minutes, Deferred=rewards.Deferred });
        }

        TextBlock Center(string text,double size,string color,double y,bool bold=false)
        {
            var label=Ui.Place(this,Ui.Text(text,size,color,bold),10,y);
            label.Width=Width-20;
            label.TextAlignment=TextAlignment.Center;
            return label;
        }

        void ActionButton(string id,string text,int x,int width,bool primary,Action click)
        {
            var button=Ui.Place(this,Ui.Button(text,click,null,primary),x,ActionsTop);
            if (Lang.English) button.Padding=new Thickness(6,0,6,0);
            button.Height=46;
            button.Width=width;
            ((TextBlock)button.Content).FontSize=16;
            AutomationProperties.SetAutomationId(button,id);
            // A double-click on the first step must never count as confirmation.
            if (id=="ConfirmFinish")
                button.PreviewMouseLeftButtonDown+=(sender,e)=>{ if (e.ClickCount>1) e.Handled=true; };
        }
    }
}
