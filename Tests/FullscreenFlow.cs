using System;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading;
using System.Windows;

namespace MarsV
{
    // Opt-in, isolated expiry with a real browser. Never change system hosts or quota.
    internal static class FullscreenFlow
    {
        static bool OwnBrowser(int pid,string profile)
        {
            Guid token;
            if (!Guid.TryParseExact(profile,"N",out token)) return false;
            using (var query=new ManagementObjectSearcher(
                "SELECT CommandLine FROM Win32_Process WHERE ProcessId="+pid))
            using (var rows=query.Get())
                return rows.Cast<ManagementObject>().Any(p=>((string)p["CommandLine"]??"").Contains(profile));
        }

        internal static int Run(string folder,string profile)
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
            var password=Guid.NewGuid().ToString("N");
            Engine.Create(folder,password);
            var engine=new Engine(folder);
            const string domain="youtube.com";
            var rules=engine.Handle(new Request { Action="add", Domain=domain, Name="Video",
                Password=password, Minutes=1 });
            if (!rules.Ok) return 1;
            engine.Tick(domain,57);
            var service=new Coordinator(engine,delegate {});
            var covers=new WindowCovers();
            covers.Prepare();
            var probe=new BrowserProbe();
            var thread=new Thread(delegate() {
                int code=1;
                try
                {
                    int owner=0;
                    long expired=-1;
                    var clock=Stopwatch.StartNew();
                    string last="";
                    while (clock.ElapsedMilliseconds<24000)
                    {
                        long cycle=clock.ElapsedMilliseconds;
                        string host=probe.ReadHost(rules);
                        if (Engine.Matches(host,domain) && probe.IsPlayer && owner==0 &&
                            OwnBrowser(probe.ProcessId,profile)) owner=probe.ProcessId;
                        if (owner==0 || owner!=probe.ProcessId || !Engine.Matches(host,domain)) host="";
                        long ms=clock.ElapsedMilliseconds;
                        service.Step(ms,1);
                        rules=service.Dispatch(new Request { Action="sample", Domain=host },1,1,ms);
                        var site=rules.Sites.Single(s=>s.Domain==domain);
                        string step=site.Seconds+"s "+(host=="" ? "none" : probe.IsPlayer ? "player" : "site");
                        if (step!=last) Console.WriteLine(ms+" "+step);
                        last=step;
                        if (site.Blocked)
                        {
                            if (expired<0)
                            {
                                expired=ms;
                                Console.WriteLine("expired "+DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                            }
                            if (host!="") probe.StopPlayback(host,site,r=>service.Dispatch(r,1,1,clock.ElapsedMilliseconds));
                        }
                        covers.Schedule(app,probe.Window,probe.ProcessId,host,rules,probe.IsPlayer);
                        if (expired>=0 && ms-expired>=6500)
                        {
                            var grant=service.Dispatch(new Request { Action="bonus", Id=site.Id,
                                Password=password, Minutes=1 },1,1,ms);
                            covers.Schedule(app,probe.Window,probe.ProcessId,host,grant);
                            if (grant.Ok && !grant.Sites.Single(s=>s.Id==site.Id).Blocked &&
                                app.Dispatcher.Invoke(()=>app.Windows.Count,
                                    System.Windows.Threading.DispatcherPriority.Background)==0) code=0;
                            break;
                        }
                        Thread.Sleep((int)Math.Max(30,(site.Blocked && !probe.IsPlayer ? 200 : 95)-(clock.ElapsedMilliseconds-cycle)));
                    }
                }
                catch (Exception e) { Console.WriteLine(e.GetType().Name); }
                finally { app.Dispatcher.Invoke(()=>app.Shutdown(code)); }
            });
            thread.IsBackground=true;
            thread.Start();
            return app.Run();
        }
    }
}
