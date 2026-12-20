using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace MarsV
{
    internal sealed class RewardWindow : Window
    {
        enum View { Rules, Grant, Review }
        readonly Canvas page;
        readonly int chromeCount;
        readonly Func<Request,Reply> send;
        readonly TextBox goal=new TextBox(), minutes=new TextBox();
        readonly PasswordBox password=new PasswordBox { MaxLength=128 };
        readonly TextBlock message=Ui.Text("",13,Ui.Danger);
        Reply data;
        RewardState state;
        bool busy, enabled, deferred;
        Site selected;
        bool Pending { get { return !String.IsNullOrEmpty(state.PendingId); } }
        internal Reply Result { get; private set; }

        internal RewardWindow(Reply reply) : this(reply,Channel.Send) {}

        internal RewardWindow(Reply reply,Func<Request,Reply> send)
        {
            this.send=send;
            page=Ui.Frame(this,568,588);
            Title="MarsV · 成长奖励";
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text("成长奖励",23,Ui.Ink,true),30,21);
            chromeCount=page.Children.Count;
            AutomationProperties.SetName(goal,"兑换所需小红花数量");
            AutomationProperties.SetName(minutes,"奖励时长（分钟）");
            AutomationProperties.SetName(password,"软件管理员密码");
            message.Width=508; message.TextWrapping=TextWrapping.Wrap;
            KeyDown+=(s,e)=> { if (e.Key==Key.Escape && !busy) Close(); };
            Closing+=(s,e)=> { e.Cancel=busy; password.Clear(); };
            LoadState(reply);
        }

        void LoadState(Reply reply)
        {
            data=reply;
            state=reply.Rewards ?? new RewardState();
            goal.Text=state.Goal.ToString();
            minutes.Text=state.Minutes.ToString();
            enabled=state.Enabled;
            deferred=state.Deferred;
            ShowView(Pending ? View.Review : View.Rules);
        }

        void ShowView(View view)
        {
            password.Clear();
            selected=null;
            message.Text="";
            page.Children.RemoveRange(chromeCount,page.Children.Count-chromeCount);
            Ui.Place(page,Ui.Box(508,96,"#F2F8F4",14),30,71);
            Ui.Place(page,FlowerArt.Create(55,true),49,91);
            Ui.Place(page,Ui.Text("已攒 "+state.Flowers+" 朵",21,Ui.Ink,true),119,88).Width=242;
            string today=state.FinishedToday ? "今天已主动结束观看" : state.EarnedToday ? "今天已获得一朵" : "今天还没有获得小红花";
            Ui.Place(page,Ui.Text(today,13,Ui.Muted),120,125);
            string terms=state.Goal+" 朵换 "+state.Minutes+" 分钟";
            var rule=Ui.Place(page,Ui.Text(state.Enabled ? terms : "成长奖励已关闭",16,Ui.Accent,true),312,93);
            rule.Width=204; rule.TextAlignment=TextAlignment.Right;
            var when=Ui.Place(page,Ui.Text(!state.Enabled ? "已攒的花会保留" :
                state.Deferred ? "下一个观看日使用" : "批准当天使用",13,Ui.Muted),312,125);
            when.Width=204; when.TextAlignment=TextAlignment.Right;

            Ui.Place(page,Ui.Box(508,1,Ui.Line),30,224);
            Tab("奖励规则",View.Rules,view,30);
            Tab("手动送花",View.Grant,view,203);
            Tab(Pending ? "兑换审批（1）" : "兑换审批",View.Review,view,376);
            if (view==View.Rules) Rules();
            if (view==View.Grant) Grant();
            if (view==View.Review) Review();
        }

        void Tab(string text,View view,View current,int x)
        {
            var tab=Ui.Place(page,Ui.Button(text,()=>ShowView(view),null,false,true),x,182);
            tab.Width=162;
            tab.Content=Ui.Text(text,15,view==current ? Ui.Accent :
                view==View.Review && Pending ? Ui.Danger : Ui.Muted,view==current);
            if (current==view) Ui.Place(page,Ui.Box(100,3,Ui.Accent,2),x+31,222);
        }

        void Rules()
        {
            Ui.Place(page,Ui.Text("提前结束观看，每天最多获得一朵小红花",14,Ui.Ink,true),30,249);
            Action refresh=null;
            var toggle=Ui.Place(page,Ui.Button("",()=>{ enabled=!enabled; refresh(); }),433,241);
            toggle.Width=105; toggle.Padding=new Thickness(4,0,4,0);
            Ui.Place(page,Ui.Text("每攒满",14),30,304);
            Ui.Place(page,goal,88,294).Width=84;
            Ui.Place(page,Ui.Text("朵小红花，可兑换",14),186,304);
            Ui.Place(page,minutes,312,294).Width=99;
            Ui.Place(page,Ui.Text("分钟观看时间",14),425,304);
            var later=Ui.Place(page,Ui.Button("下一个观看日",()=>{ deferred=true; refresh(); }),30,354);
            var now=Ui.Place(page,Ui.Button("批准当天",()=>{ deferred=false; refresh(); }),290,354);
            later.Width=now.Width=248;
            var tip=Ui.Place(page,Ui.Text("",13,Ui.Muted),30,404);
            refresh=delegate
            {
                var track=Ui.Box(31,18,enabled ? Ui.Accent : "#839891",9);
                var knob=Ui.Box(14,14,"White",7);
                knob.HorizontalAlignment=enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.Margin=new Thickness(2);
                track.Child=knob;
                track.Margin=new Thickness(0,0,7,0);
                toggle.Content=Ui.Row(track,Ui.Text(enabled ? "已开启" : "已关闭",14,enabled ? Ui.Accent : Ui.Muted,true));
                AutomationProperties.SetName(toggle,enabled ? "关闭成长奖励" : "开启成长奖励");
                Choice(later,"下一个观看日",deferred);
                Choice(now,"批准当天",!deferred);
                tip.Text=deferred ? "从次日起，第一次访问获批网站时加时。不看就留到下次。" :
                    "批准后立即加时，今天有效。已主动结束的网站也会重新开放。";
            };
            refresh();
            if (Pending)
                Ui.Place(page,Ui.Text("修改规则会取消待审批的申请，已攒的小红花全部保留。",13,Ui.Danger),30,429);
            Authorize("保存规则","rewardSettings");
        }

        static void Choice(Button b,string label,bool active)
        {
            b.Background=Ui.Color(active ? "#E5F5EC" : "White");
            b.BorderBrush=Ui.Color(active ? Ui.Accent : Ui.Line);
            b.Content=Ui.Text(label,14,active ? Ui.Accent : Ui.Muted,active);
            AutomationProperties.SetName(b,label+(active ? "，已选中" : ""));
        }

        void Grant()
        {
            Ui.Place(page,FlowerArt.Create(63,true),252,265);
            string title=!state.Enabled ? "请先开启成长奖励" : state.EarnedToday ?
                "今天已经获得一朵小红花了" : "今天送给孩子一朵小红花";
            Center(title,18,Ui.Ink,342);
            Center("主动结束观看和家长送花合计每天最多一朵。",14,Ui.Muted,382);
            if (state.Enabled && !state.EarnedToday) Authorize("奖励一朵","grantFlower");
        }

        void Center(string text,int size,string color,int y)
        {
            var label=Ui.Place(page,Ui.Text(text,size,color,size>14),30,y);
            label.Width=508; label.TextAlignment=TextAlignment.Center;
        }

        void Review()
        {
            if (!Pending)
            {
                Ui.Place(page,FlowerArt.Create(63,false),252,265);
                Center("暂无兑换申请",18,Ui.Ink,342);
                Center(state.Enabled ? "孩子集齐小红花后，可以在「今日使用时长」里申请兑换。" :
                    "开启成长奖励后，孩子可以攒花申请兑换。",14,Ui.Muted,382);
                return;
            }
            Ui.Place(page,Ui.Text("选择加时的网站",15,Ui.Ink,true),30,245);
            Ui.Place(page,Ui.Text("批准后扣除 "+state.Goal+" 朵，暂不批准则全部保留。",13,Ui.Muted),198,247);
            var list=new StackPanel();
            var holder=Ui.Place(page,Ui.Box(508,118,Ui.Surface,10,true),30,278);
            holder.Padding=new Thickness(8,5,6,5);
            holder.Child=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            foreach (var site in data.Sites)
            {
                var label=Ui.Text(site.Name,14,Ui.Ink,true);
                label.Width=178;
                var host=Ui.Text(site.Domain,13,Ui.Muted);
                host.Width=234;
                var choice=new RadioButton { Content=Ui.Row(label,host), Padding=new Thickness(8,0,0,0),
                    Margin=new Thickness(8,0,0,0),Height=35,VerticalContentAlignment=VerticalAlignment.Center,
                    Cursor=Cursors.Hand, ToolTip=site.Name+"   "+site.Domain };
                AutomationProperties.SetName(choice,site.Name+" "+site.Domain);
                choice.Checked+=delegate { selected=site; };
                list.Children.Add(choice);
                choice.IsChecked=data.Sites.Count==1;
            }
            string timing=state.Deferred ? "预存 "+state.Minutes+" 分钟。从明天起，首次访问所选网站时自动加时。" :
                "今天立即增加 "+state.Minutes+" 分钟。已主动结束的网站也会重新开放。";
            Ui.Place(page,Ui.Text(timing,13,Ui.Accent),30,414);
            Authorize("批准兑换","approveReward");
        }

        void Authorize(string label,string action)
        {
            bool review=action=="approveReward";
            Ui.Place(page,Ui.Box(508,1,Ui.Line),30,460);
            Ui.Place(page,Ui.Text("软件管理员密码",13,Ui.Muted,true),30,476);
            Ui.Place(page,password,30,499).Width=review ? 249 : 335;
            if (review)
                Ui.Place(page,Ui.Button("暂不批准",()=>Submit("declineReward")),291,501).Width=114;
            var ok=Ui.Place(page,Ui.Button(label,()=>Submit(action),null,true),review ? 417 : 377,501);
            ok.Width=review ? 121 : 161;
            ok.IsDefault=!review;
            Ui.Place(page,message,30,547);
        }

        void Notice(string text,bool error=true)
        {
            message.Foreground=Ui.Color(error ? Ui.Danger : Ui.Accent);
            message.Text=text;
        }

        async void Submit(string action)
        {
            if (busy) return;
            var request=new Request { Action=action, Day=data.Day, PendingId=state.PendingId };
            if (action=="rewardSettings")
            {
                int count,duration;
                if (!Int32.TryParse(goal.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out count) ||
                    count<1 || count>365)
                { password.Clear(); Notice("小红花数量需是 1 至 365 之间的整数。"); goal.Focus(); return; }
                if (!Int32.TryParse(minutes.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out duration) ||
                    duration<1 || duration>SiteRules.MaxMinutes)
                { password.Clear(); Notice("奖励分钟数需是 1 至 1440 之间的整数。"); minutes.Focus(); return; }
                request.Goal=count; request.Minutes=duration; request.Enabled=enabled; request.Deferred=deferred;
            }
            if (action=="approveReward")
            {
                if (selected==null) { password.Clear(); Notice("请先选择要加时的网站。"); return; }
                request.Id=selected.Id;
            }
            if (password.Password.Length==0) { Notice("请输入软件管理员密码。"); password.Focus(); return; }
            request.Password=password.Password;
            password.Clear();
            busy=true; page.IsEnabled=false;
            Notice("正在验证…",false);
            Reply reply;
            try { reply=await Task.Run(()=>send(request)); }
            catch (Exception) { Notice("未收到服务回复，请关闭窗口并核对最新记录。"); return; }
            finally { request.Password=null; page.IsEnabled=true; busy=false; }
            if (reply==null || !reply.Ok || reply.Rewards==null)
            {
                Notice(reply==null || String.IsNullOrEmpty(reply.Error) ? "请关闭窗口并核对最新记录。" : reply.Error);
                password.Focus();
                return;
            }
            Result=reply;
            string done=action=="rewardSettings" ? "奖励规则已保存。" : action=="grantFlower" ? "已送出一朵小红花。" :
                action=="declineReward" ? "本次暂不批准，小红花已全部保留。" :
                state.Deferred ? "已批准兑换，奖励时间已预存。" : "已批准兑换，今天的时间已增加。";
            LoadState(reply);
            Notice(done,false);
        }
    }
}
