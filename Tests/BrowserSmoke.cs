using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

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
            var created=engine.Handle(new Request { Action="add", Name="Test", Domain="marsv.test", Minutes=1, Password=password });
            if (!created.Ok) return 2;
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
                string url="http://demo.marsv.test:"+port+"/";
                string flags="--user-data-dir=\""+profile+"\" --no-first-run --no-default-browser-check --disable-sync --disable-features=msEdgeFirstRunExperience,msEdgeFre,msEdgeStartupBoost "+
                    "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP demo.marsv.test 127.0.0.1\" "+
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
                            if(host=="demo.marsv.test")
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
            server.Stop();
            var state=engine.Handle(new Request { Action="status" });
            var site=state.Sites.Find(s=>s.Domain=="marsv.test");
            if (!site.Blocked || !File.ReadAllText(Path.Combine(root,"hosts")).Contains("demo.marsv.test"))
            {
                Console.Error.WriteLine("Browser samples did not trigger the simulated hosts block");
                return 1;
            }
            var extra=service.Dispatch(new Request{Action="bonus", Id=site.Id, Password=password, Minutes=10},1,1,ms);
            if (!extra.Ok || File.ReadAllText(Path.Combine(root,"hosts")).Length!=0) return 1;
            Console.WriteLine("PASS shared quota, simulated block and password-authorized bonus");
            return failures;
        }
    }
}
