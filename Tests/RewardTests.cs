using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace MarsV
{
    internal static class RewardTests
    {
        static void Check(bool value, string reason)
        {
            if (!value) throw new Exception("Rewards: " + reason);
        }

        static Request ApplyFor(Reply r)
        {
            return new Request { Action="requestReward", Day=r.Day, Goal=r.Rewards.Goal,
                Minutes=r.Rewards.Minutes, Deferred=r.Rewards.Deferred };
        }

        internal static void Run(string path)
        {
            string pass = Guid.NewGuid().ToString("N");
            Engine.Create(path, pass);
            // Exercise the state shape of the installed version before the first write.
            string file = Path.Combine(path, "state.json");
            var json = new JavaScriptSerializer();
            var old = json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
            old.Remove("Rewards");
            File.WriteAllText(file, json.Serialize(old));
            var now = DateTimeOffset.Now.AddDays(1);
            var engine = new Engine(path, () => now);
            var active = new HashSet<string>();
            var service = new Coordinator(engine, names => active = new HashSet<string>(names));
            Func<Request, Reply> send = request => service.Dispatch(request, 1, 1, 200);
            Func<Reply> status = () => send(new Request { Action="status" });
            var start = status();
            var id = start.Sites.Single().Id;
            Check(start.Rewards.Enabled && start.Rewards.Goal == 5 && start.Rewards.Deferred &&
                start.Rewards.Minutes == 10 && !start.CanFinish, "upgrade defaults");
            start.Rewards.Flowers = 100;
            Check(status().Rewards.Flowers == 0, "mutable reward snapshot");
            var finish = new Request { Action="finish", Day=start.Day };
            Check(!send(finish).Ok && !send(ApplyFor(status())).Ok, "free reward with no viewing");
            foreach (string action in new[]{"rewardSettings","grantFlower","approveReward","declineReward"})
                Check(!send(new Request { Action=action, Goal=1, Minutes=1, Day=start.Day }).Ok, "no password "+action);
            var settings = new Request { Action="rewardSettings", Password=pass, Enabled=true, Goal=2, Minutes=7 };
            Check(send(settings).Ok, "settings");
            settings.Goal = 0;
            Check(!send(settings).Ok, "zero threshold");
            settings.Goal = 2;
            settings.Minutes = Int32.MaxValue;
            Check(!send(settings).Ok, "overflow");
            settings.Minutes = 7;
            Check(send(new Request { Action="add", Password=pass, Domain="video.example.org",
                Name="示例", Minutes=2 }).Ok, "second rule");
            engine.Tick("www.bilibili.com", "video.example.org", 6);
            Check(status().CanFinish && !service.Dispatch(finish,2,1,200).Ok, "inactive console");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(!send(finish).Ok && status().Rewards.Flowers==0 && active.Count==0, "failed save awarded");
            var attempts = new Reply[8];
            Parallel.For(0,attempts.Length,i => attempts[i]=send(finish));
            Check(attempts.Count(a=>a.Ok)==1 && status().Rewards.Flowers==1 &&
                status().Sites.All(s=>s.Blocked && s.Finished && s.Seconds==6) && active.Count==2, "duplicate finish");
            engine.Tick("bilibili.com", 90);
            Check(status().Sites.First().Seconds==6 && !send(ApplyFor(status())).Ok, "charging after early stop");
            engine = new Engine(path, () => now);
            service = new Coordinator(engine, names => active = new HashSet<string>(names));
            Check(status().Rewards.EarnedToday && !send(finish).Ok && status().Sites.All(s=>s.Blocked),
                "lost early stop on restart");
            var manual = new Request { Action="grantFlower", Password=pass, Day=start.Day };
            Check(!send(manual).Ok, "double award by parent");
            now = now.AddDays(1);
            Check(!send(finish).Ok && !send(manual).Ok && !status().CanFinish, "stale day");
            engine.Tick("bilibili.com", 37);
            finish.Day = status().Day;
            var earned = send(finish);
            Check(earned.Ok && earned.Rewards.Flowers==2, "accumulation across days");
            var ask = ApplyFor(earned);
            ask.Minutes = 999;
            Check(!send(ask).Ok, "child changed terms");
            ask.Minutes = 7;
            var pending = send(ask);
            Check(pending.Ok && pending.Rewards.PendingId!=null && pending.Rewards.Flowers==2 &&
                !send(ask).Ok && pending.Sites.All(s=>s.Blocked), "request debited or released");
            var review = new Request { Action="approveReward", Id=id, PendingId=pending.Rewards.PendingId,
                Day=pending.Day, Password=Guid.NewGuid().ToString("N"), Minutes=999 };
            Check(!send(review).Ok && status().Rewards.Flowers==2 && status().Sites.First().Blocked, "bad password");
            review.Password = pass;
            review.Action = "declineReward";
            Check(send(review).Rewards.Flowers==2 && status().Rewards.PendingId==null, "decline spent flowers");
            review.Action = "approveReward";
            pending = send(ask);
            Check(!send(review).Ok, "stale approval");
            review.PendingId = pending.Rewards.PendingId;
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(!send(review).Ok && status().Rewards.Flowers==2 && status().Sites.First().Blocked,
                    "failed save spent flowers");
            var approved = send(review);
            Check(approved.Ok && approved.Rewards.Flowers==0 && approved.Rewards.PendingId==null &&
                !send(review).Ok && active.SetEquals(new[]{"video.example.org"}) &&
                approved.Sites.First().LimitSeconds == 37+7*60, "wrong site, duration or duplicate spend");
            Check(!send(finish).Ok, "stale stop after approval");
            engine.Tick("bilibili.com", 2);
            Check(send(finish).Ok && status().Rewards.Flowers==0, "second award after bonus");
            Check(send(new Request { Action="bonus", Id=id, Password=pass, Minutes=1 }).Sites.First().LimitSeconds==99,
                "manual bonus restored forfeited minutes");
            engine.Tick("bilibili.com",60);
            Check(status().Sites.First().Blocked && !status().CanFinish, "bonus boundary");
            now=now.AddDays(1);
            engine.Tick("bilibili.com",1800);
            finish.Day=status().Day;
            Check(!send(finish).Ok && status().Rewards.Flowers==0, "automatic expiry earned flower");
            manual.Day=status().Day;
            Check(send(manual).Ok && !send(manual).Ok, "manual award limit");
            settings.Deferred=true;
            settings.Goal=1;
            Check(send(settings).Ok, "deferred terms");
            pending=send(ApplyFor(status()));
            review.Day=pending.Day;
            review.PendingId=pending.Rewards.PendingId;
            settings.Minutes=4;
            Check(send(settings).Rewards.PendingId==null && !send(review).Ok && status().Rewards.Flowers==1,
                "old request survived price change");
            pending=send(ApplyFor(status()));
            review.PendingId=pending.Rewards.PendingId;
            approved=send(review);
            Check(approved.Ok && approved.Sites.First().Blocked && approved.Sites.First().ReservedMinutes==4 &&
                approved.Rewards.Flowers==0, "deferred grant opened today");
            now=now.AddDays(1);
            engine.Tick("video.example.org",3);
            Check(status().Sites.First().Bonus==0 && status().Sites.First().ReservedMinutes==4, "unrelated visit");
            now=now.AddDays(2);
            engine = new Engine(path, () => now);
            engine.Tick("bilibili.com",0);
            engine.Tick("bilibili.com",1);
            engine = new Engine(path, () => now);
            service = new Coordinator(engine, names => active = new HashSet<string>(names));
            engine.Tick("bilibili.com",1);
            var resumed=status().Sites.First();
            Check(resumed.Bonus==4 && resumed.ReservedMinutes==0 && resumed.Seconds==2, "deferred bonus lost or repeated");
            settings.Enabled=false;
            finish.Day=status().Day;
            Check(send(settings).Ok && !status().CanFinish && !send(finish).Ok && !send(ApplyFor(status())).Ok,
                "disabled rewards");
        }
    }
}
