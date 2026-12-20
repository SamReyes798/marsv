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
        readonly TextBox title=new TextBox { MaxLength=40 }, domain=new TextBox { MaxLength=253 };
        readonly TextBox minutes=new TextBox { MaxLength=4 };
        readonly Button ok;
        readonly TextBlock message;
        readonly Canvas page;
        readonly Func<Request,Reply> authorize;
        bool submitting;
        internal Reply Result { get; private set; }

        internal ActionWindow(string action, Site site=null) : this(action,site,Channel.Send) {}

        internal ActionWindow(string action, Site site, Func<Request,Reply> authorize)
        {
            this.authorize=authorize;
            this.action=action; this.site=site;
            string heading="", details="", submit="确认";
            bool editor=action=="add" || action=="edit";
            bool plus=action=="pause" || action=="bonus";
            bool fatal=action=="delete" || action=="exit" || action=="uninstall";
            int h=editor ? 583 : plus ? 458 : action=="password" ? 510 : 347;
            page=Ui.Frame(this,462,h);
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            switch(action)
            {
                case "settings": heading="系统设置"; details="输入软件管理员密码，查看和管理网站限额。"; submit="进入设置"; break;
                case "add": heading="添加网站"; details="填写主域名，例如 bilibili.com。子域名共享限额。"; submit="添加网站"; break;
                case "edit":
                    heading="编辑限额"; submit="保存更改";
                    details=site.ReservedMinutes>0 ? "已预存 "+site.ReservedMinutes+" 分钟奖励，每日限额最多可设 "+
                        (SiteRules.MaxMinutes-site.ReservedMinutes)+" 分钟。缩短限额后，网站可能立即受限。" :
                        "已用时间会保留。缩短限额后，网站可能立即受限。";
                    break;
                case "bonus":
                    heading="给「"+ site.Name +"」加时"; submit="确认加时";
                    details=site.Finished ? "今天已主动结束。加时会重新开放这个网站，仅开放本次增加的时间。" :
                        "加时仅今天有效，明天恢复原来的每日限额。";
                    break;
                case "pause": heading="暂停保护"; details="暂停期间所有网站不限时，到点后自动恢复。"; submit="确认暂停"; break;
                case "resume": heading="恢复保护"; details="立即按今天的剩余额度继续计时和限制访问。"; submit="恢复保护"; break;
                case "password": heading="更改管理员密码"; details="密码仅用于本机，至少 8 个字符。请妥善保管。"; submit="修改密码"; break;
                case "delete":
                    heading="删除「"+site.Name+"」"; submit="删除网站";
                    details="将移除这个网站的限额和今天的用量记录。"+
                        (site.ReservedMinutes>0 ? "已预存的 "+site.ReservedMinutes+" 分钟奖励也会一并删除。" : "");
                    break;
                case "exit": heading="停止保护并退出"; details="所有网站将恢复访问。重新打开程序或重启电脑可恢复保护。"; submit="停止并退出"; break;
                case "uninstall": heading="卸载 MarsV"; details="将移除服务、程序、网站限额和使用记录，并撤销本程序的域名限制。"; submit="确认卸载"; break;
                default: throw new ArgumentException("未知操作");
            }
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text(heading,23,Ui.Ink,true),30,35).Width=377;
            var help=Ui.Place(page,Ui.Text(details,14,Ui.Muted),30,81);
            help.Width=402; help.TextWrapping=TextWrapping.Wrap;
            int y=134;
            if (editor)
            {
                title.Text=site==null ? "" : site.Name;
                domain.Text=site==null ? "" : site.Domain;
                minutes.Text=site==null ? "30" : site.Minutes.ToString();
                Field(title,"网站名称",y);
                Field(domain,"域名",y+82);
                Field(minutes,"每日限额（分钟）",y+164);
                y+=246;
            }
            else if (plus)
            {
                minutes.Text=action=="bonus"?"10":"15";
                Field(minutes,action=="bonus" ? "增加时长（分钟）" : "暂停时长（分钟）",y);
                var choices=action=="bonus" ? new[]{5,10,20,30} : new[]{15,30,60,120};
                for(int i=0;i<4;i++)
                {
                    int n=choices[i];
                    var b=Ui.Place(page,Ui.Button(n+" 分钟",()=>minutes.Text=n.ToString()),30+104*i,y+77);
                    b.Width=90; b.Height=32; b.Padding=new Thickness(4);
                }
                y+=126;
            }
            Field(password, action=="password"?"当前管理员密码":"软件管理员密码",y);
            if (action=="password")
            {
                Field(next,"新密码",y+82); Field(repeat,"再次输入新密码",y+164);
            }
            message=Ui.Place(page,Ui.Text("",13,Ui.Danger),30,h-113);
            message.Width=405; message.TextWrapping=TextWrapping.Wrap;
            var cancel=Ui.Place(page,Ui.Button("取消",Close),30,h-68);
            cancel.Width=116; cancel.IsCancel=true;
            ok=Ui.Place(page,Ui.Button(submit,Submit,null,true,false,fatal),158,h-68);
            ok.Width=274; ok.IsDefault=true;
            Loaded += delegate { if (editor) title.Focus(); else password.Focus(); };
            Closing += (o,e)=>e.Cancel=submitting;
        }

        void Field(Control field,string label,int y)
        {
            Ui.Place(page,Ui.Text(label,13,Ui.Muted,true),30,y);
            Ui.Place(page,field,30,y+23).Width=402;
            System.Windows.Automation.AutomationProperties.SetName(field,label);
        }

        async void Submit()
        {
            if (submitting) return;
            if (password.Password.Length==0) { message.Text="请输入软件管理员密码。"; password.Focus(); return; }
            int duration=0;
            if (minutes.Parent!=null && !Int32.TryParse(minutes.Text,out duration))
            { message.Text="请填写整数分钟数。"; return; }
            if (action=="edit" && site.ReservedMinutes>0 && duration>SiteRules.MaxMinutes-site.ReservedMinutes)
            {
                password.Clear();
                message.Text="已有预存奖励，每日限额不能超过 "+(SiteRules.MaxMinutes-site.ReservedMinutes)+" 分钟。";
                minutes.Focus(); return;
            }
            if (action=="password" && next.Password!=repeat.Password)
            { message.Text="两次输入的新密码不一致。"; return; }
            var request=new Request { Action=action, Id=site==null?null:site.Id, Password=password.Password,
                NewPassword=next.Password, Name=title.Text, Domain=domain.Text, Minutes=duration };
            password.Clear();
            message.Text="正在验证…";
            submitting=true; page.IsEnabled=false;
            Reply result=await Task.Run(()=>authorize(request));
            request.Password=null; request.NewPassword=null;
            submitting=false; page.IsEnabled=true;
            if (!result.Ok) { message.Text=result.Error; password.Focus(); return; }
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
            Ui.Place(page,Ui.Text("安全与退出",23,Ui.Ink,true),28,32);
            Ui.Place(page,Ui.Text("每项操作都需要输入软件管理员密码。",14,Ui.Muted),28,77);
            string[] labels={"更改管理员密码","停止保护并退出","卸载 MarsV"};
            string[] icons={"\uE72E","\uE7E8","\uE74D"};
            string[] keys={"password","exit","uninstall"};
            for(int i=0;i<3;i++)
            {
                string key=keys[i];
                var b=Ui.Place(page,Ui.Button(labels[i],()=>{ Selection=key; Close(); },icons[i],false,false,i>0),28,125+60*i);
                b.Width=394; b.Height=48;
            }
            Ui.Place(page,Ui.Text("MarsV  1.0    ·    数据仅保存在此电脑",13,Ui.Muted),29,315);
        }
    }

    internal sealed class Welcome : Window
    {
        readonly PasswordBox first=new PasswordBox { MaxLength=128 }, second=new PasswordBox { MaxLength=128 };
        readonly Canvas page;
        readonly TextBlock error;
        bool busy;
        internal bool Done { get; private set; }

        internal Welcome()
        {
            page=Ui.Frame(this,740,580);
            Ui.Lake(page,0,0,740,157,0);
            Ui.Brand(page,35,28);
            Ui.Chrome(page,this);
            Ui.Place(page,Ui.Text("让上网时间有个约定",24,Ui.Ink,true),34,86);
            Ui.Place(page,Ui.Text("设置管理员密码",24,Ui.Ink,true),42,185);
            Ui.Place(page,Ui.Text("每次加时、修改规则或停用保护都要输入此密码。请使用独立密码，至少 8 个字符。",14,Ui.Muted),42,228);
            Ui.Place(page,Ui.Text("软件管理员密码",14,Ui.Ink,true),42,280);
            Ui.Place(page,Ui.Text("再次输入密码",14,Ui.Ink,true),378,280);
            Ui.Place(page,first,42,309).Width=320;
            Ui.Place(page,second,378,309).Width=320;
            System.Windows.Automation.AutomationProperties.SetName(first,"软件管理员密码");
            System.Windows.Automation.AutomationProperties.SetName(second,"再次输入密码");
            Ui.Place(page,Ui.Box(656,84,"#F1F7F4",10),42,375);
            Ui.Place(page,Ui.Icon("\uE946",Ui.Accent,17),58,392);
            Ui.Place(page,Ui.Text("默认每天可使用哔哩哔哩 30 分钟，安装后可调整。",14,Ui.Accent,true),85,389);
            Ui.Place(page,Ui.Text("将安装开机服务和托盘应用，按需更新系统 hosts。无需插件，不更改账户。",14,Ui.Muted),85,419);
            error=Ui.Place(page,Ui.Text("",13,Ui.Danger),42,463);
            error.TextWrapping=TextWrapping.Wrap; error.Width=655;
            var ok=Ui.Place(page,Ui.Button("安装并开启保护",Install,null,true),491,502);
            ok.Width=207; ok.Height=45; ok.IsDefault=true;
            Ui.Place(page,Ui.Text("密码无法在线找回，请妥善保管。",13,Ui.Muted),43,514);
            Loaded += delegate { first.Focus(); };
            Closing += (s,e)=>e.Cancel=busy;
        }

        async void Install()
        {
            if (busy) return;
            if (first.Password!=second.Password) { error.Text="两次密码不一致，请重新输入。"; return; }
            if (first.Password.Length<8 || String.IsNullOrWhiteSpace(first.Password))
            { error.Text="密码至少需要 8 个字符，不能全为空格。"; return; }
            string secret=first.Password;
            first.Clear(); second.Clear();
            busy=true; page.IsEnabled=false; error.Text="正在安装本机服务…";
            try { await Task.Run(()=> Setup.Install(secret)); Done=true; }
            catch (Exception ex) { error.Text="安装未完成。"+ex.Message; }
            finally { busy=false; page.IsEnabled=true; secret=null; }
            if (Done) Close();
        }
    }
}
