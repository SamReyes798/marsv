using System;
using System.Collections.Generic;
using System.Linq;

namespace MarsV
{
    // Groups use the same daily counters and rewards as a standalone site, but
    // never carry a domain or appear in the browser/hosts list.
    internal static class SharedLimits
    {
        internal const string Missing="共享组已变更，请重新打开设置。";
        internal const string Members="请选择至少两个不同的网站。";
        internal const string Conflict="网站已属于其他共享组或已被删除。";
        internal const string Name="请输入 1 至 40 个字符的共享组名称。";
        internal const string Duplicate="共享组名称已存在。";

        internal static Site For(Site site,List<Site> groups)
        {
            return site.GroupId==null ? site : groups.First(g=>g.Id==site.GroupId);
        }

        internal static Site Target(LocalState data,string id)
        {
            Site site=data.Sites.Find(s=>s.Id==id);
            return site==null ? data.Groups.Find(g=>g.Id==id) : For(site,data.Groups);
        }

        internal static string Save(LocalState data,Request r)
        {
            var group=r.Id==null ? new Site { Id=Guid.NewGuid().ToString("N") } :
                data.Groups.Find(g=>g.Id==r.Id);
            if (group==null) return Missing;
            string name=(r.Name??"").Trim();
            if (!SiteRules.NameValid(name)) return Name;
            if (data.Groups.Any(g=>g!=group && String.Equals(g.Name,name,StringComparison.OrdinalIgnoreCase)))
                return Duplicate;
            if (r.Minutes<1 || r.Minutes>SiteRules.MaxMinutes) return "每日时长需为 1 至 1440 分钟。";
            if (r.Minutes>SiteRules.MaxMinutes-group.ReservedMinutes)
                return "每日额度和已预存的奖励合计不能超过 1440 分钟。";
            if (r.MemberIds==null || r.MemberIds.Length<2 || r.MemberIds.Length>SiteRules.MaxSites) return Members;
            var selected=new HashSet<string>(r.MemberIds);
            if (selected.Count!=r.MemberIds.Length) return Members;
            var members=data.Sites.Where(s=>selected.Contains(s.Id)).ToList();
            if (members.Count!=selected.Count || members.Any(s=>s.GroupId!=null && s.GroupId!=group.Id))
                return Conflict;
            if (r.Id==null)
            {
                data.Groups.Add(group);
                group.Finished=members.Any(s=>s.Finished);
            }
            group.Name=name;
            group.Minutes=r.Minutes;
            group.Bonus=Math.Min(group.Bonus,SiteRules.MaxMinutes-group.Minutes-group.ReadyMinutes);
            group.ForfeitedSeconds=Math.Min(group.ForfeitedSeconds,(group.Minutes+group.Bonus)*60);
            foreach (var s in data.Sites)
            {
                if (selected.Contains(s.Id)) s.GroupId=group.Id;
                else if (s.GroupId==group.Id) s.GroupId=null;
            }
            Recount(group,members);
            return null;
        }

        static void Recount(Site group,List<Site> members)
        {
            group.Seconds=members.Sum(s=>s.Seconds);
            group.FinishedAt=group.Finished ? group.Seconds : Math.Min(group.FinishedAt,group.Seconds);
        }

        internal static string Remove(LocalState data,string id)
        {
            var group=data.Groups.Find(g=>g.Id==id);
            if (group==null) return Missing;
            foreach (var member in data.Sites.Where(s=>s.GroupId==id)) member.GroupId=null;
            data.Groups.Remove(group);
            return null;
        }

        internal static void AfterDelete(LocalState data,string id)
        {
            if (id==null) return;
            var members=data.Sites.Where(s=>s.GroupId==id).ToList();
            if (members.Count<2) Remove(data,id);
            else Recount(data.Groups.First(g=>g.Id==id),members);
        }
    }
}
