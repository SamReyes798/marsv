using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MarsV
{
    // Interactive mode is opt-in. Both modes use their own verifier, rule file,
    // and hosts file. No authorization or status calls go to the installed service.
    internal sealed class RewardFlow
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        readonly string secret=Guid.NewGuid().ToString("N");
        readonly Coordinator service;
        readonly string profile;
        readonly Engine engine;
        PlaybackStop.Viewer player;
        PictureTracker.Source picture;
        readonly string hosts;

        RewardFlow(string path,string profile)
        {
            this.profile=profile;
            Engine.Create(path,secret,Lang.Code);
            engine=new Engine(path);
            hosts=Path.Combine(path,"hosts");
            service=new Coordinator(engine,new SiteBlocker(hosts,delegate{}).Apply);
        }

        internal static void Run(string path,string profile)
        {
            var flow=new RewardFlow(path,profile);
            Exception failure=null;
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async delegate {
                try { await flow.Exercise(); }
                catch (Exception ex) { failure=ex; }
                finally { frame.Continue=false; }
            }));
            Dispatcher.PushFrame(frame);
            if (failure!=null) throw new Exception("Reward UI test failed",failure);
        }

        static void Ensure(bool pass,string step)
        {
            if (!pass) throw new InvalidOperationException("Reward flow: "+step);
        }

        Reply Send(Request request) { return service.Dispatch(request,1,1,1000); }
        Reply Status() { return Send(new Request { Action="status" }); }
        static Canvas Root(Window window) { return (Canvas)((Viewbox)window.Content).Child; }

        static Button Find(Window window,string name)
        {
            var children=Root(window).Children;
            var buttons=children.OfType<Button>().Concat(children.OfType<FlowerPanel>()
                .SelectMany(p=>p.Children.OfType<Button>()));
            return buttons.FirstOrDefault(b=>AutomationProperties.GetAutomationId(b)==name ||
                AutomationProperties.GetName(b)==name);
        }

        static void Click(Window window,string name)
        {
            var button=Find(window,name);
            Ensure(button!=null && button.IsEnabled,"missing button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static async Task Wait(Func<bool> predicate,string step)
        {
            var elapsed=Stopwatch.StartNew();
            while (!predicate())
            {
                Ensure(elapsed.Elapsed.TotalSeconds<18,step);
                await Task.Delay(30);
            }
        }

        static async Task Submit(RewardWindow window,string action,string credential)
        {
            var box=Root(window).Children.OfType<PasswordBox>().Single();
            box.Password=credential;
            Click(window,action);
            Ensure(box.Password.Length==0,"password retained");
            await Wait(()=>Root(window).IsEnabled,action);
        }

        static async Task Signal(string expected)
        {
            var read=Task.Run(()=>Console.ReadLine());
            var done=await Task.WhenAny(read,Task.Delay(75000));
            Ensure(done==read && read.Result==expected,"expected "+expected);
        }

        async Task Exercise()
        {
            var settings=new RewardWindow(Status(),Send);
            var fields=Root(settings).Children.OfType<TextBox>().ToArray();
            fields[0].Text="1";
            fields[1].Text="3";
            Click(settings,Lang.Pick("批准当天","Day of approval"));
            await Submit(settings,Lang.Pick("保存规则","Save rules"),secret);
            Ensure(settings.Result!=null && settings.Result.Rewards.Goal==1 &&
                settings.Result.Rewards.Minutes==3 && !settings.Result.Rewards.Deferred,"terms");
            settings.Close();
            if (profile!=null)
            {
                Console.WriteLine("ready");
                await Signal("capture");
                await Task.Run((Action)Capture);
                Console.WriteLine("captured");
                await Signal("show");
            }
            else engine.Tick("www.bilibili.com",17);
            var child=new UsageWindow(false,Send);
            child.Paint(Status());
            if (profile!=null)
            {
                child.Show();
                child.Activate();
                await Wait(()=>child.IsActive,"child window did not take focus");
            }
            Click(child,"FinishToday");
            Click(child,"CancelFinish");
            Ensure(Status().CanFinish && Status().Rewards.Flowers==0,"cancel");
            Click(child,"FinishToday");
            if (profile!=null)
            {
                Console.WriteLine("confirming");
                await Signal("confirm");
                Ensure(child.IsActive && GetForegroundWindow()==new WindowInteropHelper(child).Handle,
                    "child lost focus");
                Console.WriteLine("childForeground");
            }
            Click(child,"ConfirmFinish");
            await Wait(()=>Find(child,"RequestReward")!=null,"finish");
            var stopped=Status();
            Ensure(stopped.Sites.Single().Blocked && stopped.Rewards.Flowers==1 &&
                File.ReadAllText(hosts).Contains("bilibili.com"),"stop did not block site");
            if (profile!=null)
            {
                Console.WriteLine("blocked");
                await Task.Run(()=>StopPlayer(stopped));
            }
            Click(child,"RequestReward");
            await Wait(()=>Status().Rewards.PendingId!=null,"request");
            var review=new RewardWindow(Status(),Send);
            await Submit(review,Lang.Pick("批准兑换","Approve"),Guid.NewGuid().ToString("N"));
            Ensure(review.Result==null && Status().Rewards.Flowers==1 && Status().Sites.Single().Blocked,
                "incorrect password accepted");
            if (profile!=null)
            {
                Console.WriteLine("pending");
                await Signal("approve");
                child.Hide();
                review.Show();
            }
            await Submit(review,Lang.Pick("批准兑换","Approve"),secret);
            var approved=Status();
            var site=approved.Sites.Single();
            Ensure(review.Result!=null && !site.Blocked && site.LimitSeconds-site.Seconds==180 &&
                approved.Rewards.Flowers==0 && approved.Rewards.PendingId==null &&
                !File.ReadAllText(hosts).Contains("bilibili.com"),"approval");
            child.Paint(approved);
            Ensure(Find(child,"RequestReward")==null,"stale request");
            review.Close();
            child.Close();
            if (profile!=null) Console.WriteLine("approved");
        }

        void Capture()
        {
            var probe=new BrowserProbe();
            var tracker=new PictureTracker();
            var rules=Status();
            var watch=Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds<5)
            {
                string host=probe.ReadHost(rules);
                if (probe.IsPlayer && probe.Caption.Length>0 && Engine.Matches(host,"bilibili.com"))
                {
                    if (player==null)
                    {
                        using (var lookup=new ManagementObjectSearcher(
                            "SELECT CommandLine FROM Win32_Process WHERE ProcessId="+probe.ProcessId))
                        using (var results=lookup.Get())
                            Ensure(results.Cast<ManagementObject>().Any(p=>((string)p["CommandLine"]??"")
                                .IndexOf(profile,StringComparison.OrdinalIgnoreCase)>=0),"unrelated player");
                    }
                    else Ensure(player.Pid==probe.ProcessId,"switched browser");
                    player=probe.RememberPlayer(host,rules.Sites.Single().Id,rules.Day);
                    picture=tracker.Detect(probe,host,rules);
                    if (picture!=null || watch.ElapsedMilliseconds>1100)
                    {
                        Send(new Request { Action="sample",Domain=host });
                        service.Step(1000,1);
                        return;
                    }
                }
                System.Threading.Thread.Sleep(100);
            }
            throw new InvalidOperationException("No eligible test player");
        }

        void StopPlayer(Reply stopped)
        {
            if (picture!=null)
            {
                Ensure(picture.IsCurrent(),"picture-in-picture source changed");
                PictureTracker.Stop(picture,PlaybackStop.FinishCheck(stopped.Sites.Single(),picture.Host,Send));
            }
            else
            {
                Ensure(player.SameWindow(),"source window changed");
                player.TryFinish(stopped,Send);
            }
        }
    }
}
