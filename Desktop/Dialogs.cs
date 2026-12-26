using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MarsV
{
    internal sealed class ActionWindow : Window
    {
        readonly string action;
        readonly Site site;
        readonly PasswordBox password=new PasswordBox { MaxLength=128 };
        readonly PasswordBox next=new PasswordBox { MaxLength=128 };
        readonly PasswordBox repeat=new PasswordBox { MaxLength=128 };
        readonly TextBox title=new TextBox { MaxLength=40 }, domain=new TextBox();
        readonly TextBox minutes=new TextBox { MaxLength=4 };
        readonly Button ok;
        readonly TextBlock message;
        readonly Canvas page;
        readonly Func<Request,Reply> authorize;
        bool submitting;
        string ticket;
        TextBlock passwordLabel, accessHint;
        internal bool EditExpired { get; private set; }
        internal Reply Result { get; private set; }

        internal ActionWindow(string action, Site site=null) : this(action,site,Channel.Send) {}

        internal ActionWindow(string action, Site site, Func<Request,Reply> authorize, string editTicket=null)
        {
            this.authorize=authorize;
            this.action=action; this.site=site;
            string heading="", details="", submit=Lang.Pick("确认","Confirm");
            bool editor=EditorAccess.IsEdit(action);
            ticket=editor ? editTicket : null;
            bool plus=action=="pause" || action=="bonus";
            bool fatal=action=="delete" || action=="removeGroup" || action=="exit" || action=="uninstall";
            int h=action=="add" ? 541 : editor ? 583 : plus ? 458 : action=="password" ? 510 : 347;
            page=Ui.Frame(this,462,h);
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            switch(action)
            {
                case "language":
                    heading=Lang.Pick("切换到 English","Switch to 简体中文");
                    details=Lang.Pick("输入软件管理员密码，将这台电脑上的 MarsV 界面切换为英文。",
                        "Enter your MarsV administrator password to display MarsV in Simplified Chinese on this PC.");
                    submit=Lang.Pick("切换到英文","Switch language");
                    break;
                case "settings":
                    heading=Lang.Pick("系统设置","Settings");
                    details=Lang.Pick("输入软件管理员密码，查看和管理网站限额。","Enter your MarsV administrator password to manage website limits and rewards.");
                    submit=Lang.Pick("进入设置","Open settings");
                    break;
                case "add":
                    heading=Lang.Pick("添加网站","Add site");
                    submit=Lang.Pick("添加网站","Add site");
                    break;
                case "edit":
                    heading=Lang.Pick("编辑限额","Edit limit"); submit=Lang.Pick("保存更改","Save changes");
                    if (site.GroupId!=null)
                    {
                        heading=Lang.Pick("编辑网站","Edit site");
                        details=Lang.Pick("当前使用共享额度。下方单站限额仅在退出共享组后生效。",
                            "This site uses a shared limit. Its own daily limit applies only after it leaves the group.");
                        break;
                    }
                    details=site.ReservedMinutes>0 ? Lang.Format("已预存 {0} 分钟奖励，每日限额最多可设 {1} 分钟。缩短限额后，网站可能立即受限。",
                        "{0} min saved. Maximum daily limit is {1} min. Reducing it may block this site immediately.",
                        site.ReservedMinutes,SiteRules.MaxMinutes-site.ReservedMinutes) :
                        Lang.Pick("已用时间会保留。缩短限额后，网站可能立即受限。","Time already used still counts. Reducing the limit may block this site immediately.");
                    break;
                case "bonus":
                    heading=Lang.Format("给「{0}」加时","Add time for {0}",Lang.SiteName(site)); submit=Lang.Pick("确认加时","Add time");
                    if (site.Domain==null)
                    {
                        details=Lang.Pick("增加的时间由组内所有网站共用，仅今天有效。主动结束后只恢复本次增加的时间。",
                            "All sites in this group share the extra time today. After an early stop, only these extra minutes are available.");
                        break;
                    }
                    details=site.Finished ? Lang.Pick("今天已主动结束。加时会重新开放这个网站，仅开放本次增加的时间。","Viewing ended early today. This site will reopen only for the extra time you add.") :
                        Lang.Pick("加时仅今天有效，明天恢复原来的每日限额。","Extra time expires at midnight. The regular limit applies again tomorrow.");
                    break;
                case "pause":
                    heading=Lang.Pick("暂停保护","Pause protection");
                    details=Lang.Pick("暂停期间所有网站不限时，到点后自动恢复。","All sites will be unrestricted until the pause ends. Protection will resume automatically.");
                    submit=Lang.Pick("确认暂停","Pause protection");
                    break;
                case "resume":
                    heading=Lang.Pick("恢复保护","Resume protection");
                    details=Lang.Pick("立即按今天的剩余额度继续计时和限制访问。","Start tracking again and apply today’s remaining time limits immediately.");
                    submit=Lang.Pick("恢复保护","Resume protection");
                    break;
                case "password":
                    heading=Lang.Pick("更改管理员密码","Change administrator password");
                    details=Lang.Pick("密码仅用于本机，至少 8 个字符。请妥善保管。","Use at least 8 characters. This password stays on your PC. Keep it safe.");
                    submit=Lang.Pick("修改密码","Change password");
                    break;
                case "removeGroup":
                    heading=Lang.Pick("解散共享组","Remove shared group");
                    submit=Lang.Pick("确认解散","Remove group");
                    details=Lang.Format("解散「{0}」后，网站恢复原单站限额，保留今日用时。组内加时和预存奖励将清除。",
                        "Remove {0}? Sites keep today’s usage and return to their own limits. Group bonuses and saved minutes will be lost.",site.Name);
                    break;
                case "delete":
                    heading=Lang.Format("删除「{0}」","Remove {0}",Lang.SiteName(site)); submit=Lang.Pick("删除网站","Remove site");
                    details=Lang.Pick("将移除这个网站的限额和今天的用量记录。","This removes the site’s limit and today’s usage record. ")+
                        (site.ReservedMinutes>0 ? Lang.Format("已预存的 {0} 分钟奖励也会一并删除。","You’ll also lose {0} saved minutes.",site.ReservedMinutes) : "");
                    if (site.GroupId!=null)
                        details=Lang.Pick("删除网站和其用时、奖励。若组内只剩一个网站，共享组将解散，组内加时和预存奖励将清除。",
                            "Deletes this site, usage and rewards. If one site remains, the group ends and loses its bonuses and saved minutes.");
                    break;
                case "exit":
                    heading=Lang.Pick("停止保护并退出","Stop protection and exit");
                    details=Lang.Pick("所有网站将恢复访问。重新打开程序或重启电脑可恢复保护。","All sites will be accessible. Reopen MarsV or restart your PC to resume protection.");
                    submit=Lang.Pick("停止并退出","Stop and exit");
                    break;
                case "uninstall":
                    heading=Lang.Pick("卸载 MarsV","Uninstall MarsV");
                    details=Lang.Pick("将移除服务、程序、网站限额和使用记录，并撤销本程序的域名限制。","This removes MarsV, its service, limits and usage records. All sites blocked by MarsV will reopen.");
                    submit=Lang.Pick("确认卸载","Uninstall");
                    break;
                default: throw new ArgumentException(Lang.Pick("未知操作","Unknown action"));
            }
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text(heading,23,Ui.Ink,true),30,35).Width=377;
            if (details.Length>0)
            {
                var help=Ui.Place(page,Ui.Text(details,14,Ui.Muted),30,81);
                help.Width=402; help.TextWrapping=TextWrapping.Wrap;
            }
            int y=action=="add" ? 92 : 134;
            if (editor)
            {
                title.Text=site==null ? "" : Lang.SiteName(site);
                domain.Text=site==null ? "" : site.Domain;
                minutes.Text=site==null ? "30" : site.Minutes.ToString();
                Field(title,Lang.Pick("网站名称","Site name"),y);
                Field(domain,Lang.Pick("网址","Website address"),y+82);
                Field(minutes,Lang.Pick("每日限额（分钟）","Daily limit (minutes)"),y+164);
                y+=246;
            }
            else if (plus)
            {
                minutes.Text=action=="bonus"?"10":"15";
                Field(minutes,action=="bonus" ? Lang.Pick("增加时长（分钟）","Extra time (minutes)") : Lang.Pick("暂停时长（分钟）","Pause duration (minutes)"),y);
                var choices=action=="bonus" ? new[]{5,10,20,30} : new[]{15,30,60,120};
                for(int i=0;i<4;i++)
                {
                    int n=choices[i];
                    var b=Ui.Place(page,Ui.Button(n+Lang.Pick(" 分钟"," min"),()=>minutes.Text=n.ToString()),30+104*i,y+77);
                    b.Width=90; b.Height=32; b.Padding=new Thickness(4);
                }
                y+=126;
            }
            passwordLabel=Field(password, action=="password"?Lang.Pick("当前管理员密码","Current administrator password"):Lang.Pick("软件管理员密码","MarsV administrator password"),y);
            if (ticket!=null)
            {
                password.Visibility=passwordLabel.Visibility=Visibility.Collapsed;
                accessHint=Ui.Place(page,Ui.Text(Lang.Pick("已验证家长身份，5 分钟内可连续编辑网站和限额。关闭设置后需重新验证。",
                    "You can edit sites and limits for 5 minutes after signing in. Closing Settings ends access."),14,Ui.Accent),30,y+12);
                accessHint.Width=402;
                accessHint.TextWrapping=TextWrapping.Wrap;
            }
            if (action=="password")
            {
                Field(next,Lang.Pick("新密码","New password"),y+82); Field(repeat,Lang.Pick("再次输入新密码","Confirm new password"),y+164);
            }
            message=Ui.Place(page,Ui.Text("",13,Ui.Danger),30,h-113);
            message.Width=405; message.TextWrapping=TextWrapping.Wrap;
            var cancel=Ui.Place(page,Ui.Button(Lang.Pick("取消","Cancel"),Close),30,h-68);
            cancel.Width=116; cancel.IsCancel=true;
            ok=Ui.Place(page,Ui.Button(submit,Submit,null,true,false,fatal),158,h-68);
            ok.Width=274; ok.IsDefault=true;
            Loaded += delegate { if (editor) title.Focus(); else password.Focus(); };
            Closing += (o,e)=>e.Cancel=submitting;
        }

        TextBlock Field(Control field,string label,int y)
        {
            var caption=Ui.Place(page,Ui.Text(label,13,Ui.Muted,true),30,y);
            Ui.Place(page,field,30,y+23).Width=402;
            System.Windows.Automation.AutomationProperties.SetName(field,label);
            return caption;
        }

        async void Submit()
        {
            if (submitting) return;
            string host=null;
            if (EditorAccess.IsEdit(action))
            {
                host=SiteRules.WebsiteDomain(domain.Text);
                if (host==null)
                {
                    message.Text=Lang.Message(SiteRules.InvalidAddress);
                    domain.Focus();
                    return;
                }
            }
            if (ticket==null && password.Password.Length==0) { message.Text=Lang.Pick("请输入软件管理员密码。","Enter your MarsV administrator password."); password.Focus(); return; }
            int duration=0;
            if (minutes.Parent!=null && !Int32.TryParse(minutes.Text,out duration))
            { message.Text=Lang.Pick("请填写整数分钟数。","Enter a whole number of minutes."); return; }
            if (action=="edit" && site.ReservedMinutes>0 && duration>SiteRules.MaxMinutes-site.ReservedMinutes)
            {
                password.Clear();
                message.Text=Lang.Format("已有预存奖励，每日限额不能超过 {0} 分钟。","With saved rewards, the maximum daily limit is {0} min.",SiteRules.MaxMinutes-site.ReservedMinutes);
                minutes.Focus(); return;
            }
            if (action=="password" && next.Password!=repeat.Password)
            { message.Text=Lang.Pick("两次输入的新密码不一致。","The new passwords don’t match."); return; }
            var request=new Request { Action=action, Id=site==null?null:site.Id, Password=password.Password,
                NewPassword=next.Password, Name=title.Text, Domain=host, Minutes=duration, EditTicket=ticket };
            if (action=="language") request.LocaleCode=Lang.Other;
            if (action=="edit" && title.Text==Lang.SiteName(site)) request.Name=site.Name;
            password.Clear();
            message.Text=ticket==null ? Lang.Pick("正在验证…","Verifying…") : Lang.Pick("正在保存…","Saving…");
            submitting=true; page.IsEnabled=false;
            Reply result=await Task.Run(()=>authorize(request));
            request.Password=null; request.NewPassword=null; request.EditTicket=null;
            submitting=false; page.IsEnabled=true;
            if (!result.Ok)
            {
                if (ticket!=null && result.EditExpired)
                {
                    ticket=null;
                    EditExpired=true;
                    accessHint.Visibility=Visibility.Collapsed;
                    password.Visibility=passwordLabel.Visibility=Visibility.Visible;
                }
                message.Text=Lang.Message(result.Error);
                if (ticket==null) password.Focus();
                return;
            }
            Result=result;
            Close();
        }
    }

    internal sealed class SettingsWindow : Window
    {
        internal string Selection { get; private set; }
        internal SettingsWindow()
        {
            var page=Ui.Frame(this,450,365);
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text(Lang.Pick("安全与退出","Security & exit"),23,Ui.Ink,true),28,32);
            Ui.Place(page,Ui.Text(Lang.Pick("每项操作都需要输入软件管理员密码。","Each action requires your MarsV administrator password."),14,Ui.Muted),28,77);
            string[] labels={Lang.Pick("更改管理员密码","Change administrator password"),Lang.Pick("停止保护并退出","Stop protection and exit"),Lang.Pick("卸载 MarsV","Uninstall MarsV")};
            string[] icons={"\uE72E","\uE7E8","\uE74D"};
            string[] keys={"password","exit","uninstall"};
            for(int i=0;i<3;i++)
            {
                string key=keys[i];
                var b=Ui.Place(page,Ui.Button(labels[i],()=>{ Selection=key; Close(); },icons[i],false,false,i>0),28,125+60*i);
                b.Width=394; b.Height=48;
            }
            Ui.Place(page,Ui.Text("MarsV  "+typeof(SettingsWindow).Assembly.GetName().Version.ToString(3)+Lang.Pick("    ·    数据仅保存在此电脑","    ·    Data stays on this PC"),13,Ui.Muted),29,315);
        }
    }

    internal sealed class Welcome : Window
    {
        readonly PasswordBox first=new PasswordBox { MaxLength=128 }, second=new PasswordBox { MaxLength=128 };
        Canvas page;
        TextBlock error;
        bool busy;
        internal bool Done { get; private set; }

        internal Welcome()
        {
            Build();
            Loaded += delegate { first.Focus(); };
            Closing += (s,e)=>e.Cancel=busy;
        }

        void SwitchLanguage()
        {
            if (busy) return;
            page.Children.Remove(first);
            page.Children.Remove(second);
            Lang.Toggle();
            Build();
        }

        void Build()
        {
            page=Ui.Frame(this,740,580);
            var language=Ui.Place(page,Ui.Button(Lang.SwitchLabel,SwitchLanguage,"\uE774"),548,14);
            Panel.SetZIndex(language,11);
            Ui.Lake(page,0,0,740,157,0);
            Ui.Brand(page,35,28);
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text(Lang.Pick("让上网时间有个约定","Make a family plan for time online"),24,Ui.Ink,true),34,86);
            Ui.Place(page,Ui.Text(Lang.Pick("设置管理员密码","Set an administrator password"),24,Ui.Ink,true),42,185);
            Ui.Place(page,Ui.Text(Lang.Pick("每次加时、修改规则或停用保护都要输入此密码。请使用独立密码，至少 8 个字符。","Use a unique password of 8–128 characters to add time, change rules or stop protection."),14,Ui.Muted),42,228);
            Ui.Place(page,Ui.Text(Lang.Pick("软件管理员密码","MarsV administrator password"),14,Ui.Ink,true),42,280);
            Ui.Place(page,Ui.Text(Lang.Pick("再次输入密码","Confirm password"),14,Ui.Ink,true),378,280);
            Ui.Place(page,first,42,309).Width=320;
            Ui.Place(page,second,378,309).Width=320;
            System.Windows.Automation.AutomationProperties.SetName(first,Lang.Pick("软件管理员密码","MarsV administrator password"));
            System.Windows.Automation.AutomationProperties.SetName(second,Lang.Pick("再次输入密码","Confirm password"));
            Ui.Place(page,Ui.Box(656,84,"#F1F7F4",10),42,375);
            Ui.Place(page,Ui.Icon("\uE946",Ui.Accent,17),58,392);
            Ui.Place(page,Ui.Text(Lang.Pick("默认每天可使用哔哩哔哩 30 分钟，安装后可调整。","Bilibili starts at 30 minutes a day. You can change this in Settings."),14,Ui.Accent,true),85,389);
            Ui.Place(page,Ui.Text(Lang.Pick("将安装开机服务和托盘应用，按需更新系统 hosts。无需插件，不更改账户。","Installs a service and tray app. Uses the hosts file. No extensions or account changes."),14,Ui.Muted),85,419);
            error=Ui.Place(page,Ui.Text("",13,Ui.Danger),42,463);
            error.TextWrapping=TextWrapping.Wrap; error.Width=655;
            var ok=Ui.Place(page,Ui.Button(Lang.Pick("安装并开启保护","Install and start protection"),Install,null,true),491,502);
            ok.Padding=new Thickness(6,0,6,0); ok.Width=207; ok.Height=45; ok.IsDefault=true;
            Ui.Place(page,Ui.Text(Lang.Pick("密码无法在线找回，请妥善保管。","Keep your password safe. There’s no online recovery."),13,Ui.Muted),43,514);
        }

        async void Install()
        {
            if (busy) return;
            if (first.Password!=second.Password) { error.Text=Lang.Pick("两次密码不一致，请重新输入。","The passwords don’t match. Please try again."); return; }
            if (first.Password.Length<8 || String.IsNullOrWhiteSpace(first.Password))
            { error.Text=Lang.Pick("密码至少需要 8 个字符，不能全为空格。","Use at least 8 characters, including a non-space character."); return; }
            string secret=first.Password;
            first.Clear(); second.Clear();
            busy=true; page.IsEnabled=false; error.Text=Lang.Pick("正在安装本机服务…","Installing the MarsV service…");
            try { await Task.Run(()=> Setup.Install(secret,Lang.Code)); Done=true; }
            catch (Exception ex) { error.Text=Lang.Pick("安装未完成。","Setup failed. ")+Lang.Message(ex.Message); }
            finally { busy=false; page.IsEnabled=true; secret=null; }
            if (Done) Close();
        }
    }
}
