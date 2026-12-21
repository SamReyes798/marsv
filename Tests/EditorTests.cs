using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MarsV
{
    internal static class EditorTests
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception("Editor: "+message);
        }

        internal static void Run(string directory)
        {
            foreach (string domain in new[]{"*.com","*.*.example.com","*. example.com","*.127.0.0.1",
                "https://*.example.com","video.*.com","*example.com","*.example.com/path"})
                Check(SiteRules.RuleDomain(domain)==null,"malformed wildcard");
            Check(Engine.Matches("a.b.example.com","*.Example.COM.") &&
                Engine.Matches("example.com","*.example.com") &&
                !Engine.Matches("notexample.com","*.example.com") &&
                !Engine.Matches("example.com.fake.test","*.example.com") &&
                !Engine.Matches("*.example.com","example.com") &&
                Engine.Matches("测试.中国","*.测试.中国"),"domain boundaries");
            string password=Guid.NewGuid().ToString("N");
            Engine.Create(directory,password);
            long now=0;
            var engine=new Engine(directory,()=>DateTimeOffset.Now,()=>now);
            var service=new Coordinator(engine,delegate {});
            Func<Request,Reply> send=r=>service.Dispatch(r,1,1,1000,1234);
            Func<string> open=()=>send(new Request { Action="settings",Password=password }).EditTicket;
            string key=open();
            Check(!String.IsNullOrEmpty(key) && send(new Request { Action="status" }).EditTicket==null,"ticket disclosure");
            var add=new Request { Action="add",Name="Sample",Domain="*.Example.com.",Minutes=1,EditTicket=key };
            Check(service.Dispatch(add,1,1,1000,7890).EditExpired && service.Dispatch(add,2,2,1000,1234).EditExpired,
                "ticket accepted from another process or session");
            var result=send(add);
            Check(result.Ok && result.EditTicket==null,"add without password");
            var site=result.Sites.Single(s=>s.Domain=="example.com");
            Check(!send(add).Ok,"wildcard duplicate");
            engine.Tick("a.b.example.com",44);
            engine.Tick("example.com",16);
            Check(send(new Request { Action="status" }).Sites.Single(s=>s.Id==site.Id).Blocked,"shared limit");
            var edit=new Request { Action="edit",Name="Demo",Id=site.Id,Domain="example.com",Minutes=2,EditTicket=key };
            now=299999;
            Check(send(edit).Sites.Single(s=>s.Id==site.Id).Seconds==60,"edit lost usage");
            Check(!send(new Request { Action="bonus",Minutes=5,Id=site.Id,EditTicket=key }).Ok,"bonus accepted");
            Check(!send(new Request { Action="delete",Id=site.Id,EditTicket=key }).Ok,"delete accepted");
            now=300000;
            Check(send(edit).EditExpired,"edit renewed old grant");
            edit.EditTicket=open();
            send(new Request { Action="closeSettings",EditTicket=edit.EditTicket });
            Check(send(edit).EditExpired,"closed session accepted");
            edit.EditTicket=open();
            Check(!File.ReadAllText(Path.Combine(directory,"state.json")).Contains(edit.EditTicket),"ticket persisted");
            Check(new Engine(directory).Handle(edit,1,1234).EditExpired,"grant survived restart");
            Check(send(new Request { Action="password",Password=password,NewPassword=password }).Ok &&
                send(edit).EditExpired,"password change did not revoke");
            TestDialog(send,site,open(),password,()=>now+=300000);
        }

        static void TestDialog(Func<Request,Reply> send,Site site,string key,string password,Action expire)
        {
            var window=new ActionWindow("edit",site,send,key) { Opacity=0,ShowInTaskbar=false,ShowActivated=false };
            var page=(Canvas)((Viewbox)window.Content).Child;
            var field=page.Children.OfType<PasswordBox>().Single();
            var submit=page.Children.OfType<Button>().Single(b=>b.IsDefault);
            var domain=page.Children.OfType<TextBox>().ElementAt(1);
            domain.Text="*.example.com";
            Check(field.Visibility==Visibility.Collapsed,"password shown during editing");
            expire();
            int attempt=0;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
            var watch=System.Diagnostics.Stopwatch.StartNew();
            timer.Tick+=delegate {
                if (watch.Elapsed.TotalSeconds>25) throw new TimeoutException("editor retry");
                if (!page.IsEnabled || attempt>=2) return;
                if (attempt++==1)
                {
                    Check(window.EditExpired && field.IsVisible && domain.Text=="*.example.com","expired form lost input");
                    field.Password=password;
                }
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            try { window.ShowDialog(); }
            finally { timer.Stop(); }
            Check(window.Result!=null && window.Result.EditTicket!=null && window.Result.EditTicket!=key,"no new grant");
        }
    }
}
