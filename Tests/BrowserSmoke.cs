using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MarsV
{
    // Optional interactive smoke test. Opens only isolated profiles and checks a loopback document.
    internal static class BrowserSmoke
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w, out int pid);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);

        static Process Relaunched(string path,string profile)
        {
            string name=Path.GetFileName(path);
            if(name!="msedge.exe" && name!="chrome.exe") return null;
            using(var query=new ManagementObjectSearcher(
                "SELECT CommandLine,ProcessId FROM Win32_Process WHERE Name='"+name+"'"))
            using(var results=query.Get())
            foreach(ManagementObject row in results)
            {
                string line=row["CommandLine"] as string;
                if(line!=null && line.Contains(profile) && !line.Contains("--type=") && line.Contains("--user-data-dir"))
                    return Process.GetProcessById(Convert.ToInt32(row["ProcessId"]));
            }
            return null;
        }

        [STAThread]
        internal static int Main(string[] args)
        {
            int failures=0;
            int browsers=0;
            foreach (string path in args) if (File.Exists(path)) browsers++;
            if (browsers==0) { Console.Error.WriteLine("No supported browsers found"); return 1; }
            string root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "browser-check-"+Guid.NewGuid().ToString("N"))).FullName;
            string password=Guid.NewGuid().ToString("N");
            Engine.Create(root,password);
            var engine=new Engine(root);
            var created=engine.Handle(new Request { Action="add", Name="Test", Domain="*.marsv.test", Minutes=1, Password=password });
            if (!created.Ok) return 2;
            var second=engine.Handle(new Request { Action="add", Name="Second", Domain="second.test", Minutes=10, Password=password });
            if (!second.Ok) return 2;
            var group=engine.Handle(new Request { Action="saveGroup",Name="Shared",Minutes=1,Password=password,
                MemberIds=second.Sites.Where(s=>s.Domain!="bilibili.com").Select(s=>s.Id).ToArray() });
            if (!group.Ok) return 2;
            var rules=new SiteBlocker(Path.Combine(root,"hosts"),delegate{});
            var service=new Coordinator(engine,rules.Apply);
            engine.Tick("demo.marsv.test",60-browsers*6);
            int ms=0;
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            var port=((IPEndPoint)server.LocalEndpoint).Port;
            var thread=new Thread(()=>
            {
                try
                {
                    while (true)
                    {
                        using (var c=server.AcceptTcpClient())
                        using (var stream=c.GetStream())
                        {
                            try
                            {
                                stream.ReadTimeout=1200;
                                stream.Read(new byte[4096],0,4096);
                                var html=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: text/html\r\n\r\n<title>MarsV local check</title><h1>MarsV local test</h1>This window closes after testing.");
                                stream.Write(html,0,html.Length);
                            }
                            catch (IOException) { }
                        }
                    }
                }
                catch (SocketException) { }
                catch (InvalidOperationException) { }
            }) { IsBackground=true };
            thread.Start();
            foreach (bool privateMode in new[]{false,true})
            foreach (string path in args)
            {
                if (!File.Exists(path)) continue;
                var profile=Path.Combine(root, "profile-"+Guid.NewGuid().ToString("N"));
                var expected=privateMode ? "demo.second.test" : "demo.marsv.test";
                string url="http://"+expected+":"+port+"/";
                string flags="--user-data-dir=\""+profile+"\" --no-first-run --no-default-browser-check --disable-sync --disable-features=msEdgeFirstRunExperience,msEdgeFre,msEdgeStartupBoost "+
                    "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP "+expected+" 127.0.0.1\" "+
                    (privateMode ? (Path.GetFileName(path)=="msedge.exe" ? "--inprivate " : "--incognito ") : "")+"--new-window "+url;
                using (var original=Process.Start(new ProcessStartInfo(path,flags) { UseShellExecute=false }))
                {
                    var p=original;
                    int good=0, tries=0;
                    try
                    {
                        var probe=new BrowserProbe();
                        for(int i=0;i<24 && good<3;i++)
                        {
                            Thread.Sleep(450);
                            p.Refresh();
                            if(p.HasExited)
                            {
                                var next=Relaunched(path,profile);
                                if(next==null) continue;
                                p=next;
                            }
                            if((i==5 || i==15) && p.MainWindowHandle!=IntPtr.Zero)
                                Console.WriteLine("Activated test window = "+SetForegroundWindow(p.MainWindowHandle));
                            int pid;
                            GetWindowThreadProcessId(GetForegroundWindow(),out pid);
                            if(pid!=p.Id) continue;
                            tries++;
                            string host=probe.ReadHost();
                            if(host==expected)
                            {
                                good++;
                                ms+=1000;
                                service.Dispatch(new Request { Action="sample", Domain=host },1,1,ms);
                                service.Step(ms,1);
                            }
                        }
                        Console.WriteLine("{0} privateFlag={1} foreground={2} detected={3}",Path.GetFileName(path),privateMode,tries,good);
                        if(good<3) failures++;
                    }
                    finally
                    {
                        if(!p.HasExited) { p.CloseMainWindow(); p.WaitForExit(2500); }
                    }
                }
            }
            var state=engine.Handle(new Request { Action="status" });
            var site=state.Sites.Find(s=>s.Domain=="marsv.test");
            var other=state.Sites.Find(s=>s.Domain=="second.test");
            string contents=File.ReadAllText(Path.Combine(root,"hosts"));
            Console.WriteLine("Seconds by site {0} + {1}, shared {2}",site.Seconds,other.Seconds,state.Groups.Single().Seconds);
            if (!site.Blocked || !other.Blocked || other.Seconds!=browsers*3 ||
                state.Sites.Any(s=>s.GroupId==null && s.Blocked) || !contents.Contains("demo.marsv.test") ||
                !contents.Contains("demo.second.test"))
            {
                Console.Error.WriteLine("Browser samples did not trigger the simulated hosts block");
                return 1;
            }
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
            var covers=new WindowCovers();
            foreach (string path in args.Where(File.Exists))
            {
                try { CheckWindows(path,root,port,state,covers); }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error.GetType().Name+" "+error.Message);
                    Console.Error.WriteLine(error.StackTrace);
                    return 1;
                }
            }
            server.Stop();
            var extra=service.Dispatch(new Request{Action="bonus", Id=site.Id, Password=password, Minutes=10},1,1,ms);
            if (!extra.Ok || extra.Sites.Any(s=>s.Blocked) || extra.Groups.Single().Bonus!=10 ||
                File.ReadAllText(Path.Combine(root,"hosts")).Length!=0) return 1;
            Console.WriteLine("PASS shared quota, simulated block and password-authorized bonus");
            return failures;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Box { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out Box bounds);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr handle,int command);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr handle,int msg,IntPtr w,IntPtr l);

        static void CheckWindows(string path,string root,int port,Reply state,WindowCovers covers)
        {
            string profile=Path.Combine(root,"windows-"+Guid.NewGuid().ToString("N"));
            string flags="--user-data-dir=\""+profile+"\" --no-first-run --no-default-browser-check --disable-sync "+
                "--disable-features=msEdgeFirstRunExperience,msEdgeFre,msEdgeStartupBoost --no-proxy-server "+
                "--host-resolver-rules=\"MAP *.marsv.test 127.0.0.1, MAP demo.second.test 127.0.0.1, MAP free.marsv.test.example 127.0.0.1\" "+
                "--window-size=880,600 --new-window ";
            var windows=new System.Collections.Generic.List<IntPtr>();
            var probe=new BrowserProbe();
            int pid=0;
            try
            {
                foreach (var host in new[]{"demo.marsv.test","demo.second.test","free.marsv.test.example"})
                {
                    using (Process.Start(new ProcessStartInfo(path,flags+"http://"+host+":"+port+"/") {UseShellExecute=false})) {}
                    bool found=false;
                    for (int i=0;i<40 && !found;i++)
                    {
                        Thread.Sleep(300);
                        if (i==2 || pid==0)
                            using (var process=Relaunched(path,profile))
                            {
                                if (process==null) continue;
                                pid=process.Id;
                                if (windows.Count==0 && process.MainWindowHandle!=IntPtr.Zero)
                                    SetForegroundWindow(process.MainWindowHandle);
                            }
                        int owner;
                        IntPtr current=GetForegroundWindow();
                        GetWindowThreadProcessId(current,out owner);
                        if (pid!=owner || windows.Contains(current)) continue;
                        string actual=probe.ReadHost(state);
                        if (actual!=host || probe.ProcessId!=pid || probe.Window!=current) continue;
                        windows.Add(current);
                        covers.Update(current,pid,actual,state);
                        found=true;
                    }
                    if (!found) throw new Exception("Second-window test could not verify test browser "+Path.GetFileName(path));
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                    Thread.Sleep(180);
                    covers.Update(probe.Window,pid,host,state);
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                    foreach (var target in windows.Take(2)) CheckCover(target);
                    if (Application.Current.Windows.OfType<UsageWindow>().Count(w=>w.IsVisible)!=Math.Min(windows.Count,2))
                        throw new Exception("Wrong number of covers for test windows");
                }
                var allowed=new Reply { Ok=true,Sites=state.Sites,PauseSeconds=60 };
                covers.Update(IntPtr.Zero,0,"",allowed);
                if (Application.Current.Windows.OfType<UsageWindow>().Any(w=>w.IsVisible))
                    throw new Exception("Cover survived pause");
                Console.WriteLine("PASS {0} two limited windows, one unrelated window, centered covers and release",Path.GetFileName(path));
            }
            finally
            {
                covers.Update(IntPtr.Zero,0,"",new Reply());
                foreach (var target in windows)
                {
                    int owner;
                    if (GetWindowThreadProcessId(target,out owner)!=0 && owner==pid)
                        PostMessage(target,0x10,IntPtr.Zero,IntPtr.Zero);
                }
                using (var browser=Relaunched(path,profile))
                    if (browser!=null && !browser.HasExited) browser.CloseMainWindow();
            }
        }

        static void CheckCover(IntPtr target)
        {
            IntPtr above=GetWindow(target,3);
            var notice=Application.Current.Windows.OfType<UsageWindow>()
                .SingleOrDefault(w=>w.IsVisible && new WindowInteropHelper(w).Handle==above);
            Box box;
            if (notice==null || !GetWindowRect(target,out box))
            {
                Console.WriteLine("Test window foreground={0}, cover count={1}",GetForegroundWindow()==target,
                    Application.Current.Windows.OfType<UsageWindow>().Count(w=>w.IsVisible));
                for (int i=1;i<=24 && above!=IntPtr.Zero;i++,above=GetWindow(above,3))
                {
                    if (Application.Current.Windows.OfType<UsageWindow>().Any(w=>new WindowInteropHelper(w).Handle==above))
                        Console.WriteLine("Found cover {0} positions above test window",i);
                }
                throw new Exception("Missing browser cover");
            }
            var card=(Canvas)((Viewbox)notice.Content).Child;
            var center=card.PointToScreen(new Point(card.Width/2,card.Height/2));
            double dx=center.X-(box.Left+box.Right)/2.0, dy=center.Y-(box.Top+box.Bottom)/2.0;
            Console.WriteLine("Card offset {0:F1}, {1:F1} px",dx,dy);
            if (Math.Abs(dx)>2 || Math.Abs(dy)>2) throw new Exception("Cover is off center");
        }
    }
}
