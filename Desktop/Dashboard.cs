using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MarsV
{
    internal sealed class Dashboard : Window
    {
        readonly Canvas page;
        readonly TextBlock state, amount, counts, date, footer;
        readonly StackPanel rows = new StackPanel();
        readonly Dictionary<string,SiteRow> items = new Dictionary<string,SiteRow>();
        readonly DispatcherTimer refresh = new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        readonly Button pause, rewards;
        readonly Border rewardBadge;
        readonly TextBlock rewardCount;
        Reply snapshot;
        readonly Forms.NotifyIcon tray;
        internal UsageWindow Usage { get; private set; }
        bool fetching, closing, modal, paused, connected;
        string layout;

        internal Dashboard(bool preview=false)
        {
            Usage=new UsageWindow();
            page=Ui.Frame(this,1024,714,true);
            Title="MarsV · 系统设置";
            Ui.Place(page,Ui.Box(1024,70,"White"),0,0);
            Ui.Place(page,Ui.Box(1024,1,Ui.Line),0,69);
            Ui.Brand(page,36,17);
            Ui.Place(page,Ui.Box(1,20,Ui.Line),173,25);
            Ui.Place(page,Ui.Text("系统设置",15,Ui.Muted),194,24);
            rewards=Ui.Place(page,Ui.Button("成长奖励",OpenRewards),546,16);
            rewards.Width=201;
            rewards.Padding=new Thickness(8,0,8,0);
            var label=Ui.Text("成长奖励",14,Ui.Ink,true);
            label.Margin=new Thickness(7,0,13,0);
            rewardBadge=Ui.Box(65,24,"#EAF6F0",7);
            rewardCount=Ui.Text("",12,Ui.Accent,true);
            rewardCount.HorizontalAlignment=HorizontalAlignment.Center;
            rewardBadge.Child=rewardCount;
            rewards.Content=Ui.Row(FlowerArt.Create(23,true),label,rewardBadge);
            Panel.SetZIndex(rewards,11);
            var manage=Ui.Place(page,Ui.Button("安全与退出",Settings,"\uE72E",false,true),764,16);
            Panel.SetZIndex(manage,11);
            Ui.Place(page,Ui.Box(1,19,Ui.Line),911,25);
            Ui.Chrome(page,this,true);
            foreach (var b in page.Children.OfType<Button>().Where(b=>b.Width==36)) Canvas.SetTop(b,18);

            Ui.Lake(page,36,93,952,178);
            Ui.Place(page,Ui.Text("今日使用时长",15,"#356859",true),66,118);
            amount=Ui.Place(page,Ui.Text("—",43,Ui.Ink,true),64,138);
            counts=Ui.Place(page,Ui.Text("正在读取本机记录…",14,"#476B60"),66,211);
            var panel=Ui.Place(page,Ui.Box(113,31,"#F1FAF5",16),211,114);
            state=Ui.Text("连接中",13,Ui.Accent,true);
            var mark = Ui.Icon("\uEA18",Ui.Accent,15);
            mark.Margin=new Thickness(0,0,6,0);
            var group=Ui.Row(mark,state);
            group.HorizontalAlignment=HorizontalAlignment.Center;
            panel.Child=group;

            Ui.Place(page,Ui.Text("网站限额",22,Ui.Ink,true),36,302);
            date=Ui.Place(page,Ui.Text("",14,Ui.Muted),151,310);
            pause=Ui.Place(page,Ui.Button("暂停保护",()=>Edit(paused ? "resume":"pause"),"\uE769"),716,298);
            pause.Width=123;
            var add=Ui.Place(page,Ui.Button("添加网站",()=>Edit("add"),"\uE710",true),851,298);
            add.Width=137;
            var list=Ui.Place(page,Ui.Box(952,295,"White",15,true),36,353);
            var grid=new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height=new GridLength(43) });
            grid.RowDefinitions.Add(new RowDefinition());
            var heads=new Canvas();
            string[] headings={"网站","今日已用 / 额度","剩余时间 / 状态","管理"};
            int[] xs={24,294,592,781};
            for (int i=0;i<xs.Length;i++) Ui.Place(heads,Ui.Text(headings[i],13,Ui.Muted),xs[i],14);
            Ui.Place(heads,Ui.Box(950,1,Ui.Line),0,42);
            grid.Children.Add(heads);
            var scroll=new ScrollViewer { Content=rows, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, CanContentScroll=false };
            Grid.SetRow(scroll,1); grid.Children.Add(scroll);
            list.Child=grid;
            Ui.Place(page,Ui.Icon("\uE823",Ui.Muted,15),38,670);
            footer=Ui.Place(page,Ui.Text("",13,Ui.Muted),62,668);
            footer.Width=904;
            if (preview) return;

            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("今日使用时长",null,delegate { BringUp(); });
            menu.Items.Add("系统设置",null,delegate { OpenSettings(); });
            tray=new Forms.NotifyIcon { Text="MarsV", Visible=true, ContextMenuStrip=menu,
                Icon=System.Drawing.Icon.ExtractAssociatedIcon(Setup.Exe) };
            tray.DoubleClick += delegate { BringUp(); };
            Usage.Closing += (s,e)=> { if (!closing) { e.Cancel=true; Usage.Hide(); } };
            Closing += (s,e)=> { if (!closing) { e.Cancel=true; Hide(); } };
            Closed += delegate { refresh.Stop(); tray.Visible=false; tray.Dispose(); };
            refresh.Tick += delegate { if (IsVisible || Usage.IsVisible) Poll(); };
            refresh.Start();
        }

        internal void BringUp()
        {
            if (modal || closing) return;
            if (IsVisible) Hide();
            Usage.Show();
            Usage.WindowState=WindowState.Normal;
            Usage.Activate();
            Poll();
        }

        void OpenSettings()
        {
            if (modal || closing) return;
            if (!IsVisible)
            {
                var gate=new ActionWindow("settings") { WindowStartupLocation=WindowStartupLocation.CenterScreen };
                modal=true;
                try { gate.ShowDialog(); }
                finally { modal=false; }
                if (gate.Result==null || closing) return;
                Usage.Hide();
                Paint(gate.Result);
                Show();
            }
            WindowState=WindowState.Normal;
            Activate();
        }

        internal void End()
        {
            closing=true;
            Usage.Close();
            Close();
            Application.Current.Shutdown();
        }

        async void Poll()
        {
            if (fetching || modal || closing) return;
            fetching=true;
            var reply=await Task.Run(()=>Channel.Send(new Request { Action="status" }));
            fetching=false;
            if (!modal && !closing) Paint(reply);
        }

        internal void Paint(Reply r)
        {
            Usage.Paint(r);
            connected=r.Ok;
            snapshot=r;
            var progress=r.Rewards;
            rewards.IsEnabled=connected && progress!=null;
            bool pending=rewards.IsEnabled && !String.IsNullOrEmpty(progress.PendingId);
            rewardCount.Text=!rewards.IsEnabled ? "暂不可用" : pending ? "待审批" :
                progress.Enabled ? progress.Flowers+" 朵" : "已关闭";
            rewardCount.Foreground=Ui.Color(pending ? "White" : Ui.Accent);
            rewardBadge.Background=Ui.Color(pending ? Ui.Danger : "#EAF6F0");
            System.Windows.Automation.AutomationProperties.SetName(rewards,"成长奖励，"+rewardCount.Text);
            if (!connected)
            {
                state.Text="服务离线";
                footer.Foreground=Ui.Color(Ui.Danger);
                footer.Text=r.Error;
                return;
            }
            bool changed=paused!=(r.PauseSeconds>0);
            paused=r.PauseSeconds>0;
            state.Text=paused ? "已暂停" : String.IsNullOrEmpty(r.Warning) ? "保护中" : "请检查";
            state.Foreground=Ui.Color(paused || r.Warning!=null ? Ui.Danger : Ui.Accent);
            if (changed) pause.Content=Ui.Text(paused?"恢复保护":"暂停保护",14,Ui.Accent);
            date.Text=DateTime.Today.ToString("M 月 d 日  dddd",new System.Globalization.CultureInfo("zh-CN"));
            int elapsed=r.Sites.Sum(s=>s.Seconds);
            amount.Inlines.Clear();
            if (elapsed>=3600) Number(elapsed/3600,"小时");
            Number(elapsed/60%60,"分钟");
            if (elapsed<3600) Number(elapsed%60,"秒");
            int finished=r.Sites.Count(s=>s.Finished);
            counts.Text=paused ? "将在 " + Time(r.PauseSeconds) + " 后自动恢复" :
                "管理 " + r.Sites.Count + " 个网站     ·     " + r.Sites.Count(s=>s.Blocked && !s.Finished) + " 个已达限额" +
                (finished>0 ? "     ·     "+finished+" 个主动结束" : "");
            footer.Text=r.Warning ?? (finished>0 ? "主动结束后，点击「加时」可重新开放对应网站，已放弃的时间不返还。" :
                "每天凌晨 00:00 重置额度，多个浏览器共享同一份时间。");
            footer.Foreground=Ui.Color(r.Warning==null ? Ui.Muted : Ui.Danger);
            var key=String.Join("|",r.Sites.Select(s=>s.Id));
            if (layout!=key)
            {
                layout=key;
                items.Clear(); rows.Children.Clear();
                foreach (var item in r.Sites)
                {
                    var row=new SiteRow(Edit);
                    items.Add(item.Id,row);
                    rows.Children.Add(row);
                }
                if (items.Count==0)
                {
                    var empty=Ui.Text("还没有限额。点击「添加网站」设置第一个网站。",16,Ui.Muted);
                    empty.HorizontalAlignment=HorizontalAlignment.Center;
                    empty.Margin=new Thickness(0,100,0,0); rows.Children.Add(empty);
                }
            }
            foreach (var item in r.Sites) items[item.Id].Refresh(item,item.Id==r.ActiveId, paused);
        }

        void Number(int value,string unit)
        {
            amount.Inlines.Add(value.ToString());
            amount.Inlines.Add(new System.Windows.Documents.Run("  "+unit+"   ") { FontSize=17,FontWeight=FontWeights.Normal });
        }

        internal static string Time(int sec)
        {
            return (sec/60>=1 ? sec/60+" 分 " : "") + (sec%60>0 || sec==0 ? sec%60+" 秒":"");
        }

        void OpenRewards()
        {
            if (modal || !connected || snapshot.Rewards==null) return;
            var window=new RewardWindow(snapshot) { Owner=this };
            modal=true;
            try { window.ShowDialog(); }
            finally { modal=false; }
            if (window.Result!=null) Paint(window.Result);
            Poll();
        }

        void Settings()
        {
            if (modal) return;
            var dlg=new SettingsWindow { Owner=this };
            modal=true;
            dlg.ShowDialog();
            modal=false;
            if (dlg.Selection=="uninstall")
            {
                try { Entry.Launch(Setup.Exe,"--remove",true); }
                catch (Exception) { footer.Text="已取消 Windows 授权，未卸载。"; }
            }
            else if (dlg.Selection!=null) Edit(dlg.Selection);
        }

        void Edit(string action, Site site=null)
        {
            if (modal) return;
            var dlg = new ActionWindow(action,site) { Owner=this };
            modal=true;
            dlg.ShowDialog();
            modal=false;
            if (dlg.Result!=null)
            {
                if (action=="exit") End();
                else Paint(dlg.Result);
            }
        }
    }

    internal sealed class SiteRow : Canvas
    {
        readonly TextBlock title, domain, used, remaining, reserved;
        readonly Border bar, logo;
        Site current;
        internal SiteRow(Action<string,Site> edit)
        {
            Height=83;
            logo=Ui.Place(this,Ui.Box(42,42,"#EAF1F1",12),24,20);
            title=Ui.Place(this,Ui.Text("",16,Ui.Ink,true),80,17); title.Width=202;
            domain=Ui.Place(this,Ui.Text("",13,Ui.Muted),80,42); domain.Width=202;
            used=Ui.Place(this,Ui.Text("",14),294,17);
            Ui.Place(this,Ui.Box(241,7,"#E9EFEC",4),294,49);
            bar=Ui.Place(this,Ui.Box(0,7,Ui.Accent,4),294,49);
            remaining=Ui.Place(this,Ui.Text("",15,Ui.Accent,true),592,29);
            reserved=Ui.Place(this,Ui.Text("",13,Ui.Muted),592,43);
            var more=Ui.Place(this,Ui.Button("加时",()=>edit("bonus",current),"\uE710"),743,24);
            more.Width=83; more.Height=35; more.Padding=new Thickness(3,0,3,0);
            more.ToolTip="仅今天有效，主动结束后可加时重新开放";
            Ui.Place(this,Ui.Tool("\uE70F","编辑限额",()=>edit("edit",current)),837,24);
            Ui.Place(this,Ui.Tool("\uE74D","删除网站",()=>edit("delete",current)),878,24);
            Ui.Place(this,Ui.Box(950,1,"#EDF2F0"),0,82);
        }
        internal void Refresh(Site site, bool active, bool paused)
        {
            if (current==null || current.Name!=site.Name || current.Domain!=site.Domain)
            {
                title.Text=site.Name; domain.Text=site.Domain;
                title.ToolTip=site.Name; domain.ToolTip=site.Domain;
                DrawLogo(site);
            }
            current=site;
            int quota=site.LimitSeconds;
            int left=Math.Max(0,quota-site.Seconds);
            used.Text=Dashboard.Time(site.Seconds).TrimEnd()+"  /  "+
                (quota%60==0 ? quota/60+" 分钟" : Dashboard.Time(quota));
            used.ToolTip=site.Bonus>0 ? "今日已增加 "+site.Bonus+" 分钟" : null;
            string accent=site.Finished ? Ui.Accent : site.Blocked ? Ui.Danger : left<=300 ? "#AB651E" : Ui.Accent;
            bar.Background=Ui.Color(site.Finished ? "#35A27C" : site.Blocked?"#DD795A":left<=300?"#E5AC51":"#35A27C");
            bar.Width=241*(quota==0 ? 1 : Math.Min(1,site.Seconds/(double)quota));
            remaining.Text=paused ? "已暂停" : site.Finished ? "主动结束" :
                site.Blocked ? "已达限额" : (active?"● ":"")+Dashboard.Time(left);
            remaining.Foreground=Ui.Color(paused ? Ui.Muted : accent);
            Canvas.SetTop(remaining,site.ReservedMinutes>0 ? 16 : 29);
            reserved.Text=site.ReservedMinutes>0 ? "已预存 "+site.ReservedMinutes+" 分钟" : "";
            reserved.ToolTip="下一个观看日首次访问时加入当天额度";
        }
        void DrawLogo(Site s)
        {
            var a=new Canvas();
            logo.Child=a;
            if (s.Domain=="bilibili.com")
            {
                logo.Background=Ui.Color("#F26A92");
                a.Children.Add(Ui.Shape("M18,14 L13,9 M24,14 L29,9 M12,14 H30 Q34,14 34,18 V28 Q34,32 30,32 H12 Q8,32 8,28 V18 Q8,14 12,14Z M16,21 V25 M26,21 V25","White",2.8));
            }
            else if (s.Domain=="youtube.com")
            {
                logo.Background=Ui.Color("#FFEEEE");
                Ui.Place(a,Ui.Box(30,21,"#EC3637",6),6,10);
                a.Children.Add(Ui.Shape("M18,15 L27,20.5 18,26 Z","White"));
            }
            else
            {
                logo.Background=Ui.Color("#DDEAEA");
                var letter=Ui.Text(System.Globalization.StringInfo.GetNextTextElement(s.Name).ToUpperInvariant(),19,Ui.Accent,true);
                letter.HorizontalAlignment=HorizontalAlignment.Center;
                logo.Child=letter;
            }
        }
    }
}
