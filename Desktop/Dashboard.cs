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
        Canvas page;
        TextBlock state, amount, counts, date, footer;
        StackPanel rows;
        readonly Dictionary<string,SiteRow> items = new Dictionary<string,SiteRow>();
        readonly DispatcherTimer refresh = new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        Button pause, rewards, share;
        Border rewardBadge;
        TextBlock rewardCount;
        Reply snapshot;
        readonly Forms.NotifyIcon tray;
        internal UsageWindow Usage { get; private set; }
        bool fetching, closing, modal, paused, connected;
        string layout, locale;
        string editTicket;
        readonly System.Diagnostics.Stopwatch editAge=new System.Diagnostics.Stopwatch();

        internal Dashboard(bool preview=false)
        {
            Usage=new UsageWindow();
            Build();
            if (preview) return;

            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("",null,delegate { BringUp(); });
            menu.Items.Add("",null,delegate { OpenSettings(); });
            tray=new Forms.NotifyIcon { Text="MarsV", Visible=true, ContextMenuStrip=menu,
                Icon=System.Drawing.Icon.ExtractAssociatedIcon(Setup.Exe) };
            UpdateMenu();
            tray.DoubleClick += delegate { BringUp(); };
            Usage.Closing += (s,e)=> { if (!closing) { e.Cancel=true; Usage.Hide(); } };
            IsVisibleChanged += delegate { if (!IsVisible) LockEditor(); };
            Closing += (s,e)=> { if (!closing) { e.Cancel=true; Hide(); } };
            Closed += delegate { refresh.Stop(); tray.Visible=false; tray.Dispose(); };
            refresh.Tick += delegate { if (IsVisible || Usage.IsVisible || snapshot==null || !snapshot.Ok) Poll(); };
            refresh.Start();
        }

        void UpdateMenu()
        {
            if (tray==null) return;
            tray.ContextMenuStrip.Items[0].Text=Lang.Pick("今日使用时长","Time today");
            tray.ContextMenuStrip.Items[1].Text=Lang.Pick("系统设置","Settings");
        }

        void LockEditor()
        {
            var key=editTicket;
            editTicket=null;
            editAge.Reset();
            if (key!=null) Task.Run(()=>Channel.Send(new Request { Action="closeSettings", EditTicket=key }));
        }

        void Build()
        {
            locale=Lang.Code;
            rows=new StackPanel();
            layout=null;
            paused=false;
            page=Ui.Frame(this,1024,714,true);
            Title=Lang.Pick("MarsV · 系统设置","MarsV · Settings");
            Ui.Place(page,Ui.Box(1024,70,"White"),0,0);
            Ui.Place(page,Ui.Box(1024,1,Ui.Line),0,69);
            Ui.Brand(page,36,17);
            Ui.Place(page,Ui.Box(1,20,Ui.Line),173,25);
            Ui.Place(page,Ui.Text(Lang.Pick("系统设置","Settings"),15,Ui.Muted),194,24);
            var language=Ui.Place(page,Ui.Button(Lang.SwitchLabel,()=>Edit("language"),"\uE774",false,true),391,16);
            language.Width=141;
            language.ToolTip=Lang.Pick("切换显示语言","Change display language");
            Panel.SetZIndex(language,11);
            rewards=Ui.Place(page,Ui.Button(Lang.Pick("成长奖励","Rewards"),OpenRewards),546,16);
            rewards.Width=201;
            rewards.Padding=new Thickness(5,0,5,0);
            var label=Ui.Text(Lang.Pick("成长奖励","Rewards"),14,Ui.Ink,true);
            label.Margin=new Thickness(7,0,13,0);
            rewardBadge=Ui.Box(65,24,"#EAF6F0",7);
            rewardCount=Ui.Text("",12,Ui.Accent,true);
            rewardCount.HorizontalAlignment=HorizontalAlignment.Center;
            rewardBadge.Child=rewardCount;
            rewards.Content=Ui.Row(FlowerArt.Create(23,true),label,rewardBadge);
            Panel.SetZIndex(rewards,11);
            var manage=Ui.Place(page,Ui.Button(Lang.Pick("安全与退出","Security & exit"),Settings,"\uE72E",false,true),764,16);
            manage.Padding=new Thickness(8,0,8,0);
            Panel.SetZIndex(manage,11);
            Ui.Place(page,Ui.Box(1,19,Ui.Line),911,25);
            Ui.Chrome(page,this,true);
            foreach (var b in page.Children.OfType<Button>().Where(b=>b.Width==36)) Canvas.SetTop(b,18);

            Ui.Lake(page,36,93,952,178);
            Ui.Place(page,Ui.Text(Lang.Pick("今日使用时长","Time today"),15,"#356859",true),66,118);
            amount=Ui.Place(page,Ui.Text("—",43,Ui.Ink,true),64,138);
            counts=Ui.Place(page,Ui.Text(Lang.Pick("正在读取本机记录…","Loading usage…"),14,"#476B60"),66,211);
            var panel=Ui.Place(page,Ui.Box(113,31,"#F1FAF5",16),211,114);
            state=Ui.Text(Lang.Pick("连接中","Connecting"),13,Ui.Accent,true);
            var mark = Ui.Icon("\uEA18",Ui.Accent,15);
            mark.Margin=new Thickness(0,0,6,0);
            var group=Ui.Row(mark,state);
            group.HorizontalAlignment=HorizontalAlignment.Center;
            panel.Child=group;

            Ui.Place(page,Ui.Text(Lang.Pick("网站限额","Website limits"),22,Ui.Ink,true),36,302);
            date=Ui.Place(page,Ui.Text("",14,Ui.Muted),Lang.English ? 202 : 151,310);
            share=Ui.Place(page,Ui.Button(Lang.Pick("共享时间","Share time"),()=>Share(null),"\uE71B"),571,298);
            share.Width=133; share.Padding=new Thickness(5,0,5,0);
            pause=Ui.Place(page,Ui.Button(Lang.Pick("暂停保护","Pause"),()=>Edit(paused ? "resume":"pause"),"\uE769"),716,298);
            pause.Width=123; pause.Padding=new Thickness(5,0,5,0);
            var add=Ui.Place(page,Ui.Button(Lang.Pick("添加网站","Add site"),()=>Edit("add"),"\uE710",true),851,298);
            add.Width=137;
            var list=Ui.Place(page,Ui.Box(952,295,"White",15,true),36,353);
            var grid=new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height=new GridLength(43) });
            grid.RowDefinitions.Add(new RowDefinition());
            var heads=new Canvas();
            string[] headings={Lang.Pick("网站","Website"),Lang.Pick("今日已用 / 额度","Used today / Limit"),Lang.Pick("剩余时间 / 状态","Time left / Status"),Lang.Pick("管理","Actions")};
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
            UpdateMenu();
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
            var before=snapshot;
            var reply=await Task.Run(()=>Channel.Send(new Request { Action="status" }));
            fetching=false;
            // A completed settings dialog can have a newer snapshot than this pending read.
            if (!modal && !closing && before==snapshot) Paint(reply);
        }

        internal void Paint(Reply r)
        {
            if (r.Ok && r.EditTicket!=null)
            {
                editTicket=r.EditTicket;
                editAge.Restart();
                r.EditTicket=null;
            }
            Lang.Use(r);
            if (locale!=Lang.Code) Build();
            Usage.Paint(r);
            connected=r.Ok;
            share.IsEnabled=connected;
            snapshot=r;
            var progress=r.Rewards;
            rewards.IsEnabled=connected && progress!=null;
            bool pending=rewards.IsEnabled && !String.IsNullOrEmpty(progress.PendingId);
            rewardCount.Text=!rewards.IsEnabled ? Lang.Pick("暂不可用","N/A") : pending ? Lang.Pick("待审批","Pending") :
                progress.Enabled ? progress.Flowers+Lang.Pick(" 朵","") : Lang.Pick("已关闭","Off");
            rewardCount.Foreground=Ui.Color(pending ? "White" : Ui.Accent);
            rewardBadge.Background=Ui.Color(pending ? Ui.Danger : "#EAF6F0");
            System.Windows.Automation.AutomationProperties.SetName(rewards,Lang.Pick("成长奖励，","Rewards, ")+rewardCount.Text);
            if (!connected)
            {
                state.Text=Lang.Pick("服务离线","Offline");
                footer.Foreground=Ui.Color(Ui.Danger);
                footer.Text=Lang.Message(r.Error);
                return;
            }
            bool changed=paused!=(r.PauseSeconds>0);
            paused=r.PauseSeconds>0;
            state.Text=paused ? Lang.Pick("已暂停","Paused") : String.IsNullOrEmpty(r.Warning) ? Lang.Pick("保护中","Active") : Lang.Pick("请检查","Check");
            state.Foreground=Ui.Color(paused || r.Warning!=null ? Ui.Danger : Ui.Accent);
            if (changed)
            {
                string label=paused?Lang.Pick("恢复保护","Resume"):Lang.Pick("暂停保护","Pause");
                pause.Content=Ui.Text(label,14,Ui.Accent);
                System.Windows.Automation.AutomationProperties.SetName(pause,label);
            }
            date.Text=DateTime.Today.ToString(Lang.Pick("M 月 d 日  dddd","dddd, MMMM d"),System.Globalization.CultureInfo.GetCultureInfo(Lang.Code));
            int elapsed=r.Sites.Sum(s=>s.Seconds);
            amount.Inlines.Clear();
            if (elapsed>=3600) Number(elapsed/3600,Lang.Pick("小时","hr"));
            Number(elapsed/60%60,Lang.Pick("分钟","min"));
            if (elapsed<3600) Number(elapsed%60,Lang.Pick("秒","sec"));
            int finished=r.Sites.Count(s=>s.Finished);
            counts.Text=paused ? Lang.Format("将在 {0} 后自动恢复","Protection resumes in {0}",Time(r.PauseSeconds).TrimEnd()) :
                Lang.Format("管理 {0} 个网站     ·     {1} 个已达限额","Sites managed  {0}     ·     Limit reached  {1}",
                    r.Sites.Count,r.Sites.Count(s=>s.Blocked && !s.Finished)) +
                (finished>0 ? Lang.Format("     ·     {0} 个主动结束","     ·     Stopped early  {0}",finished) : "");
            footer.Text=Lang.Message(r.Warning) ?? (finished>0 ? Lang.Pick("主动结束后，点击「加时」可重新开放对应网站，已放弃的时间不返还。","Use Add time to reopen a site after stopping early. Unused time stays forfeited.") :
                Lang.Pick("每天凌晨 00:00 重置额度，多个浏览器共享同一份时间。","Limits reset at midnight. All browsers share the same daily allowance."));
            footer.Foreground=Ui.Color(r.Warning==null ? Ui.Muted : Ui.Danger);
            var displayed=r.Groups.SelectMany(g=>new[]{g}.Concat(r.Sites.Where(s=>s.GroupId==g.Id)))
                .Concat(r.Sites.Where(s=>s.GroupId==null)).ToList();
            var key=String.Join("|",displayed.Select(s=>s.Id));
            if (layout!=key)
            {
                layout=key;
                items.Clear(); rows.Children.Clear();
                foreach (var item in displayed)
                {
                    var row=new SiteRow(Edit);
                    items.Add(item.Id,row);
                    rows.Children.Add(row);
                }
                if (items.Count==0)
                {
                    var empty=Ui.Text(Lang.Pick("还没有限额。点击「添加网站」设置第一个网站。","Select Add site to set your first limit."),16,Ui.Muted);
                    empty.HorizontalAlignment=HorizontalAlignment.Center;
                    empty.Margin=new Thickness(0,100,0,0); rows.Children.Add(empty);
                }
            }
            foreach (var item in displayed)
                items[item.Id].Refresh(item,item.Id==r.ActiveId,paused,r.LimitFor(item),
                    item.Domain==null ? r.Sites.Count(s=>s.GroupId==item.Id) : 0);
        }

        void Number(int value,string unit)
        {
            amount.Inlines.Add(value.ToString());
            amount.Inlines.Add(new System.Windows.Documents.Run("  "+unit+"   ") { FontSize=17,FontWeight=FontWeights.Normal });
        }

        internal static string Time(int sec)
        {
            return (sec/60>=1 ? sec/60+Lang.Pick(" 分 "," min ") : "") + (sec%60>0 || sec==0 ? sec%60+Lang.Pick(" 秒"," sec"):"");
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
                catch (Exception) { footer.Text=Lang.Pick("已取消 Windows 授权，未卸载。","Windows approval canceled. MarsV is still installed."); }
            }
            else if (dlg.Selection!=null) Edit(dlg.Selection);
        }

        void Share(Site group)
        {
            if (modal || !connected) return;
            var key=editAge.ElapsedMilliseconds<EditorAccess.LifetimeMs ? editTicket : null;
            var dialog=new SharedWindow(snapshot,group,key,Channel.Send) { Owner=this };
            modal=true;
            try { dialog.ShowDialog(); }
            finally { modal=false; }
            if (dialog.EditExpired) LockEditor();
            if (dialog.Result!=null) Paint(dialog.Result);
            Poll();
        }

        void Edit(string action, Site site=null)
        {
            if (modal) return;
            if (action=="saveGroup") { Share(site); return; }
            string key=EditorAccess.IsEdit(action) && editAge.ElapsedMilliseconds<EditorAccess.LifetimeMs ? editTicket : null;
            var dlg = new ActionWindow(action,site,Channel.Send,key) { Owner=this };
            modal=true;
            dlg.ShowDialog();
            modal=false;
            if (dlg.EditExpired || (action=="password" && dlg.Result!=null)) LockEditor();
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
        readonly Border bar, logo, track;
        readonly Button more, pencil, remove;
        readonly TextBlock membership;
        Site current;
        internal SiteRow(Action<string,Site> edit)
        {
            Height=83;
            logo=Ui.Place(this,Ui.Box(42,42,"#EAF1F1",12),24,20);
            title=Ui.Place(this,Ui.Text("",16,Ui.Ink,true),80,17); title.Width=202;
            domain=Ui.Place(this,Ui.Text("",13,Ui.Muted),80,42); domain.Width=202;
            used=Ui.Place(this,Ui.Text("",14),294,17);
            track=Ui.Place(this,Ui.Box(241,7,"#E9EFEC",4),294,49);
            bar=Ui.Place(this,Ui.Box(0,7,Ui.Accent,4),294,49);
            remaining=Ui.Place(this,Ui.Text("",15,Ui.Accent,true),592,29);
            reserved=Ui.Place(this,Ui.Text("",13,Ui.Muted),592,43);
            membership=Ui.Place(this,Ui.Text("",13,Ui.Accent),294,43);
            membership.Width=278;
            more=Ui.Place(this,Ui.Button(Lang.Pick("加时","Add time"),()=>edit("bonus",current),"\uE710"),743,24);
            more.Width=94; more.Height=35; more.Padding=new Thickness(3,0,3,0);
            more.ToolTip=Lang.Pick("仅今天有效，主动结束后可加时重新开放","Add time for today and reopen a site after stopping early");
            pencil=Ui.Place(this,Ui.Tool("\uE70F",Lang.Pick("编辑限额","Edit limit"),
                ()=>edit(current.Domain==null ? "saveGroup" : "edit",current)),837,24);
            remove=Ui.Place(this,Ui.Tool("\uE74D",Lang.Pick("删除网站","Remove site"),
                ()=>edit(current.Domain==null ? "removeGroup" : "delete",current)),878,24);
            Ui.Place(this,Ui.Box(950,1,"#EDF2F0"),0,82);
        }
        internal void Refresh(Site site, bool active, bool paused,Site budget,int memberCount)
        {
            bool member=site.GroupId!=null;
            if (current==null || current.Name!=site.Name || current.Domain!=site.Domain || current.GroupId!=site.GroupId)
            {
                title.Text=Lang.SiteName(site); domain.Text=site.Domain;
                title.ToolTip=title.Text; domain.ToolTip=site.Domain;
                if (memberCount>0)
                {
                    Background=Ui.Color("#EDF7F2");
                    logo.Background=Ui.Color(Ui.Accent);
                    var icon=Ui.Icon("\uE71B","White",20);
                    icon.HorizontalAlignment=HorizontalAlignment.Center;
                    logo.Child=icon;
                    pencil.ToolTip=Lang.Pick("编辑共享时间","Edit shared limit");
                    remove.ToolTip=Lang.Pick("解散共享组","Remove group");
                    System.Windows.Automation.AutomationProperties.SetName(pencil,(string)pencil.ToolTip);
                    System.Windows.Automation.AutomationProperties.SetName(remove,(string)remove.ToolTip);
                    more.ToolTip=Lang.Pick("给整组加时","Add time to the whole group");
                }
                else DrawLogo(site);
                more.Visibility=member ? Visibility.Collapsed : Visibility.Visible;
                bar.Visibility=track.Visibility=more.Visibility;
                Canvas.SetLeft(logo,member ? 39 : 24);
                Canvas.SetLeft(title,member ? 95 : 80);
                Canvas.SetLeft(domain,member ? 95 : 80);
                title.Width=domain.Width=member ? 184 : 202;
            }
            if (memberCount>0) domain.Text=Lang.Format("{0} 个网站共享","Shared by {0} sites",memberCount);
            current=site;
            int quota=budget.LimitSeconds;
            int left=Math.Max(0,quota-budget.Seconds);
            used.Width=284;
            used.Text=member ? Dashboard.Time(site.Seconds) : Dashboard.Time(site.Seconds).TrimEnd()+"  /  "+
                (quota%60==0 ? quota/60+Lang.Pick(" 分钟"," min") : Dashboard.Time(quota));
            used.ToolTip=budget.Bonus>0 ? Lang.Format("今日已增加 {0} 分钟","Added today · {0} min",budget.Bonus) : null;
            membership.Text=member ? Lang.Format("共享 · {0}","Shared · {0}",budget.Name) : "";
            membership.ToolTip=membership.Text;
            membership.Visibility=member ? Visibility.Visible : Visibility.Collapsed;
            string accent=site.Finished ? Ui.Accent : site.Blocked ? Ui.Danger : left<=300 ? "#AB651E" : Ui.Accent;
            bar.Background=Ui.Color(site.Finished ? "#35A27C" : site.Blocked?"#DD795A":left<=300?"#E5AC51":"#35A27C");
            bar.Width=241*(quota==0 ? 1 : Math.Min(1,site.Seconds/(double)quota));
            remaining.Text=paused ? Lang.Pick("已暂停","Paused") : site.Finished ? Lang.Pick("主动结束","Stopped early") :
                site.Blocked ? Lang.Pick("已达限额","Limit reached") : (active?"● ":"")+Dashboard.Time(left);
            remaining.Foreground=Ui.Color(paused ? Ui.Muted : accent);
            Canvas.SetTop(remaining,site.ReservedMinutes>0 ? 16 : 29);
            reserved.Text=site.ReservedMinutes>0 ? Lang.Format("已预存 {0} 分钟","{0} min saved",site.ReservedMinutes) : "";
            reserved.ToolTip=Lang.Pick("下一个观看日首次访问时加入当天额度","Added on the first visit on a future day");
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
