using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace MarsV
{
    internal sealed class LocalState
    {
        public int Version { get; set; }
        public string LocaleCode { get; set; }
        public PasswordVerifier Verifier { get; set; }
        public int Failures { get; set; }
        public long LockedUntil { get; set; }
        public long PausedUntil { get; set; }
        public string Day { get; set; }
        public List<Site> Sites { get; set; }
        public List<Site> Groups { get; set; }
        public RewardState Rewards { get; set; }

        public LocalState() { Rewards = new RewardState(); LocaleCode = Locale.Chinese; Groups=new List<Site>(); }

        internal LocalState Copy()
        {
            var copy = (LocalState)MemberwiseClone();
            copy.Sites = Sites.Select(s => s.Copy()).ToList();
            copy.Groups = Groups.Select(g => g.Copy()).ToList();
            copy.Rewards = Rewards.Copy();
            return copy;
        }

        private bool Valid()
        {
            DateTime day;
            if (Version != 1 || Verifier == null || !Verifier.IsWellFormed() ||
                !Locale.Supported(LocaleCode) || Rewards == null || !Rewards.Valid() ||
                Sites == null || Sites.Count > SiteRules.MaxSites || Failures < 0 || Failures >= 5 ||
                LockedUntil < 0 || LockedUntil > DateTime.MaxValue.Ticks ||
                PausedUntil < 0 || PausedUntil > DateTime.MaxValue.Ticks ||
                !DateTime.TryParseExact(Day, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out day)) return false;
            var ids = new HashSet<string>();
            Guid id;
            if (Groups==null || Groups.Count>Sites.Count/2) return false;
            foreach (Site site in Sites.Concat(Groups))
            {
                if (site == null || !Guid.TryParseExact(site.Id, "N", out id) || !ids.Add(site.Id) ||
                    !SiteRules.NameValid(site.Name) ||
                    site.Minutes < 1 || site.Minutes > SiteRules.MaxMinutes ||
                    site.Bonus < 0 || site.Bonus > SiteRules.MaxMinutes - site.Minutes ||
                    site.FinishedAt < 0 || site.FinishedAt > site.Seconds ||
                    site.ForfeitedSeconds < 0 || site.LimitSeconds < 0 ||
                    site.ReadyMinutes < 0 || site.ReadyMinutes > site.ReservedMinutes ||
                    site.ReservedMinutes > SiteRules.MaxMinutes - site.Minutes ||
                    site.ReadyMinutes > SiteRules.MaxMinutes - site.Minutes - site.Bonus ||
                    site.Seconds < 0) return false;
            }
            if (Sites.Any(s=>s.Domain==null || s.Domain!=SiteRules.Domain(s.Domain) ||
                s.Seconds>SiteRules.MaxMinutes*60 || SiteRules.Overlaps(Sites,s,s.Domain) ||
                (s.GroupId!=null && !Groups.Any(g=>g.Id==s.GroupId)))) return false;
            foreach (var group in Groups)
            {
                var members=Sites.Where(s=>s.GroupId==group.Id).ToList();
                if (group.Domain!=null || group.GroupId!=null || members.Count<2 ||
                    members.Sum(s=>s.Seconds)!=group.Seconds) return false;
            }
            return true;
        }

        internal static LocalState Read(string file)
        {
            const string message = "本地数据损坏或格式不受支持，未重置管理员密码。";
            if (new FileInfo(file).Length > 512 * 1024) throw new InvalidDataException(message);
            string json = File.ReadAllText(file, new UTF8Encoding(false, true));
            try
            {
                var state = new JavaScriptSerializer { RecursionLimit = 12 }.Deserialize<LocalState>(json);
                if (state == null || !state.Valid()) throw new InvalidDataException(message);
                return state;
            }
            catch (ArgumentException) { throw new InvalidDataException(message); }
            catch (InvalidOperationException) { throw new InvalidDataException(message); }
            catch (FormatException) { throw new InvalidDataException(message); }
            catch (OverflowException) { throw new InvalidDataException(message); }
        }

        internal void Write(string file, bool create)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool owned = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (create) File.Move(temp, file);
                else File.Replace(temp, file, null);
            }
            finally
            {
                if (owned && File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
