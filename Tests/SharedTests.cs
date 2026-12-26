using System;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace MarsV
{
    internal static class SharedTests
    {
        static void Check(bool ok,string step)
        {
            if (!ok) throw new Exception("Shared limits: "+step);
        }

        internal static void Run(string path)
        {
            string secret=Guid.NewGuid().ToString("N");
            Engine.Create(path,secret);
            var now=DateTimeOffset.Now;
            var engine=new Engine(path,()=>now);
            Func<Request,Reply> send=r=>engine.Handle(r,1,19);
            Func<Reply> status=()=>send(new Request {Action="status"});
            var ticket=send(new Request {Action="settings",Password=secret}).EditTicket;
            foreach (string domain in new[]{"douyin.com","youtube.com","study.example"})
                Check(send(new Request {Action="add",EditTicket=ticket,Domain=domain,Minutes=1}).Ok,"add");
            var sites=status().Sites;
            engine.Tick("www.bilibili.com",720);
            engine.Tick("douyin.com",40);
            var wire=new JavaScriptSerializer();
            var request=wire.Deserialize<Request>(wire.Serialize(new {
                Action="saveGroup",Name="Video",Minutes=30,EditTicket=ticket,
                MemberIds=sites.Take(3).Select(s=>s.Id).ToArray()
            }));
            Check(send(request).Ok,"create a shared daily quota with three sites");
            engine.Tick("douyin.com",440);
            engine.Tick("youtube.com","live.bilibili.com",599);
            Check(status().Sites.Sum(s=>s.Seconds)==1799 && status().Sites.All(s=>!s.Blocked),"count once and ignore individual cap");
            engine.Tick("youtube.com",5);
            Check(status().Sites.Take(3).All(s=>s.Blocked) && !status().Sites.Last().Blocked &&
                status().Sites.Sum(s=>s.Seconds)==1800,"block all members together");
            string id=status().Groups.Single().Id;
            Check(!status().CanFinish && status().Groups.Single().Seconds==1800,"no early finish on empty group");
            Check(!send(new Request {Action="bonus",Id=id,Minutes=2,EditTicket=ticket}).Ok,"ticket cannot grant time");
            Check(!send(new Request {Action="removeGroup",Id=id,EditTicket=ticket}).Ok,"ticket cannot dissolve");
            Check(!send(new Request {Action="saveGroup",Name="Other",Minutes=10,EditTicket=ticket,
                MemberIds=new[]{sites[0].Id,sites[3].Id}}).Ok,"reject overlap");
            Check(!send(new Request {Action="saveGroup",Name="Other",Minutes=10,EditTicket=ticket,
                MemberIds=new[]{sites[3].Id,sites[3].Id}}).Ok,"reject duplicate");
            var service=new Coordinator(engine,keys=>{});
            var bonus=service.Dispatch(new Request {Action="bonus",Id=sites[1].Id,Minutes=2,Password=secret},1,1,1000);
            Check(bonus.Ok && bonus.Groups.Single().Bonus==2 && bonus.Sites.All(s=>!s.Blocked),"one grant per group");
            engine.Tick("youtube.com","study.example",20);
            Check(status().Groups.Single().Seconds==1820 && status().Sites.Last().Seconds==20,"different quotas");
            engine.Flush();
            engine=new Engine(path,()=>now);
            Check(status().Groups.Single().Seconds==1820 && status().Groups.Single().Bonus==2,"reload");
            Check(send(new Request {Action="finish",Day=status().Day}).Ok && status().Sites.All(s=>s.Finished),"finish");
            Check(send(new Request {Action="bonus",Id=id,Minutes=1,Password=secret}).Ok &&
                status().Groups.Single().LimitSeconds==1880 && status().Sites.Take(3).All(s=>!s.Blocked) &&
                status().Sites.Last().Blocked,"reopen only group");
            engine.Tick("douyin.com",66);
            Check(status().Groups.Single().Seconds==1880 && status().Sites.All(s=>s.Blocked),"cap after finish");
            Check(send(new Request {Action="rewardSettings",Enabled=true,Deferred=true,Password=secret,Goal=1,Minutes=4}).Ok,"terms");
            Check(send(new Request {Action="requestReward",Goal=1,Minutes=4,Deferred=true,Day=status().Day}).Ok,"request");
            Check(send(new Request {Action="approveReward",Id=id,PendingId=status().Rewards.PendingId,
                Day=status().Day,Password=secret}).Ok && status().Groups.Single().ReservedMinutes==4,"reserve");
            now=now.AddDays(1);
            Check(status().Sites.All(s=>!s.Blocked && s.Seconds==0) && status().Groups.Single().Bonus==0,"midnight");
            engine.Tick("youtube.com","douyin.com",61);
            Check(status().Groups.Single().Seconds==61 && status().Groups.Single().Bonus==4 &&
                status().Groups.Single().ReservedMinutes==0,"one deferred grant on first group visit");
            request.Id=id;
            request.EditTicket=send(new Request {Action="settings",Password=secret}).EditTicket;
            request.MemberIds=new[]{sites[0].Id,sites[1].Id};
            Check(send(request).Ok && status().Sites[2].Blocked && status().Sites[2].Minutes==1 &&
                status().Sites[2].Seconds==61,"leaving restores original limit and usage");
            request.Id=null; request.Name="Study"; request.Minutes=2;
            request.MemberIds=new[]{sites[2].Id,sites[3].Id};
            Check(send(request).Ok && status().Groups.Count==2,"second group");
            engine.Tick("live.bilibili.com","study.example",59);
            Check(status().Sites[2].Blocked && status().Sites[3].Blocked && !status().Sites[0].Blocked &&
                status().Groups[0].Seconds==59,"separate groups");
            Check(send(new Request {Action="removeGroup",Id=id,Password=secret}).Ok &&
                status().Groups.Count==1 && status().Sites[0].GroupId==null,"dissolve");
            Check(send(new Request {Action="delete",Id=sites[3].Id,Password=secret}).Ok &&
                status().Groups.Count==0 && status().Sites[2].Blocked,"no orphaned groups");
            engine=new Engine(path,()=>now);
            Check(status().Sites.Count==3 && status().Sites.All(s=>s.GroupId==null),"persist removal");

            if (Application.Current==null)
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
            }
            var panel=new Dashboard(true);
            panel.Paint(status());
            var page=(Canvas)((Viewbox)panel.Content).Child;
            Check(page.Children.OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="共享时间"),"shared settings entry");
            panel.Close();
            panel.Usage.Close();
            SharedUiTests.Run(path);
        }
    }
}
