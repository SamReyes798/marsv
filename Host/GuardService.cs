using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;

namespace MarsV
{
    // The timer is owned by the service. A desktop reading cannot specify elapsed time.
    internal sealed class Coordinator
    {
        readonly Engine engine;
        readonly Action<IEnumerable<string>> apply;
        readonly Dictionary<string,HashSet<string>> observed = new Dictionary<string,HashSet<string>>();
        // Serialize changes through the end of the hosts/DNS update. Read-only requests
        // use the engine's snapshot and never wait for that potentially slow operation.
        readonly object writer = new object();
        readonly object readings = new object();
        long lastRead = -10000, lastTick, refreshed = -60000;
        string previous;
        Reading latest;
        volatile string warning;
        int reportingSession = -1;
        volatile bool stopping;
        // The observer sends both hosts in one packet. Retain only validated domains,
        // never the request or two independent readings with different timestamps.
        sealed class Reading
        {
            internal readonly string Front, Picture;
            internal Reading(Request r)
            {
                Front = SiteRules.Domain(r.Domain) ?? "";
                Picture = SiteRules.Domain(r.PictureDomain) ?? "";
            }
        }

        internal Coordinator(Engine engine, Action<IEnumerable<string>> apply)
        {
            this.engine = engine;
            this.apply = apply;
        }

        internal Reply Dispatch(Request r, int session, int console, long ms, int clientPid=0)
        {
            if (stopping || r == null) return new Reply { Error="服务正在停止或请求无效。" };
            if ((r.Action == "finish" || r.Action == "requestReward") && (session <= 0 || session != console))
                return new Reply { Error="请在本机桌面上操作。" };
            if (r.Action == "sample" || r.Action == "status")
            {
                if (r.Action == "sample")
                {
                    if (session != console || session <= 0) return new Reply { Error="当前会话未处于前台。" };
                    var reading = new Reading(r);
                    lock (readings)
                    {
                        if (ms >= lastRead)
                        {
                            latest = reading;
                            reportingSession = session;
                            lastRead = ms;
                        }
                    }
                }
                return Report(ms, console, false, CurrentReading(ms, console));
            }
            lock (writer)
            {
                if (stopping) return new Reply { Error="服务正在停止。" };
                var reply = engine.Handle(r,session,clientPid);
                if (!reply.Ok) return reply;
                if (r.Action=="closeSettings") return reply;
                if (r.Action == "exit" || r.Action == "uninstall")
                {
                    try
                    {
                        engine.Flush();
                        apply(new string[0]);
                        stopping = true;
                        return reply;
                    }
                    catch { previous=null; return new Reply { Error="未能保存记录或撤销网络规则，保护仍在运行。" }; }
                }
                var result=Report(ms, console, true, CurrentReading(ms, console));
                result.EditTicket=reply.EditTicket;
                return result;
            }
        }

        internal void Step(long ms, int console)
        {
            lock (writer)
            {
                if (stopping) return;
                long delta = ms - lastTick;
                if (delta < 1000) return;
                lastTick += delta / 1000 * 1000;
                var reading = CurrentReading(ms, console);
                engine.Tick(reading == null ? "" : reading.Front, reading == null ? "" : reading.Picture,
                    delta > 5000 ? 0 : (int)(delta/1000));
                Report(ms, console, true, reading);
            }
        }

        // null means the observer is offline. Empty hosts are a healthy, idle reading.
        Reading CurrentReading(long ms, int console)
        {
            lock (readings)
                return console > 0 && console == reportingSession && ms-lastRead < 5000 ? latest : null;
        }

        Reply Report(long ms, int console, bool sync, Reading reading)
        {
            Reply state = engine.Handle(new Request { Action="status" });
            bool offline = ms > 10000 && console > 0 && reading == null;
            if (sync)
            {
                var blocked = new HashSet<string>();
                var domains = new HashSet<string>(state.Sites.Select(x => x.Domain));
                foreach (var key in observed.Keys.Where(k => !domains.Contains(k)).ToArray()) observed.Remove(key);
                foreach (Site site in state.Sites)
                {
                    HashSet<string> extra;
                    if (!observed.TryGetValue(site.Domain, out extra))
                        observed.Add(site.Domain, extra = new HashSet<string>());
                    if (reading != null)
                    {
                        if (extra.Count < 64 && SiteRules.Contains(reading.Front,site.Domain)) extra.Add(reading.Front);
                        if (extra.Count < 64 && SiteRules.Contains(reading.Picture,site.Domain)) extra.Add(reading.Picture);
                    }
                    if (state.PauseSeconds == 0 && (site.Blocked || offline))
                    {
                        blocked.Add(site.Domain);
                        blocked.UnionWith(extra);
                    }
                }
                string keyNow = String.Join(",", blocked.OrderBy(x=>x));
                if (keyNow != previous || ms-refreshed >= (warning == null ? 60000 : 5000))
                {
                    try { apply(blocked); warning = null; }
                    catch { warning = "系统域名限制未完全应用，请检查 hosts 权限或已有同名记录。"; }
                    previous = keyNow;
                    refreshed = ms;
                }
            }
            if (offline && state.PauseSeconds == 0) state.Warning = "桌面检测中断，暂时限制已添加的网站。重新打开 MarsV 可恢复检测。";
            state.Warning = warning ?? state.Warning;
            return state;
        }

        internal void Shutdown(bool remove)
        {
            lock (writer)
            {
                // An authenticated exit/uninstall already flushed and cleared all rules.
                if (stopping) return;
                stopping = true;
                try { engine.Flush(); } finally { if (remove) apply(new string[0]); }
            }
        }
    }

    internal sealed class GuardService : ServiceBase
    {
        [DllImport("kernel32.dll")] static extern int WTSGetActiveConsoleSessionId();
        readonly Stopwatch clock = new Stopwatch();
        readonly CancellationTokenSource quit = new CancellationTokenSource();
        Coordinator control;
        Thread listener, timer;

        internal GuardService()
        {
            ServiceName = Setup.Name;
            CanShutdown = true;
        }

        protected override void OnStart(string[] args)
        {
            var blocker = new SiteBlocker();
            control = new Coordinator(new Engine(Setup.Data), blocker.Apply);
            clock.Start();
            listener = new Thread(Serve) { IsBackground=true };
            timer = new Thread(Tick) { IsBackground=true };
            listener.Start();
            timer.Start();
        }

        void Tick()
        {
            while (!quit.Token.WaitHandle.WaitOne(200))
                control.Step(clock.ElapsedMilliseconds, WTSGetActiveConsoleSessionId());
        }

        void Serve()
        {
            while (!quit.IsCancellationRequested)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = Channel.Listen();
                    if (!Channel.WaitForClient(server,quit.Token)) return;
                    ThreadPool.QueueUserWorkItem(Exchange, server);
                    server = null;
                }
                catch (System.IO.IOException) { quit.Token.WaitHandle.WaitOne(200); }
                finally { if (server != null) server.Dispose(); }
            }
        }

        void Exchange(object state)
        {
            bool stop = false;
            using (var pipe = (NamedPipeServerStream)state)
            {
                try
                {
                    int clientPid;
                    int session = Channel.ClientSession(pipe,out clientPid);
                    if (session < 1) return;
                    var req = Channel.Read<Request>(pipe,8192,2000);
                    var reply = control.Dispatch(req, session, WTSGetActiveConsoleSessionId(),clock.ElapsedMilliseconds,clientPid);
                    stop = reply.Ok && (req.Action == "exit" || req.Action == "uninstall");
                    Channel.Write(pipe,reply);
                }
                catch (Exception) { /* A client may close at any point. Never log a request. */ }
            }
            if (stop) Stop();
        }

        protected override void OnStop() { Finish(true); }
        protected override void OnShutdown() { Finish(false); }
        void Finish(bool remove)
        {
            quit.Cancel();
            listener.Join(2500);
            timer.Join(2500);
            try { control.Shutdown(remove); }
            catch (Exception error)
            {
                // An external SCM stop cannot be rolled back once the listener has
                // closed. Surface a failed cleanup instead of crashing a service thread.
                ExitCode = 1064; // ERROR_EXCEPTION_IN_SERVICE
                try
                {
                    EventLog.WriteEntry("MarsV 停止时未能完整保存数据或清理域名限制，请检查 hosts 文件并重新启动服务。"
                        + " 错误码 0x" + error.HResult.ToString("X8"), EventLogEntryType.Error);
                }
                catch { /* The event log can be unavailable during Windows shutdown. */ }
            }
        }
    }
}
