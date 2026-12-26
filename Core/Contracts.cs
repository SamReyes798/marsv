using System.Collections.Generic;

namespace MarsV
{
    internal static class Locale
    {
        internal const string Chinese = "zh-CN", English = "en-US";
        internal static bool Supported(string code) { return code == Chinese || code == English; }
    }

    internal sealed class Site
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Domain { get; set; }
        public string GroupId { get; set; }
        public int Minutes { get; set; }
        public int Bonus { get; set; }
        public int Seconds { get; set; }
        public bool Blocked { get; set; }
        public bool Finished { get; set; }
        public int FinishedAt { get; set; }
        public int ForfeitedSeconds { get; set; }
        public int ReservedMinutes { get; set; }
        public int ReadyMinutes { get; set; }
        internal int LimitSeconds { get { return (Minutes + Bonus) * 60 - ForfeitedSeconds; } }

        internal Site Copy() { return (Site)MemberwiseClone(); }
    }

    internal sealed class Request
    {
        public string[] MemberIds { get; set; }
        public string Action { get; set; }
        public string EditTicket { get; set; }
        public string LocaleCode { get; set; }
        public string Password { get; set; }
        public string NewPassword { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Domain { get; set; }
        public string PictureDomain { get; set; }
        public int Minutes { get; set; }
        public string Day { get; set; }
        public int Goal { get; set; }
        public bool Enabled { get; set; }
        public bool Deferred { get; set; }
        public string PendingId { get; set; }
    }

    internal sealed class Reply
    {
        public Reply() { Groups = new List<Site>(); }
        public List<Site> Groups { get; set; }
        internal Site LimitFor(Site site) { return SharedLimits.For(site,Groups); }
        public bool Ok { get; set; }
        public string EditTicket { get; set; }
        public bool EditExpired { get; set; }
        public string LocaleCode { get; set; }
        public string Error { get; set; }
        public List<Site> Sites { get; set; }
        public int PauseSeconds { get; set; }
        public string ActiveId { get; set; }
        public string Warning { get; set; }
        public RewardState Rewards { get; set; }
        public string Day { get; set; }
        public bool CanFinish { get; set; }
    }
}
