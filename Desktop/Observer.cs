using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace MarsV
{
    // Only this desktop-session component interacts with the active browser.
    internal sealed class Observer
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds rect);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr behind,
            int x,int y,int cx,int cy,uint flags);

        readonly BrowserProbe probe=new BrowserProbe();
        readonly PictureTracker pictures=new PictureTracker();
        readonly Application app;
        readonly UsageWindow notice=new UsageWindow(true);
        readonly Stopwatch visible=new Stopwatch();
        IntPtr lastWindow;
        const string FinishSignal=@"Local\MarsV.Finish";

        // This is only a wake-up. A local signal never decides whether playback is blocked.
        internal static void NotifyFinish()
        {
            try
            {
                EventWaitHandle signal;
                if (EventWaitHandle.TryOpenExisting(FinishSignal,out signal))
                    using (signal) signal.Set();
            }
            catch (UnauthorizedAccessException) { }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (System.IO.IOException) { }
        }

        Observer(Application app)
        {
            this.app=app;
            notice.SourceInitialized+=delegate {
                var source=(HwndSource)PresentationSource.FromVisual(notice);
                source.AddHook(NoActivate);
            };
        }

        static IntPtr NoActivate(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            // Clicking the cover must not steal focus from the browser and break detection.
            if (msg!=0x21) return IntPtr.Zero;
            handled=true;
            return new IntPtr(4);
        }

        internal static int Run(Application app)
        {
            bool first;
            using (var monitor=new Mutex(true,@"Local\MarsV.DesktopObserver",out first))
            {
                if (!first) return 0;
                var observer=new Observer(app);
                new Thread(observer.Sample) { IsBackground=true, Name="Browser activity" }.Start();
                return app.Run();
            }
        }

        void Sample()
        {
            EventWaitHandle signal=null;
            try { signal=new EventWaitHandle(false,EventResetMode.AutoReset,FinishSignal); }
            catch (UnauthorizedAccessException) { }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (System.IO.IOException) { }
            using (signal) Observe(signal);
        }

        void Observe(EventWaitHandle signal)
        {
            Reply rules=null;
            PlaybackStop.Viewer previous=null;
            while (Setup.Running)
            {
                var cycle=Stopwatch.StartNew();
                string host=probe.ReadHost(rules);
                var picture=pictures.Detect(probe,host,rules);
                bool match=rules!=null && rules.Ok && rules.Sites.Any(s=>Engine.Matches(host,s.Domain));
                rules=Channel.Send(new Request { Action="sample", Domain=match ? host : "",
                    PictureDomain=picture==null ? "" : picture.Host });
                Site current=rules.Ok ? rules.Sites.Find(s=>Engine.Matches(host,s.Domain)) : null;
                Site floating=rules.Ok && picture!=null ? rules.Sites.Find(s=>Engine.Matches(picture.Host,s.Domain)) : null;
                if (floating!=null && floating.Blocked && rules.PauseSeconds==0)
                    PictureTracker.Stop(picture,PlaybackStop.FinishCheck(floating,picture.Host));
                bool blocked=current!=null && current.Blocked && rules.PauseSeconds==0;
                if (current!=null && !blocked && rules.PauseSeconds==0 && probe.IsPlayer && probe.Caption.Length!=0)
                    previous=probe.RememberPlayer(host,current.Id,rules.Day);
                else if (previous!=null)
                {
                    // Opening the child window takes focus from the player. Never count this
                    // remembered page as active or move focus back to it.
                    if (!previous.SameWindow() || (rules.Ok && previous.Day!=rules.Day)) previous=null;
                    else if (previous.Window!=GetForegroundWindow() &&
                        (picture==null || picture.Frame!=previous.Window)) previous.TryFinish(rules);
                }
                if (blocked) probe.StopPlayback(host,current);
                app.Dispatcher.Invoke(()=>Update(probe.Window,host,blocked,rules));
                int interval=650;
                if (current!=null)
                {
                    int remaining=current.LimitSeconds-current.Seconds;
                    interval=blocked ? 340 : remaining<=3 && rules.PauseSeconds==0 ? 95 : 460;
                }
                if (floating!=null && !floating.Blocked)
                    interval=Math.Min(interval,floating.LimitSeconds-floating.Seconds<=3 ? 95 : 400);
                int delay=Math.Max(30,interval-(int)cycle.ElapsedMilliseconds);
                if (signal==null) Thread.Sleep(delay);
                else signal.WaitOne(delay);
            }
            app.Dispatcher.Invoke(()=>app.Shutdown());
        }

        void Update(IntPtr browser,string host,bool blocked,Reply rules)
        {
            IntPtr front=GetForegroundWindow();
            Bounds box;
            if (blocked && browser!=IntPtr.Zero && browser==front && GetWindowRect(front,out box))
            {
                lastWindow=front;
                visible.Restart();
                int width=box.Right-box.Left, height=box.Bottom-box.Top;
                int inset=Math.Min(112,Math.Max(0,height/4));
                if (width<1 || height<1) return;
                notice.Paint(rules);
                if (!notice.IsVisible)
                {
                    notice.Left=box.Left; notice.Top=box.Top+inset;
                    notice.Show();
                }
                SetWindowPos(new WindowInteropHelper(notice).Handle,new IntPtr(-1),box.Left,box.Top+inset,
                    width,height-inset,0x0010);
            }
            else if (notice.IsVisible)
            {
                // Keep the reading briefly visible on the blank page after unloading the player.
                if (front==lastWindow && String.IsNullOrEmpty(host) && visible.ElapsedMilliseconds<3500 &&
                    rules.Ok && rules.PauseSeconds==0 && rules.Sites.Any(s=>s.Blocked)) return;
                notice.Hide();
            }
        }
    }
}
