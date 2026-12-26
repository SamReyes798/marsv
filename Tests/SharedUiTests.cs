using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Automation;

namespace MarsV
{
    internal static class SharedUiTests
    {
        static void Check(bool pass,string reason)
        {
            if (!pass) throw new Exception("Shared editor: "+reason);
        }

        static Canvas Page(Window window) { return (Canvas)((Viewbox)window.Content).Child; }
        static CheckBox[] Choices(Window w)
        {
            var scroll=Page(w).Children.OfType<Border>().Select(b=>b.Child).OfType<ScrollViewer>().Single();
            return ((StackPanel)scroll.Content).Children.OfType<Border>().Select(b=>(CheckBox)b.Child).ToArray();
        }

        static Reply Save(SharedWindow dialog,string secret,bool expired)
        {
            dialog.Opacity=0; dialog.ShowInTaskbar=false; dialog.ShowActivated=false;
            var page=Page(dialog);
            var pass=page.Children.OfType<PasswordBox>().Single();
            var button=page.Children.OfType<Button>().Single(b=>b.IsDefault);
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(90)};
            int tries=0,ticks=0;
            timer.Tick+=delegate {
                if (++ticks>320) throw new TimeoutException("Shared settings did not save");
                if (!page.IsEnabled) return;
                if (tries==0) Check(pass.Visibility==Visibility.Collapsed,"edit ticket");
                else
                {
                    Check(expired && tries==1 && dialog.EditExpired && pass.IsVisible,"expired ticket retry");
                    pass.Password=secret;
                }
                tries++;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            try { dialog.ShowDialog(); }
            finally { timer.Stop(); }
            Check(dialog.Result!=null && dialog.Result.Ok && tries==(expired?2:1),"successful submission");
            return dialog.Result;
        }

        internal static void Run(string path)
        {
            string root=Directory.CreateDirectory(Path.Combine(path,"ui")).FullName;
            string secret=Guid.NewGuid().ToString("N");
            Engine.Create(root,secret);
            long elapsed=0;
            var engine=new Engine(root,()=>DateTimeOffset.Now,()=>elapsed);
            var hosts=Path.Combine(root,"hosts");
            var service=new Coordinator(engine,new SiteBlocker(hosts,delegate{}).Apply);
            Func<Request,Reply> send=r=>service.Dispatch(r,1,1,1000,91);
            Func<Reply> status=()=>send(new Request {Action="status"});
            var ticket=send(new Request {Action="settings",Password=secret}).EditTicket;
            foreach (var site in new[]{new[]{"抖音","douyin.com"},new[]{"YouTube","youtube.com"},new[]{"知乎","zhihu.com"}})
                Check(send(new Request {Action="add",Name=site[0],Domain=site[1],Minutes=20,EditTicket=ticket}).Ok,"fixture");
            engine.Tick("bilibili.com",720);
            engine.Tick("douyin.com",480);
            var editor=new SharedWindow(status(),null,ticket,send);
            Page(editor).Children.OfType<TextBox>().First().Text="视频娱乐";
            var checks=Choices(editor);
            var save=Page(editor).Children.OfType<Button>().Single(b=>b.IsDefault);
            checks[0].IsChecked=true;
            Check(!save.IsEnabled,"one site");
            checks[1].IsChecked=checks[2].IsChecked=true;
            Check(save.IsEnabled && Page(editor).Children.OfType<Border>().Any(b=>b.Child is TextBlock &&
                ((TextBlock)b.Child).Text.Contains("剩余 10 分")),"preview shared time");
            var output=Path.GetDirectoryName(Path.GetDirectoryName(path));
            Suite.Save(editor,output,"SharedEditor");
            var result=Save(editor,secret,false);
            var panel=new Dashboard(true);
            panel.Paint(result);
            Suite.Save(panel,output,"SharedDashboard");
            var newGroup=new SharedWindow(status(),null,ticket,send);
            Check(Choices(newGroup).Count(c=>c.IsEnabled)==1,"exclude existing group members");
            newGroup.Close();
            Lang.Toggle();
            try
            {
                var data=status();
                data.LocaleCode=Locale.English;
                data.Sites[1].Name="Douyin"; data.Sites[3].Name="Zhihu"; data.Groups[0].Name="Entertainment";
                panel.Paint(data);
                Suite.Save(panel,output,"SharedDashboard-en");
                var edit=new SharedWindow(data,data.Groups[0],ticket,send);
                Check(Choices(edit).Count(c=>c.IsChecked==true)==3,"load members");
                Suite.Save(edit,output,"SharedEditor-en");
                elapsed=EditorAccess.LifetimeMs;
                result=Save(edit,secret,true);
                Check(result.Groups.Single().Seconds==1200,"editing preserves usage");
            }
            finally { Lang.Toggle(); panel.Close(); panel.Usage.Close(); }
            engine.Tick("youtube.com",599);
            service.Dispatch(new Request {Action="sample",Domain="www.youtube.com"},1,1,1000);
            service.Step(1000,1);
            string blocked=File.ReadAllText(hosts);
            Check(new[]{"bilibili.com","douyin.com","youtube.com"}.All(blocked.Contains) &&
                !blocked.Contains("zhihu.com"),"all and only grouped sites blocked");
            var bonus=new ActionWindow("bonus",status().Groups[0],send);
            Check(Page(bonus).Children.OfType<PasswordBox>().Single().Visibility==Visibility.Visible,"password for bonus");
            bonus.Close();
            result=send(new Request {Action="bonus",Id=result.Groups[0].Id,Minutes=5,Password=secret});
            Check(result.Ok && result.Sites.All(s=>!s.Blocked) && File.ReadAllText(hosts).Length==0,"group bonus");
            Check(!send(new Request {Action="saveGroup",EditTicket=ticket}).Ok,"stale ticket");
        }
    }
}
