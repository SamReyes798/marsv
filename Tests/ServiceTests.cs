using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MarsV
{
    internal static class ServiceTests
    {
        private static void Check(bool value, string reason)
        {
            if (!value) throw new Exception("Coordinator: " + reason);
        }

        private sealed class FakeRules
        {
            internal bool Fail;
            internal bool FailAfterWrite;
            internal int Calls;
            internal HashSet<string> Active = new HashSet<string>();

            internal void Sync(IEnumerable<string> names)
            {
                Calls++;
                if (Fail) throw new IOException("simulated hosts conflict");
                Active = new HashSet<string>(names);
                if (FailAfterWrite) throw new IOException("simulated cache refresh failure");
            }
        }

        internal static void Run(string tempDirectory)
        {
            VerifyFrames();
            VerifyPipeCancellation();
            var now = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(12));
            VerifyPicture(tempDirectory, now);
            string path = Directory.CreateDirectory(Path.Combine(tempDirectory, "service-" + Guid.NewGuid().ToString("N"))).FullName;
            string password = Guid.NewGuid().ToString("N");
            Engine.Create(path, password);
            var engine = new Engine(path, () => now);
            engine.Tick("bilibili.com", 1798);
            var rules = new FakeRules();
            var service = new Coordinator(engine, rules.Sync);
            Func<int, Reply> status = ms => service.Dispatch(new Request { Action = "status" }, 1, 1, ms);
            var sample = new Request { Action = "sample", Domain = "watch.bilibili.com", Minutes = Int32.MaxValue };
            Check(!service.Dispatch(sample, 2, 1, 500).Ok, "accepted a background session");
            service.Step(1000, 1);
            Site site = status(1000).Sites.Single();
            Check(site.Seconds == 1798 && rules.Active.Count == 0, "charged an unrelated session");
            Check(service.Dispatch(sample, 1, 1, 1050).Ok, "rejected active session");
            service.Dispatch(sample, 1, 1, 1800);
            service.Step(2000, 1);
            service.Step(2100, 1);
            Check(status(2100).Sites.Single().Seconds == 1799, "reports charged duplicate or forged time");
            sample.Domain = "play.bilibili.com";
            service.Dispatch(sample, 1, 1, 2600);
            service.Step(3000, 1);
            Reply blocked = status(3000);
            Check(blocked.Sites.Single().Blocked && rules.Active.Contains(site.Domain)
                && rules.Active.Contains("watch.bilibili.com") && rules.Active.Contains("play.bilibili.com"),
                "shared limit did not block all observed subdomains");
            RoundTripReply(blocked);

            int calls = rules.Calls;
            foreach (string action in new[] { "exit", "uninstall", "pause", "bonus" })
            {
                var denied = new Request { Action = action, Password = null, Id = site.Id, Minutes = 1 };
                Check(!service.Dispatch(denied, 1, 1, 3200).Ok, "accepted unauthorized " + action);
                Check(rules.Calls == calls && rules.Active.Contains(site.Domain), "denied action changed rules");
            }
            var bonus = new Request { Action = "bonus", Password = password, Id = site.Id, Minutes = 1 };
            Check(service.Dispatch(bonus, 1, 1, 3300).Ok && rules.Active.Count == 0, "bonus did not lift block");
            service.Step(11000, 1);
            var offline = status(11000);
            Check(rules.Active.Contains(site.Domain) && !String.IsNullOrEmpty(offline.Warning)
                && offline.Sites.Single().Seconds == 1800, "lost detector did not restrict access");

            var pause = new Request { Action = "pause", Password = password, Minutes = 1 };
            Check(service.Dispatch(pause, 1, 1, 11100).Ok, "authorized pause failed");
            service.Step(12000, 1);
            Check(rules.Active.Count == 0 && status(12000).PauseSeconds == 60, "pause ignored while offline");
            now = now.AddMinutes(1);
            service.Step(13000, 1);
            Check(rules.Active.Contains(site.Domain), "pause expired without restoring protection");
            service.Dispatch(sample, 1, 1, 13500);
            service.Step(14000, 1);
            Reply online = status(14000);
            Check(rules.Active.Count == 0 && String.IsNullOrEmpty(online.Warning)
                && online.Sites.Single().Seconds == 1801, "reconnection lost remaining time");

            rules.Fail = true;
            engine.Tick(site.Domain, 59);
            service.Step(15000, 1);
            Check(!String.IsNullOrEmpty(status(15000).Warning), "no warning on failed domain update");
            rules.Fail = false;
            service.Dispatch(sample, 1, 1, 19900);
            service.Step(20000, 1);
            Check(rules.Active.Contains(site.Domain) && String.IsNullOrEmpty(status(20000).Warning),
                "domain sync did not recover");

            var stop = new Request { Action = "exit", Password = password };
            rules.FailAfterWrite = true;
            Check(!service.Dispatch(stop, 1, 1, 20100).Ok && status(20150).Ok, "stopped despite failed cleanup");
            rules.FailAfterWrite = false;
            service.Step(21000, 1);
            Check(rules.Active.Contains(site.Domain), "failed cleanup did not restore rules");
            Check(service.Dispatch(stop, 1, 1, 21200).Ok && rules.Active.Count == 0, "exit left restrictions");
            int cleared = rules.Calls;
            service.Shutdown(true);
            Check(rules.Calls == cleared, "service stop repeated an authorized cleanup");
            service.Step(28000, 1);
            Check(!status(28000).Ok && rules.Active.Count == 0, "service still active after exit");

            var restarted = new Coordinator(new Engine(path, () => now), rules.Sync);
            restarted.Step(1000, 1);
            Check(rules.Active.Contains(site.Domain), "restart forgot today's limit");
            var uninstall = new Request { Action = "uninstall", Password = password };
            Check(restarted.Dispatch(uninstall, 1, 1, 1200).Ok && rules.Active.Count == 0, "uninstall left rules");

            VerifySlowRefresh(path, password, now.AddDays(1), "bonus");
            VerifySlowRefresh(path, password, now.AddDays(2), "pause");
        }

        private static void VerifyPicture(string directory, DateTimeOffset now)
        {
            string path = Directory.CreateDirectory(Path.Combine(directory, "picture-" + Guid.NewGuid().ToString("N"))).FullName;
            string password = Guid.NewGuid().ToString("N");
            Engine.Create(path, password);
            var engine = new Engine(path, () => now);
            var rules = new FakeRules();
            var service = new Coordinator(engine, rules.Sync);
            var add = new Request { Action = "add", Name = "示例", Domain = "example.org", Minutes = 1, Password = password };
            Reply initial = service.Dispatch(add, 1, 1, 0);
            Check(initial.Ok, "second rule for picture-in-picture");
            string first = initial.Sites.First().Id, second = initial.Sites.Last().Id;
            engine.Tick("bilibili.com", 1796);
            Func<int, string, string, Reply> observe = (time, front, picture) =>
            {
                var sample = new Request { Action = "sample", Domain = front, PictureDomain = picture, Minutes = Int32.MaxValue };
                Check(service.Dispatch(sample, 1, 1, time - 100).Ok, "picture reading refused");
                service.Step(time, 1);
                return service.Dispatch(new Request { Action = "status" }, 1, 1, time);
            };
            Reply state = observe(1000, "", "PIP.BILIBILI.COM.");
            Check(state.ActiveId == first && state.Sites.First().Seconds == 1797, "picture-only usage");
            state = observe(2000, "www.bilibili.com", "pip.bilibili.com");
            Check(state.Sites.First().Seconds == 1798, "charged one rule twice");
            state = observe(3000, "abc.example.org", "pip.bilibili.com");
            Check(state.ActiveId == second && state.Sites.First().Seconds == 1799 && state.Sites.Last().Seconds == 1,
                "independent simultaneous usage");
            state = observe(4000, "abc.example.org", "pip.bilibili.com");
            Check(state.Sites.First().Blocked && state.Sites.Last().Seconds == 2 && !state.Sites.Last().Blocked
                && rules.Active.Contains("pip.bilibili.com") && rules.Active.Contains("www.bilibili.com")
                && !rules.Active.Contains("example.org"), "incorrect domains blocked by picture limit");
            state = observe(5000, "bilibili.com", "watch.example.org");
            Check(state.ActiveId == second && state.Sites.Last().Seconds == 3, "blocked front prevented picture time");
            state = observe(6000, "", "notexample.org");
            Check(state.ActiveId == null && state.Sites.Last().Seconds == 3, "unrelated picture charged");
            state = observe(7000, "", "https://example.org/path");
            Check(state.ActiveId == null && state.Sites.Last().Seconds == 3, "non-domain picture input accepted");
            var late = new Request { Action = "sample", PictureDomain = "watch.example.org" };
            Check(!service.Dispatch(late, 2, 1, 7100).Ok, "foreign picture accepted");
            service.Dispatch(late, 1, 1, 6400); // stale packet must not replace a newer reading
            service.Step(8000, 1);
            var pause = new Request { Action = "pause", Password = password, Minutes = 1 };
            Check(service.Dispatch(pause, 1, 1, 8100).Ok, "pause during picture playback");
            state = observe(9000, "www.bilibili.com", "watch.example.org");
            Check(state.ActiveId == null && state.Sites.Last().Seconds == 3 && rules.Active.Count == 0,
                "unexpected charge or restriction while paused");
            now = now.AddMinutes(1);
            state = observe(10000, null, "watch.example.org");
            Check(state.Sites.Last().Seconds == 4 && state.Sites.First().Blocked, "resume picture playback");
            service.Step(15000, 1);
            state = service.Dispatch(new Request { Action = "status" }, 1, 1, 15000);
            Check(state.ActiveId == null && state.Sites.Last().Seconds == 4 && state.Warning != null
                && rules.Active.Contains("watch.example.org"), "offline picture sample kept charging");
            state = observe(16000, "", "");
            Check(state.Warning == null && !rules.Active.Contains("watch.example.org") && state.Sites.Last().Seconds == 4,
                "cleared picture retained after reconnect");
            now = now.AddDays(1);
            state = observe(17000, "example.org", "bilibili.com");
            Check(state.Sites.All(s => s.Seconds == 1 && !s.Blocked) && rules.Active.Count == 0,
                "new day did not reset both sites");
        }

        private static void VerifySlowRefresh(string path, string password, DateTimeOffset now, string action)
        {
            var engine = new Engine(path, () => now);
            engine.Tick("bilibili.com", 1799);
            using (var writing = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            {
                int active = 0, overlapping = 0;
                var writes = new List<bool>();
                var service = new Coordinator(engine, names =>
                {
                    if (Interlocked.Increment(ref active) != 1) Interlocked.Exchange(ref overlapping, 1);
                    bool block = names.Any();
                    if (block)
                    {
                        writing.Set();
                        if (!release.WaitOne(10000)) throw new IOException("slow update timed out");
                    }
                    lock (writes) writes.Add(block);
                    Interlocked.Decrement(ref active);
                });
                var sample = new Request { Action = "sample", Domain = "www.bilibili.com" };
                var status = new Request { Action = "status" };
                string id = service.Dispatch(sample, 1, 1, 900).Sites.Single().Id;
                Task tick = Task.Factory.StartNew(() => service.Step(1000, 1), TaskCreationOptions.LongRunning);
                Task<Reply> change;
                try
                {
                    Check(writing.WaitOne(5000), "quota reached without a network update");
                    var reads = Task.Factory.StartNew(() => new[] {
                        service.Dispatch(sample, 1, 1, 1100), service.Dispatch(status, 1, 1, 1150)
                    }, TaskCreationOptions.LongRunning);
                    Check(reads.Wait(750), "network refresh blocked the desktop notification");
                    Check(reads.Result.All(r => r.Ok && r.Sites.Single().Blocked && r.Sites.Single().Seconds == 1800),
                        "desktop did not see the exact limit while network update was pending");
                    var request = new Request { Action = action, Id = id, Password = password, Minutes = 1 };
                    change = Task.Factory.StartNew(() => service.Dispatch(request, 1, 1, 1200), TaskCreationOptions.LongRunning);
                    Check(!change.Wait(100), action + " reported completion before the prior update finished");
                }
                finally { release.Set(); }
                Check(Task.WaitAll(new Task[] { tick, change }, 10000), "network and admin actions deadlocked");
                Check(change.Result.Ok && !change.Result.Sites.Single().Blocked, action + " did not clear the limit");
                Check(overlapping == 0 && active == 0 && writes.SequenceEqual(new[] { true, false }),
                    "stale or concurrent network updates after " + action);
            }
        }

        private static void RoundTripReply(Reply reply)
        {
            using (var data = new MemoryStream())
            {
                Channel.Write(data, reply);
                data.Position = 0;
                Reply decoded = Channel.Read<Reply>(data, 131072, 2000);
                Check(decoded.Ok && decoded.Sites.Single().Blocked && decoded.Sites.Single().Name == "哔哩哔哩",
                    "reply frame round trip");
            }
        }

        private static void VerifyPipeCancellation()
        {
            // Isolated random pipes only. Never connect to a running MarsV service.
            for (int i = 0; i < 4; i++)
            {
                string name = "MarsV.Cancel.Test." + Guid.NewGuid().ToString("N");
                using (var quit = new CancellationTokenSource())
                using (var listener = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                {
                    quit.CancelAfter(40);
                    var waiting = Task.Factory.StartNew(() => Channel.WaitForClient(listener, quit.Token));
                    Check(waiting.Wait(3000) && !waiting.Result, "idle listener failed to cancel");
                }
                using (var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 8192, 8192))
                using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    client.Connect(2000);
                    using (var quit = new CancellationTokenSource(2000))
                        Check(Channel.WaitForClient(server, quit.Token), "test client not accepted");
                    // Time out both request and reply reads, with either a missing header
                    // or an incomplete body. Closing the pipe triggers a late native callback.
                    Stream reader = i % 2 == 0 ? (Stream)client : server;
                    Stream sender = i % 2 == 0 ? (Stream)server : client;
                    if (i >= 2) sender.Write(BitConverter.GetBytes(16), 0, 4);
                    try { Channel.Read<Request>(reader, 8192, 40); }
                    catch (TimeoutException) { continue; }
                    throw new Exception("Channel unexpectedly finished a stalled read");
                }
            }
        }

        private static void VerifyFrames()
        {
            var request = new Request { Action = "add", Name = "中文名字", Domain = "example.org", PictureDomain = "video.example.org",
                Minutes = 25, Password = Guid.NewGuid().ToString("N") };
            using (var data = new MemoryStream())
            {
                Channel.Write(data, request);
                Channel.Write(data, new Request { Action = "status" });
                data.Position = 0;
                Request decoded = Channel.Read<Request>(data, 8192, 2000);
                Check(decoded.Name == request.Name && decoded.Domain == request.Domain
                    && decoded.PictureDomain == request.PictureDomain && decoded.Minutes == 25
                    && decoded.Password == request.Password, "request frame round trip");
                Check(Channel.Read<Request>(data, 8192, 2000).Action == "status", "read past frame boundary");
            }
            foreach (int length in new[] { -1, 0, 1, 8193, Int32.MaxValue })
            {
                using (var header = new MemoryStream(BitConverter.GetBytes(length)))
                {
                    try { Channel.Read<Request>(header, 8192, 2000); }
                    catch (InvalidDataException) { continue; }
                    throw new Exception("Channel accepted an invalid length");
                }
            }
            using (var truncated = new MemoryStream(BitConverter.GetBytes(123)))
            {
                try { Channel.Read<Request>(truncated, 8192, 2000); }
                catch (EndOfStreamException) { return; }
                throw new Exception("Channel accepted a truncated request");
            }
        }
    }
}
