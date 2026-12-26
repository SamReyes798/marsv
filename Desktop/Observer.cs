using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace MarsV
{
    // Only this desktop-session component interacts with the active browser.
    internal sealed class Observer
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        readonly BrowserProbe probe=new BrowserProbe();
        readonly PictureTracker pictures=new PictureTracker();
        readonly Application app;
        readonly WindowCovers covers=new WindowCovers();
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
        }

        internal static int Run(Application app)
        {
            bool first;
            using (var monitor=new Mutex(true,@"Local\MarsV.DesktopObserver",out first))
            {
                if (!first) return 0;
                var observer=new Observer(app);
                new Thread(observer.Sample) { IsBackground=true, Name="Browser activity" }.Start();
                app.Dispatcher.BeginInvoke(new Action(observer.covers.Prepare));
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
                covers.Schedule(app,probe.Window,probe.ProcessId,host,rules,probe.IsPlayer);
                int interval=rules.Ok && rules.Sites.Any(s=>s.Blocked) ? 240 : 650;
                if (current!=null)
                {
                    var limit=rules.LimitFor(current);
                    int remaining=limit.LimitSeconds-limit.Seconds;
                    interval=blocked ? (probe.IsPlayer ? 95 : 200) : remaining<=3 && rules.PauseSeconds==0 ? 95 : 460;
                }
                if (floating!=null && !floating.Blocked)
                {
                    var limit=rules.LimitFor(floating);
                    interval=Math.Min(interval,limit.LimitSeconds-limit.Seconds<=3 ? 95 : 400);
                }
                int delay=Math.Max(30,interval-(int)cycle.ElapsedMilliseconds);
                if (signal==null) Thread.Sleep(delay);
                else signal.WaitOne(delay);
            }
            app.Dispatcher.Invoke(()=>app.Shutdown());
        }

    }
}
