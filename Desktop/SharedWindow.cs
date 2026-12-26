using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace MarsV
{
    internal sealed class SharedWindow : Window
    {
        readonly Canvas page;
        readonly Site group;
        readonly Func<Request,Reply> send;
        readonly TextBox name=new TextBox { MaxLength=40 };
        readonly TextBox minutes=new TextBox { MaxLength=4 };
        readonly PasswordBox password=new PasswordBox { MaxLength=128 };
        readonly TextBlock summary=Ui.Text("",14,Ui.Accent,true);
        readonly TextBlock message=Ui.Text("",13,Ui.Danger);
        readonly TextBlock access;
        readonly Button submit;
        readonly Dictionary<Site,CheckBox> choices=new Dictionary<Site,CheckBox>();
        string ticket;
        bool busy;
        internal bool EditExpired { get; private set; }
        internal Reply Result { get; private set; }

        internal SharedWindow(Reply data,Site group,string ticket,Func<Request,Reply> send)
        {
            this.group=group;
            this.send=send;
            this.ticket=ticket;
            page=Ui.Frame(this,610,662);
            Title=Lang.Pick("共享时间","Shared time");
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Ui.Chrome(page,this);
            var tile=Ui.Place(page,Ui.Box(44,44,"#E4F5EC",14),30,27);
            var link=Ui.Icon("\uE71B",Ui.Accent,22);
            link.HorizontalAlignment=HorizontalAlignment.Center;
            tile.Child=link;
            Ui.Place(page,Ui.Text(group==null ? Lang.Pick("新建共享组","New shared group") :
                Lang.Pick("编辑共享组","Edit shared group"),23,Ui.Ink,true),87,31);
            var intro=Ui.Place(page,Ui.Text(Lang.Pick("组内网站共用每日额度，退出组后恢复原单站限额。",
                "Sites share one daily limit. Their own limits return when they leave."),14,Ui.Muted),30,85);
            intro.Width=550;
            name.Text=group==null ? "" : group.Name;
            minutes.Text=group==null ? "30" : group.Minutes.ToString();
            Field(name,Lang.Pick("共享组名称","Group name"),30,350);
            Field(minutes,Lang.Pick("每日共享时长（分钟）","Daily limit (minutes)"),396,184);
            Ui.Place(page,Ui.Text(Lang.Pick("选择网站","Choose sites"),15,Ui.Ink,true),30,206);
            var note=Ui.Place(page,Ui.Text(Lang.Pick("至少 2 个，每个网站限选一组","At least 2 sites · One group per site"),13,Ui.Muted),196,208);
            note.Width=384; note.TextAlignment=TextAlignment.Right;
            var list=new StackPanel();
            var frame=Ui.Place(page,Ui.Box(550,213,"White",12,true),30,236);
            frame.Padding=new Thickness(5);
            frame.Child=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            foreach (var site in data.Sites.OrderBy(s=>s.GroupId==null ? 1 : s.GroupId==(group==null ? null : group.Id) ? 0 : 2))
                AddChoice(list,site,data.LimitFor(site));
            if (data.Sites.Count==0)
            {
                var empty=Ui.Text(Lang.Pick("请先在系统设置中添加网站。","Add sites in Settings first."),15,Ui.Muted);
                empty.Margin=new Thickness(0,85,0,0);
                empty.HorizontalAlignment=HorizontalAlignment.Center;
                list.Children.Add(empty);
            }
            var strip=Ui.Place(page,Ui.Box(550,43,"#EAF6F0",10),30,459);
            strip.Padding=new Thickness(14,0,14,0);
            strip.Child=summary;
            access=Ui.Place(page,Ui.Text(Lang.Pick("已验证家长身份，今天使用过的时间也会计入共享额度。",
                "Parent verified. Time already used today counts toward the shared limit."),13,Ui.Muted),30,524);
            access.Width=550;
            Ui.Place(page,password,235,512).Width=345;
            AutomationProperties.SetName(password,Lang.Pick("软件管理员密码","MarsV administrator password"));
            ShowAccess();
            Ui.Place(page,message,30,562);
            message.Width=550; message.TextWrapping=TextWrapping.Wrap;
            var cancel=Ui.Place(page,Ui.Button(Lang.Pick("取消","Cancel"),Close),30,598);
            cancel.Width=152; cancel.IsCancel=true;
            submit=Ui.Place(page,Ui.Button(Lang.Pick("保存共享时间","Save shared limit"),Submit,null,true),194,598);
            submit.Width=386; submit.IsDefault=true;
            minutes.TextChanged+=delegate { Refresh(); };
            Loaded+=delegate { name.Focus(); };
            Closing+=(s,e)=>{ e.Cancel=busy; password.Clear(); };
            Refresh();
        }

        void Field(TextBox field,string label,int x,int width)
        {
            Ui.Place(page,Ui.Text(label,13,Ui.Muted,true),x,119);
            Ui.Place(page,field,x,143).Width=width;
            AutomationProperties.SetName(field,label);
        }

        void ShowAccess()
        {
            if (ticket==null) access.Text=Lang.Pick("软件管理员密码","MarsV admin password");
            password.Visibility=ticket==null ? Visibility.Visible : Visibility.Collapsed;
        }

        void AddChoice(StackPanel list,Site site,Site budget)
        {
            bool selected=group!=null && group.Id==site.GroupId;
            bool available=selected || site.GroupId==null;
            var row=Ui.Box(Double.NaN,47,"White",8);
            row.Margin=new Thickness(0,1,0,1);
            var title=Ui.Text(Lang.SiteName(site),14,Ui.Ink,true);
            title.Width=156;
            var domain=Ui.Text(site.Domain,13,Ui.Muted);
            domain.Width=183;
            var detail=Ui.Text(available ? Dashboard.Time(site.Seconds) : budget.Name,13,Ui.Muted);
            detail.TextAlignment=TextAlignment.Right;
            detail.Width=119;
            var choice=new CheckBox { Content=Ui.Row(title,domain,detail),Padding=new Thickness(10,0,0,0),
                Margin=new Thickness(14,0,6,0),IsChecked=selected,IsEnabled=available,Cursor=Cursors.Hand,
                VerticalContentAlignment=VerticalAlignment.Center,ToolTip=Lang.SiteName(site)+"  "+site.Domain };
            AutomationProperties.SetName(choice,Lang.SiteName(site)+" "+site.Domain);
            row.Child=choice; list.Children.Add(row); choices.Add(site,choice);
            Action color=()=>row.Background=Ui.Color(choice.IsChecked==true ? "#EAF6F0" : "White");
            color();
            if (!available) row.Opacity=.55;
            choice.Checked+=delegate {color(); Refresh();};
            choice.Unchecked+=delegate {color(); Refresh();};
        }

        List<Site> Selected()
        {
            return choices.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToList();
        }

        void Refresh()
        {
            var sites=Selected();
            int used=sites.Sum(s=>s.Seconds),daily;
            bool valid=Int32.TryParse(minutes.Text,NumberStyles.None,CultureInfo.InvariantCulture,out daily)
                && daily>=1 && daily<=SiteRules.MaxMinutes;
            int extra=group==null ? 0 : group.Bonus*60-group.ForfeitedSeconds;
            int left=valid ? Math.Max(0,daily*60+extra-used) : 0;
            if (group==null ? sites.Any(s=>s.Finished) : group.Finished) left=0;
            summary.Text=Lang.Format("已选 {0} 个网站     ·     今日已用 {1}     ·     剩余 {2}",
                "{0} selected    ·    Used today {1}    ·    Left {2}",sites.Count,
                Dashboard.Time(used).TrimEnd(),valid ? Dashboard.Time(left).TrimEnd() : "—");
            submit.IsEnabled=sites.Count>=2;
        }

        async void Submit()
        {
            if (busy) return;
            int limit;
            if (!SiteRules.NameValid(name.Text.Trim()))
            { message.Text=Lang.Message(SharedLimits.Name); name.Focus(); return; }
            if (!Int32.TryParse(minutes.Text,NumberStyles.None,CultureInfo.InvariantCulture,out limit) ||
                limit<1 || limit>SiteRules.MaxMinutes)
            { message.Text=Lang.Message("每日时长需为 1 至 1440 分钟。"); minutes.Focus(); return; }
            if (ticket==null && password.Password.Length==0)
            { message.Text=Lang.Pick("请输入软件管理员密码。","Enter your MarsV administrator password."); password.Focus(); return; }
            var request=new Request { Action="saveGroup",Id=group==null ? null : group.Id,Name=name.Text,
                Minutes=limit,MemberIds=Selected().Select(s=>s.Id).ToArray(),Password=password.Password,EditTicket=ticket };
            password.Clear();
            busy=true; page.IsEnabled=false;
            message.Text=Lang.Pick("正在保存…","Saving…");
            Reply result;
            try { result=await Task.Run(()=>send(request)); }
            catch (Exception) { message.Text=Lang.Pick("无法保存，请重新打开设置。","Could not save. Reopen Settings."); return; }
            finally { request.Password=request.EditTicket=null; busy=false; page.IsEnabled=true; }
            if (!result.Ok)
            {
                if (result.EditExpired) { EditExpired=true; ticket=null; ShowAccess(); password.Focus(); }
                message.Text=Lang.Message(result.Error);
                return;
            }
            Result=result;
            Close();
        }
    }
}
