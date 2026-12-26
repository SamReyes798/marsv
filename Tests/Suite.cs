using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;

namespace MarsV
{
    internal static class Suite
    {
        static string root;
        static string Work(string name)
        {
            return Directory.CreateDirectory(Path.Combine(root,name)).FullName;
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                root=Path.Combine(args[0],"sandbox-"+Guid.NewGuid().ToString("N").Substring(0,10));
                if (args.Length==2 && args[1]=="--shared")
                {
                    SharedTests.Run(Work("shared"));
                    Console.WriteLine("PASS shared limits");
                    return 0;
                }
                if (args.Length==3 && args[1]=="--fullscreen")
                    return FullscreenFlow.Run(Work("fullscreen"),args[2]);
                if (args.Length==3 && args[1]=="--reward-playback")
                {
                    var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                    app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
                    RewardFlow.Run(Work("live"),args[2]);
                    return 0;
                }
                Preview(args[0]);
                Console.WriteLine("PASS WPF rendering and password fields");
                AddressTests.Run(Work("address"));
                Console.WriteLine("PASS website address normalization, WPF add/edit, validation and local storage");
                EditorTests.Run(Work("editor"));
                Console.WriteLine("PASS wildcard rules, scoped editor access, expiry, revocation and password retry");
                LanguageTests.Run(Work("language"),args[0]);
                Console.WriteLine("PASS bilingual UI, password gate, live refresh, saved preference and quota continuity");
                PipeTest();
                Console.WriteLine("PASS native Windows pipe round trip");
                SubmitTest();
                Console.WriteLine("PASS WPF password rejection and authenticated retry");
                RewardFlow.Run(Work("reward-windows"),null);
                Lang.Toggle();
                try { RewardFlow.Run(Work("reward-windows-en"),null); }
                finally { Lang.Toggle(); }
                Console.WriteLine("PASS WPF reward rules, cancel, confirm, request, password rejection and approval in both languages");
                ProbeTests.Run(Work("probe"));
                Console.WriteLine("PASS browser probe");
                SharedTests.Run(Work("shared"));
                Console.WriteLine("PASS shared limits");
                MediaPauseTests.Run(Work("media"));
                Console.WriteLine("PASS targeted media pause");
                ParentBonusTests.Run(Work("bonus"));
                Console.WriteLine("PASS parent bonus input and server authorization");
                BlockTests.Run(Work("hosts"));
                Console.WriteLine("PASS simulated hosts");
                ServiceTests.Run(Work("service"));
                Console.WriteLine("PASS service coordination and protocol");
                CoreTests.Run(Work("engine"));
                Console.WriteLine("PASS quotas, password, recovery and storage");
                RewardTests.Run(Work("rewards"));
                Console.WriteLine("PASS flowers, request approval, daily lock, deferred and immediate minutes");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        static void PipeTest()
        {
            string name="MarsV.Local.Test."+Guid.NewGuid().ToString("N");
            using (var server=Channel.Listen(name))
            using (var client=Channel.Connect(name))
            {
                var wait=server.BeginWaitForConnection(null,null);
                client.Connect(2000);
                if (!wait.AsyncWaitHandle.WaitOne(2000)) throw new TimeoutException();
                server.EndWaitForConnection(wait);
                int pid;
                if (!Channel.GetNamedPipeServerProcessId(client.SafePipeHandle,out pid) ||
                    pid!=System.Diagnostics.Process.GetCurrentProcess().Id) throw new Exception("Invalid server identity");
                if (Channel.ClientSession(server)!=-1) throw new Exception("Uninstalled peer accepted");
                Channel.Write(client,new Request { Action="status" });
                if (Channel.Read<Request>(server,8192,2000).Action!="status") throw new Exception("Request failed");
                Channel.Write(server,new Reply { Ok=true });
                server.Close();
                if (!Channel.Read<Reply>(client,131072,2000).Ok) throw new Exception("Reply failed");
            }
        }

        static void SubmitTest()
        {
            string secret=Guid.NewGuid().ToString("N");
            var dir=Work("popup");
            Engine.Create(dir,secret);
            var engine=new Engine(dir);
            var target=engine.Handle(new Request{Action="status"}).Sites.Single();
            var window=new ActionWindow("bonus",target,engine.Handle) {
                ShowInTaskbar=false,ShowActivated=false,Opacity=0
            };
            var page=(Canvas)((Viewbox)window.Content).Child;
            var password=page.Children.OfType<PasswordBox>().Single();
            var ok=page.Children.OfType<Button>().Single(b=>b.IsDefault);
            var attempts=0;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var retry=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(100) };
            retry.Tick+=delegate
            {
                if (watch.Elapsed.TotalSeconds>20) throw new TimeoutException("Password dialog did not complete");
                if (!page.IsEnabled || attempts>1) return;
                if (attempts==1 && (password.Password.Length>0 ||
                    engine.Handle(new Request{ Action="status" }).Sites.Single().Bonus!=0))
                    throw new Exception("Failed attempt left an authorization or secret behind");
                password.Password=attempts==0 ? Guid.NewGuid().ToString("N") : secret;
                attempts++;
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            retry.Start();
            window.ShowDialog();
            retry.Stop();
            if (attempts!=2 || window.Result==null || window.Result.Sites.Single().Bonus!=10)
                throw new Exception("Authorized retry failed");
        }

        static void Preview(string output)
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
            PreviewLanguage(output,false);
            PreviewLanguage(output,true);
            Lang.Use(new Reply { Ok=true, LocaleCode=Locale.Chinese });
        }

        static void PreviewLanguage(string output,bool english)
        {
            var panel=new Dashboard(true);
            if (english) output=Directory.CreateDirectory(Path.Combine(output,"en")).FullName;
            var b=new Site { Name="哔哩哔哩", Id="1", Domain="bilibili.com", Minutes=30, Seconds=1112 };
            var data=new Reply { Ok=true, Sites=new List<Site> {
                b,
                new Site { Name=english ? "Zhihu" : "知乎", Id="2", Domain="zhihu.com", Minutes=20, Seconds=946 },
                new Site { Name="YouTube", Id="3", Domain="youtube.com", Minutes=15, Seconds=900, Blocked=true }
            }, Day="20261220", CanFinish=true, Rewards=new RewardState { Flowers=3 } };
            data.LocaleCode=english ? Locale.English : Locale.Chinese;
            panel.Paint(data);
            Save(panel.Usage,output,"Usage");
            Save(panel,output,"Dashboard");
            Save(new RewardWindow(data),output,"Rewards");
            data.Rewards.Flowers=5;
            data.Rewards.PendingId=Guid.NewGuid().ToString("N");
            Save(new RewardWindow(data),output,"ReviewReward");
            data.Rewards.PendingId=null;
            panel.Paint(data);
            Save(panel.Usage,output,"ClaimReward");
            data.PauseSeconds=720; panel.Paint(data);
            data.Sites.Clear(); panel.Paint(data);
            Save(new Welcome(),output,"Welcome");
            Save(new SettingsWindow(),output,"Settings");
            foreach(string command in new[]{"language","settings","add","bonus","pause","resume","edit","delete","exit","uninstall","password"})
            {
                var win=new ActionWindow(command,b);
                var frame=(Canvas)((Viewbox)win.Content).Child;
                if (!frame.Children.OfType<PasswordBox>().Any()) throw new Exception("Missing password gate for "+command);
                Save(win,english ? output : Work("dialogs"),"Action-"+command);
            }
        }

        internal static void Save(Window w,string directory,string name)
        {
            var visual=(FrameworkElement)w.Content;
            var size=new Size(w.Width,w.Height);
            visual.Measure(size); visual.Arrange(new Rect(size)); visual.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var dest=File.Create(Path.Combine(directory,name+".png"))) encoder.Save(dest);
        }
    }
}
