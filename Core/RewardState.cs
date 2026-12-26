using System;
using System.Linq;

namespace MarsV
{
    // One balance and at most one outstanding request for the entire computer.
    internal sealed class RewardState
    {
        public bool Enabled { get; set; }
        public bool Deferred { get; set; }
        public int Goal { get; set; }
        public int Minutes { get; set; }
        public int Flowers { get; set; }
        public bool EarnedToday { get; set; }
        public bool FinishedToday { get; set; }
        public string PendingId { get; set; }

        public RewardState()
        {
            Enabled = Deferred = true;
            Goal = 5;
            Minutes = 10;
        }

        internal RewardState Copy() { return (RewardState)MemberwiseClone(); }

        static bool Terms(int goal, int minutes)
        {
            return goal >= 1 && goal <= 365 && minutes >= 1 && minutes <= SiteRules.MaxMinutes;
        }

        internal bool Valid()
        {
            Guid token;
            return Terms(Goal, Minutes) && Flowers >= 0 &&
                (PendingId == null || (Enabled && Flowers >= Goal && Guid.TryParseExact(PendingId,"N",out token)));
        }

        internal bool CanFinish(LocalState data)
        {
            // A previous visit that is already out of time cannot earn a flower.
            return Enabled && data.PausedUntil == 0 && data.Groups.Concat(data.Sites.Where(s=>s.GroupId==null)).Any(s =>
                !s.Finished && s.Seconds > s.FinishedAt && s.Seconds < s.LimitSeconds);
        }

        internal static string AddTime(Site site, int minutes)
        {
            if (minutes < 1 || minutes > SiteRules.MaxMinutes - site.Minutes - site.Bonus - site.ReadyMinutes)
                return "请填写正整数，今日总时长（含已预存奖励）不能超过 1440 分钟。";
            // Preserve measured usage. Reopening a finished site grants exactly the
            // authorized interval, without restoring the time voluntarily given up.
            if (site.Finished)
            {
                site.ForfeitedSeconds = Math.Max(0, (site.Minutes + site.Bonus) * 60 - site.Seconds);
                site.Finished = false;
            }
            site.Bonus += minutes;
            return null;
        }

        string Earn()
        {
            if (EarnedToday) return "今天已经得到一朵小红花了。";
            if (Flowers == Int32.MaxValue) return "小红花已满，请先兑换。";
            EarnedToday = true;
            Flowers++;
            return null;
        }

        internal string Apply(LocalState data, Request request)
        {
            if (request.Action == "rewardSettings")
            {
                if (!Terms(request.Goal, request.Minutes))
                    return "请设置 1 至 365 朵小红花，奖励时长为 1 至 1440 分钟。";
                if (Enabled != request.Enabled || Goal != request.Goal ||
                    Minutes != request.Minutes || Deferred != request.Deferred) PendingId = null;
                Enabled = request.Enabled;
                Deferred = request.Deferred;
                Goal = request.Goal;
                Minutes = request.Minutes;
                return null;
            }
            if (!Enabled) return "成长奖励已关闭。";
            if (request.Day != data.Day) return "日期已变更，请刷新后再试。";
            switch (request.Action)
            {
                case "finish":
                    if (!CanFinish(data)) return "当前没有可以提前结束的观看。";
                    foreach (Site site in data.Sites.Concat(data.Groups))
                    {
                        site.Finished = true;
                        site.FinishedAt = site.Seconds;
                    }
                    FinishedToday = true;
                    return EarnedToday ? null : Earn();
                case "grantFlower":
                    return Earn();
                case "requestReward":
                    if (request.Goal != Goal || request.Minutes != Minutes || request.Deferred != Deferred)
                        return "兑换条件有变化，请重新确认。";
                    if (data.Sites.Count == 0) return "暂时没有可以加时的网站。";
                    if (PendingId != null) return "已申请，正在等待家长确认。";
                    if (Flowers < Goal) return "小红花还没有集齐。";
                    PendingId = Guid.NewGuid().ToString("N");
                    return null;
                case "approveReward":
                case "declineReward":
                    if (PendingId == null || PendingId != request.PendingId)
                        return "申请已处理或已变更，请刷新后重试。";
                    if (request.Action == "approveReward")
                    {
                        Site target = SharedLimits.Target(data,request.Id);
                        if (target == null) return "这个网站已不存在。";
                        if (Flowers < Goal) return "小红花不足。";
                        if (Deferred)
                        {
                            if (Minutes > SiteRules.MaxMinutes - target.Minutes - target.ReservedMinutes)
                                return "加上预存奖励将超过 1440 分钟，请选择其他网站。";
                            target.ReservedMinutes += Minutes;
                        }
                        else
                        {
                            if (target.Seconds > target.LimitSeconds)
                                return "今天的使用时长已超出额度，请先调整网站限额。";
                            string error = AddTime(target, Minutes);
                            if (error != null) return error;
                        }
                        Flowers -= Goal;
                    }
                    PendingId = null;
                    return null;
                default:
                    return "不支持此操作。";
            }
        }
    }
}
