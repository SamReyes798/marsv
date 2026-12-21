using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MarsV
{
    internal static class AddressTests
    {
        static void Check(bool ok,string step)
        {
            if (!ok) throw new InvalidOperationException("Website address test: "+step);
        }

        internal static void Run(string folder)
        {
            foreach (string input in new[] { "example.org", "www.example.org", "http://example.org",
                "htttp://WWW.EXAMPLE.ORG", " https://www.Example.org.:443/watch?q=1#top ",
                "//www.example.org/video", "example.org:8080", "example.org?from=home",
                "*.example.org", "https://*.example.org/", "www.example.org#news" })
                Check(SiteRules.WebsiteDomain(input)=="example.org","equivalent addresses");
            Check(SiteRules.WebsiteDomain("https://live.example.org/watch")=="live.example.org",
                "expanded a specific subdomain");
            Check(SiteRules.WebsiteDomain("https://www.例子.测试/视频")=="xn--fsqu00a.xn--0zwm56d","IDN");
            Check(SiteRules.WebsiteDomain("www.com")=="www.com","stripped a domain label");
            foreach (string input in new[] {null, "", " ", "https://", "https:///example.org", "http:example.org",
                "ftp://example.org", "bad name.org", "example..org", "example.org:99999", "example.org:0",
                "example.org:abc", "example.org:", "example.org@other.test", "example.org\\@other.test",
                "a.*.org", "127.0.0.1", "example.org/\r\ntest", "https://@example.org", "example.org%20" })
                Check(SiteRules.WebsiteDomain(input)==null,"accepted malformed input");

            string password=Guid.NewGuid().ToString("N");
            Engine.Create(folder,password);
            var engine=new Engine(folder);
            Func<Request,Reply> send=r=>engine.Handle(r,1,1234);
            var ticket=send(new Request { Action="settings",Password=password }).EditTicket;
            Check(!String.IsNullOrEmpty(ticket),"no editor grant");
            var added=SaveDialog(null,ticket,send,"HTTPS://WWW.Example.org:443/private-path?"+new string('x',9000));
            var site=added.Sites.Single(s=>s.Domain=="example.org");
            Check(site.Name=="example.org","blank display name");
            Check(!send(new Request { Action="add",Name="duplicate",Domain="http://www.example.org",
                Minutes=10,EditTicket=ticket }).Ok,"duplicate escaped detection");
            engine.Tick("www.example.org",7);
            engine.Tick("example.org",6);
            Lang.Toggle();
            try { SaveDialog(site,ticket,send,"htttp://example.org/private-path#fragment"); }
            finally { Lang.Toggle(); }
            var saved=new Engine(folder).Handle(new Request { Action="status" }).Sites.Single(s=>s.Id==site.Id);
            Check(saved.Domain=="example.org" && saved.Name=="Custom" && saved.Seconds==13,"round trip");
            Check(!File.ReadAllText(Path.Combine(folder,"state.json")).Contains("private-path"),"stored URL path");
        }

        static Reply SaveDialog(Site site,string ticket,Func<Request,Reply> send,string address)
        {
            int calls=0;
            string received=null;
            var dlg=new ActionWindow(site==null?"add":"edit",site,r=>{
                calls++;
                received=r.Domain;
                return send(r);
            },ticket) { ShowInTaskbar=false, ShowActivated=false, Opacity=0 };
            var page=(Canvas)((Viewbox)dlg.Content).Child;
            var fields=page.Children.OfType<TextBox>().ToArray();
            var save=page.Children.OfType<Button>().Single(b=>b.IsDefault);
            var timeout=new DispatcherTimer { Interval=TimeSpan.FromSeconds(15) };
            timeout.Tick+=delegate { throw new TimeoutException("Website form"); };
            dlg.Loaded+=delegate {
                if (site!=null) fields[0].Text="Custom";
                fields[1].Text="invalid..example";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(calls==0 && page.Children.OfType<TextBlock>().Any(t=>t.Text==Lang.Message(SiteRules.InvalidAddress)),
                    "address validation must be local");
                fields[1].Text=address;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timeout.Start();
            try { dlg.ShowDialog(); }
            finally { timeout.Stop(); }
            Check(calls==1 && received=="example.org" && dlg.Result!=null,"sent more than a domain");
            return dlg.Result;
        }
    }
}
