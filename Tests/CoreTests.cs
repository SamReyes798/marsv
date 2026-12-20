using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MarsV
{
    internal static class CoreTests
    {
        private static void Check(bool passed, string reason)
        {
            if (!passed) throw new Exception("Core: " + reason);
        }

        private static Reply Status(Engine engine)
        {
            return engine.Handle(new Request { Action = "status" });
        }

        internal static void Run(string tempDirectory)
        {
            string password = Guid.NewGuid().ToString("N");
            string next = Guid.NewGuid().ToString("N");
            string file = Path.Combine(tempDirectory, "state.json");
            try
            {
                Engine.Create(tempDirectory, String.Empty);
                throw new Exception("Accepted an empty password");
            }
            catch (ArgumentException) { }
            Engine.Create(tempDirectory, password);
            try
            {
                Engine.Create(tempDirectory, next);
                throw new Exception("Existing admin could be overwritten");
            }
            catch (IOException) { }
            DateTimeOffset now = DateTimeOffset.Now.AddDays(1);
            Func<DateTimeOffset> clock = () => now;
            var engine = new Engine(tempDirectory, clock);
            Reply initial = Status(engine);
            Check(initial.Ok && initial.Sites.Count == 1, "missing initial rule");
            string id = initial.Sites.Single().Id;
            initial.Sites.Single().Minutes = 120;
            Check(Status(engine).Sites.Single().Minutes == 30, "mutable status bypassed authorization");
            Check(!new JavaScriptSerializer().Serialize(initial).Contains("Hash"), "status leaked hash");
            Check(!File.ReadAllText(file).Contains(password), "password persisted literally");
            Check(!engine.Handle(null).Ok, "accepted a null request");
            Check(!engine.Handle(new Request { Action = "settings" }).Ok, "settings opened without a password");
            Check(engine.Handle(new Request { Action = "settings", Password = password }).Ok, "settings denied");
            foreach (string action in new[] { "exit", "pause", "uninstall", "password", "bonus" })
                Check(!engine.Handle(new Request { Action = action, Id = id, Minutes = 5,
                    NewPassword = next }).Ok, "unverified " + action);
            engine = new Engine(tempDirectory, clock);
            var exit = new Request { Action = "exit", Password = password };
            Check(!engine.Handle(exit).Ok && Status(engine).Ok, "rate limit lost on restart");
            now = now.AddSeconds(61);
            Check(engine.Handle(exit).Ok, "correct password refused after lockout");
            Check(!engine.Handle(new Request { Action = "unknown", Password = password }).Ok,
                "accepted unknown command");

            DomainTests();
            engine.Tick("www.bilibili.com", 1200);
            engine.Tick(null, 90);
            engine.Tick("notbilibili.com", 1000);
            engine.Tick("bilibili.com.example.org", 200);
            engine.Tick("bilibili.com", -1);
            Check(Status(engine).Sites.Single().Seconds == 1200, "charged inactive or unrelated site");
            engine.Tick("LIVE.BILIBILI.COM.", 599);
            var current = Status(engine);
            Check(current.ActiveId == id && !current.Sites.Single().Blocked, "early block");
            engine.Tick("bilibili.com", 1);
            engine = new Engine(tempDirectory, clock);
            current = Status(engine);
            Check(current.Sites.Single().Blocked && current.Sites.Single().Seconds == 1800,
                "quota not enforced on restart");
            var bonus = new Request { Action = "bonus", Id = id, Minutes = 10, Password = password };
            Check(!engine.Handle(bonus).Sites.Single().Blocked, "extra time did not unblock site");
            bonus.Minutes = Int32.MaxValue;
            Check(!engine.Handle(bonus).Ok, "accepted overflowing bonus");
            engine.Tick("bilibili.com", Int32.MaxValue);
            Check(Status(engine).Sites.Single().Seconds == 2400, "duration overflow");

            var pause = new Request { Action = "pause", Password = password, Minutes = 5 };
            Check(!engine.Handle(pause).Sites.Single().Blocked && Status(engine).PauseSeconds == 300,
                "temporary pause did not lift block");
            engine = new Engine(tempDirectory, clock);
            now = now.AddMinutes(5);
            Check(Status(engine).Sites.Single().Blocked, "pause did not expire");
            var before = now;
            now = now.AddDays(-1);
            Check(Status(engine).Sites.Single().Blocked && Status(engine).Warning != null, "clock rollback");
            now = before.AddDays(1);
            current = Status(engine);
            Check(!current.Sites.Single().Blocked && current.Sites.Single().Bonus == 0 &&
                current.Sites.Single().Seconds == 0, "daily reset");

            Check(engine.Handle(pause).Ok, "pause was refused");
            engine.Tick("bilibili.com", 100);
            Check(Status(engine).Sites.Single().Seconds == 0, "charged while paused");
            Check(engine.Handle(new Request { Action = "resume", Password = password }).Ok, "resume");
            var add = new Request { Action = "add", Password = password, Name = "示例", Minutes = 5,
                Domain = "www.bilibili.com" };
            Check(!engine.Handle(add).Ok, "overlapping rules");
            add.Domain = "Example.Org";
            current = engine.Handle(add);
            Check(current.Ok && current.Sites.Count == 2, "adding a rule failed");
            string other = current.Sites.Last().Id;
            Check(!engine.Handle(new Request { Action = "delete", Id = other }).Ok,
                "reused previous successful authorization");
            engine.Tick("example.org", 61);
            add.Action = "edit";
            add.Minutes = 1;
            add.Id = other;
            Check(engine.Handle(add).Sites.Last().Blocked, "editing did not preserve usage");
            Check(engine.Handle(new Request { Action = "delete", Password = password, Id = other })
                .Sites.Count == 1, "deleting a rule failed");

            // A filesystem lock prevents an atomic rename. Do not commit in-memory changes on failure.
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!engine.Handle(pause).Ok, "disk failure reported success");
                Check(Status(engine).PauseSeconds == 0 && Status(engine).Warning != null,
                    "uncommitted change applied to live state");
            }
            Check(Status(engine).Warning == null, "save retry did not recover");
            var change = new Request { Action = "password", Password = password, NewPassword = next };
            Check(engine.Handle(change).Ok, "password update");
            engine = new Engine(tempDirectory, clock);
            Check(!engine.Handle(exit).Ok, "old password still works");
            Check(engine.Handle(new Request { Action = "uninstall", Password = next }).Ok, "new password");
            Parallel.For(0, 12, i => { engine.Tick("bilibili.com", 1); Status(engine); });
            engine.Flush();
            Check(Status(new Engine(tempDirectory, clock)).Sites.Single().Seconds == 12, "concurrent ticks");

            string broken = Directory.CreateDirectory(Path.Combine(tempDirectory, "damaged")).FullName;
            string brokenFile = Path.Combine(broken, "state.json");
            File.WriteAllText(brokenFile, "{}");
            try
            {
                new Engine(broken);
                throw new Exception("Invalid local data silently reset");
            }
            catch (InvalidDataException) { }
            Check(File.ReadAllText(brokenFile) == "{}", "invalid data overwritten");
        }

        private static void DomainTests()
        {
            Check(Engine.Matches("live.bilibili.com", "BILIBILI.com."), "subdomain case");
            Check(Engine.Matches("测试.中国", "xn--0zwm56d.xn--fiqs8s"), "IDNA");
            foreach (var host in new[] { null, "", "com", ".example.com", "a..com", "127.0.0.1",
                "example.com:443", "https://example.com", "example.com/path", "*.example.com",
                "a-.example.com", "example.com\r\n127.0.0.1 other.com", "user@example.com" })
                Check(SiteRules.Domain(host) == null, "accepted malformed domain");
        }
    }
}
