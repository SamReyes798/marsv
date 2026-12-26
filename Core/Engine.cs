using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MarsV
{
    internal sealed class Engine
    {
        private const string FileName = "state.json";
        private const string WriteFailed = "无法写入本地数据，请检查磁盘空间和目录权限。";
        private readonly object gate = new object();
        private readonly string file;
        private readonly Func<DateTimeOffset> clock;
        private readonly EditorAccess editor;
        private LocalState state;
        private string activeId;
        private int unsavedSeconds;
        private bool needsSave;
        private bool writeError;

        internal Engine(string directory) : this(directory, () => DateTimeOffset.Now) { }

        internal Engine(string directory, Func<DateTimeOffset> clock, Func<long> milliseconds = null)
        {
            editor = new EditorAccess(milliseconds);
            this.clock = clock;
            file = Path.Combine(directory, FileName);
            state = LocalState.Read(file);
            Advance(clock());
        }

        internal static void Create(string directory, string password, string localeCode = Locale.Chinese)
        {
            if (!Locale.Supported(localeCode)) throw new ArgumentException("不支持此语言。");
            string target = Path.Combine(directory, FileName);
            if (File.Exists(target)) throw new IOException("已设置管理员密码，不能重复初始化。");
            var initial = new LocalState {
                Version = 1,
                LocaleCode = localeCode,
                Verifier = PasswordVerifier.Create(password),
                Day = DayOf(DateTimeOffset.Now),
                Sites = new List<Site> {
                    new Site { Id = Guid.NewGuid().ToString("N"), Name = "哔哩哔哩",
                               Domain = "bilibili.com", Minutes = 30 }
                }
            };
            initial.Write(target, true);
        }

        internal static bool Matches(string host, string domain)
        {
            host = SiteRules.Domain(host);
            domain = SiteRules.RuleDomain(domain);
            return host != null && domain != null && SiteRules.Contains(host, domain);
        }

        private static string DayOf(DateTimeOffset now)
        {
            return now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        private static int Remaining(long utcTicks, DateTimeOffset now)
        {
            return (int)Math.Min(Int32.MaxValue, Math.Ceiling(
                Math.Max(0, utcTicks - now.UtcTicks) / (double)TimeSpan.TicksPerSecond));
        }

        private static bool Exhausted(Site site)
        {
            return site.Finished || site.Seconds >= site.LimitSeconds;
        }

        // Only move the quota date forward. Rewinding the local clock cannot replenish a limit.
        private void Advance(DateTimeOffset now)
        {
            string day = DayOf(now);
            if (String.CompareOrdinal(day, state.Day) > 0)
            {
                state.Day = day;
                state.Rewards.EarnedToday = false;
                state.Rewards.FinishedToday = false;
                foreach (var site in state.Sites.Concat(state.Groups))
                {
                    site.Seconds = 0;
                    site.Bonus = 0;
                    site.Finished = false;
                    site.FinishedAt = site.ForfeitedSeconds = 0;
                    site.ReadyMinutes = site.ReservedMinutes;
                }
                activeId = null;
                needsSave = true;
            }
            if (state.PausedUntil > 0 && state.PausedUntil <= now.UtcTicks)
            {
                state.PausedUntil = 0;
                needsSave = true;
            }
            if (needsSave) Save(state);
        }

        // The host runs one monotonic clock for the whole PC. Browser reports carry no duration.
        internal void Tick(string host, int elapsedSeconds)
        {
            Tick(host, null, elapsedSeconds);
        }

        internal void Tick(string host, string pictureHost, int elapsedSeconds)
        {
            lock (gate)
            {
                var now = clock();
                Advance(now);
                activeId = null;
                if (state.PausedUntil != 0 || elapsedSeconds < 0) return;
                string front = SiteRules.Domain(host);
                string picture = SiteRules.Domain(pictureHost);
                if (front == null && picture == null) return;

                // Attribute a shared second to the foreground site first. A separate
                // picture-in-picture budget can still run at the same time.
                bool reachedLimit = false;
                var frontSite=front==null ? null : state.Sites.Find(s=>SiteRules.Contains(front,s.Domain));
                var floating=picture==null ? null : state.Sites.Find(s=>SiteRules.Contains(picture,s.Domain));
                Site counted=null;
                foreach (Site member in new[]{frontSite,floating})
                {
                    if (member==null) continue;
                    var site=SharedLimits.For(member,state.Groups);
                    if (site==counted) continue;
                    counted=site;
                    if (site.Finished) continue;
                    // A skipped day never spends a deferred reward. Apply it to the
                    // first real visit on a later date, once, in the same saved record.
                    if (elapsedSeconds > 0 && site.ReadyMinutes > 0)
                    {
                        site.Bonus += site.ReadyMinutes;
                        site.ReservedMinutes -= site.ReadyMinutes;
                        site.ReadyMinutes = 0;
                        needsSave = true;
                    }
                    if (Exhausted(site)) continue;
                    int remaining = site.LimitSeconds - site.Seconds;
                    int used = Math.Min(remaining, elapsedSeconds);
                    site.Seconds += used;
                    if (site!=member) member.Seconds+=used;
                    unsavedSeconds += used;
                    if (Exhausted(site)) reachedLimit = true;
                    else if (activeId == null) activeId = member.Id;
                }
                if (needsSave || unsavedSeconds >= 5 || reachedLimit) Save(state);
            }
        }

        // On a failed save keep consumed time and failed attempts, but never apply a change
        // that the parent would lose on restart.
        private bool Save(LocalState candidate)
        {
            try { candidate.Write(file, false); writeError = false; }
            catch (IOException) { writeError = true; }
            catch (UnauthorizedAccessException) { writeError = true; }
            if (writeError)
            {
                needsSave = true;
                return false;
            }
            state = candidate;
            needsSave = false;
            unsavedSeconds = 0;
            return true;
        }

        internal void Flush()
        {
            lock (gate)
            {
                if ((needsSave || unsavedSeconds > 0) && !Save(state))
                    throw new IOException(WriteFailed);
            }
        }

        internal Reply Handle(Request request)
        {
            return Handle(request, 0, 0);
        }

        internal Reply Handle(Request request, int session, int pid)
        {
            lock (gate)
            {
                var now = clock();
                Advance(now);
                if (request == null) return Snapshot(now, "请求无效。");
                if (request.Action == "status") return Snapshot(now, null);
                if (request.Action == "closeSettings")
                {
                    if (editor.Accepts(request.EditTicket, session, pid)) editor.Clear();
                    return new Reply { Ok = true };
                }
                // Neither child command can change terms, issue extra time or
                // reset a parent's failed password attempts.
                if (request.Action == "finish" || request.Action == "requestReward")
                {
                    var child = state.Copy();
                    string reason = child.Rewards.Apply(child, request);
                    if (reason != null) return Snapshot(now, reason);
                    if (!Save(child)) return Snapshot(now, WriteFailed);
                    if (request.Action == "finish") activeId = null;
                    return Snapshot(now, null);
                }
                int wait = Remaining(state.LockedUntil, now);
                if (wait > 0) return Snapshot(now, "请在 " + wait + " 秒后重试。");
                bool editing = EditorAccess.IsEdit(request.Action);
                bool useTicket = editing && !String.IsNullOrEmpty(request.EditTicket);
                if (useTicket && !editor.Accepts(request.EditTicket, session, pid))
                    return new Reply { EditExpired = true, Error = EditorAccess.Expired };
                if (!useTicket && !state.Verifier.Verify(request.Password))
                {
                    state.Failures++;
                    if (state.Failures >= 5)
                    {
                        editor.Clear();
                        state.LockedUntil = now.AddSeconds(60).UtcTicks;
                        state.Failures = 0;
                    }
                    Save(state);
                    return Snapshot(now, state.Failures == 0 ? "密码错误，请在 60 秒后重试。" : "管理员密码不正确。");
                }
                var candidate = state.Copy();
                if (!useTicket)
                {
                    candidate.Failures = 0;
                    candidate.LockedUntil = 0;
                }
                string error = Apply(candidate, request, now);
                if (error != null) return Snapshot(now, error);
                if (!Save(candidate)) return Snapshot(now, WriteFailed);
                if (request.Action == "password" || request.Action == "exit" || request.Action == "uninstall")
                    editor.Clear();
                if (state.PausedUntil != 0 || !state.Sites.Any(s => s.Id == activeId && !Exhausted(SharedLimits.For(s,state.Groups))))
                    activeId = null;
                var result = Snapshot(now, null);
                if (request.Action == "settings" || (editing && !useTicket))
                    result.EditTicket = editor.Open(session, pid);
                return result;
            }
        }

        private static string Apply(LocalState candidate, Request request, DateTimeOffset now)
        {
            switch (request.Action)
            {
                case "language":
                    if (!Locale.Supported(request.LocaleCode)) return "不支持此语言。";
                    candidate.LocaleCode = request.LocaleCode;
                    break;
                case "rewardSettings":
                case "grantFlower":
                case "approveReward":
                case "declineReward":
                    return candidate.Rewards.Apply(candidate, request);
                case "add":
                case "edit":
                    return SiteRules.Save(candidate.Sites, request);
                case "saveGroup":
                    return SharedLimits.Save(candidate,request);
                case "removeGroup":
                    return SharedLimits.Remove(candidate,request.Id);
                case "bonus":
                    Site target=SharedLimits.Target(candidate,request.Id);
                    return target==null ? "这个网站已不存在。" : RewardState.AddTime(target,request.Minutes);
                case "delete":
                    Site site = candidate.Sites.Find(s => s.Id == request.Id);
                    if (site == null) return "这个网站已不存在。";
                    candidate.Sites.Remove(site);
                    SharedLimits.AfterDelete(candidate,site.GroupId);
                    if (candidate.Sites.Count == 0) candidate.Rewards.PendingId = null;
                    break;
                case "pause":
                    if (request.Minutes < 1 || request.Minutes > SiteRules.MaxMinutes)
                        return "暂停时长需为 1 至 1440 分钟。";
                    candidate.PausedUntil = now.AddMinutes(request.Minutes).UtcTicks;
                    break;
                case "resume":
                    candidate.PausedUntil = 0;
                    break;
                case "password":
                    if (!PasswordVerifier.Valid(request.NewPassword))
                        return "新密码需要 8 至 128 个字符，不能全为空格。";
                    candidate.Verifier = PasswordVerifier.Create(request.NewPassword);
                    break;
                case "settings":
                case "exit":
                case "uninstall":
                    break; // Authorization only. The caller owns service and UI lifecycles.
                default:
                    return "不支持此操作。";
            }
            return null;
        }

        private Reply Snapshot(DateTimeOffset now, string error)
        {
            var result = new Reply {
                LocaleCode = state.LocaleCode,
                Sites = state.Sites.Select(s => s.Copy()).ToList(),
                Groups = state.Groups.Select(g=>g.Copy()).ToList(),
                Rewards = state.Rewards.Copy(),
                Day = state.Day,
                CanFinish = state.Rewards.CanFinish(state),
                Ok = error == null,
                Error = error,
                ActiveId = activeId,
                PauseSeconds = Remaining(state.PausedUntil, now)
            };
            foreach (Site s in result.Groups.Concat(result.Sites))
            {
                var budget=result.LimitFor(s);
                s.Blocked=result.PauseSeconds==0 && Exhausted(budget);
                s.Finished=budget.Finished;
                s.FinishedAt=budget.FinishedAt;
            }
            if (writeError) result.Warning = WriteFailed;
            else if (String.CompareOrdinal(state.Day, DayOf(now)) > 0)
                result.Warning = "系统日期早于上次使用日期，今日额度暂不重置。";
            return result;
        }
    }
}
