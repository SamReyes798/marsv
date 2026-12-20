using System;
using System.IO;
using System.Linq;
using System.Text;

namespace MarsV
{
    internal static class ParentBonusTests
    {
        private static void Check(bool condition,string reason)
        {
            if (!condition) throw new Exception("Parent bonus: "+reason);
        }

        internal static void Run(string directory)
        {
            string[] args={"--bonus","bilibili.com","1"};
            string secret=" "+Guid.NewGuid().ToString("N")+"中文 ";
            Engine.Create(directory,secret);
            var engine=new Engine(directory);
            engine.Tick(args[1],1800);
            int calls=0;
            Request last=null;
            Func<Request,Reply> send=request=>
            {
                calls++;
                last=request;
                return engine.Handle(request);
            };
            Func<string[],string,int> invoke=(command,line)=>
            {
                using (var input=new MemoryStream(Encoding.UTF8.GetBytes(line)))
                    return ParentBonus.Run(command,input,send);
            };
            foreach (string text in new[]{"","\r\n",secret+"\n\n",secret+"\n"+secret,
                secret+"\0",new string('一',129)})
                Check(invoke(args,text)==ParentBonus.BadInput,"malformed input accepted");
            using (var malformed=new MemoryStream(new byte[]{0xc3,0x28}))
                Check(ParentBonus.Run(args,malformed,send)==ParentBonus.BadInput,"invalid UTF-8");
            Check(ParentBonus.Run(args,null,send)==ParentBonus.BadInput,"missing input");
            Check(invoke(new[]{args[0],args[1],args[2],Guid.NewGuid().ToString("N")},"")==ParentBonus.BadArguments,
                "accepted extra argument");
            foreach (string text in new[]{"-1","0","1.2","1441","2147483648"})
                Check(invoke(new[]{args[0],args[1],text},secret)==ParentBonus.BadArguments,"bad minutes");
            Check(calls==0,"invalid call contacted server");

            Check(invoke(new[]{args[0],"live.bilibili.com",args[2]},secret)==ParentBonus.NoUniqueSite &&
                calls==1 && last.Action=="status" && last.Password==null,"matched subdomain or leaked password");
            Check(invoke(args,Guid.NewGuid().ToString("N"))==ParentBonus.Refused &&
                engine.Handle(new Request { Action="status" }).Sites.Single().Blocked,"wrong password changed limit");
            Check(invoke(args,"\uFEFF"+secret+"\r\n")==ParentBonus.Success,"UTF-8 CRLF");
            Check(last.Action=="bonus" && last.Password==null,"retained password");
            Check(invoke(args,Guid.NewGuid().ToString("N"))==ParentBonus.Refused,"reused prior authorization");
            var saved=new Engine(directory).Handle(new Request { Action="status" }).Sites.Single();
            Check(saved.Bonus==1 && !saved.Blocked && saved.Minutes==30,"incorrect saved quota");

            var status=engine.Handle(new Request { Action="status" });
            status.Sites.Add(saved);
            using (var input=new MemoryStream(Encoding.UTF8.GetBytes(secret)))
                Check(ParentBonus.Run(args,input,r=>status)==ParentBonus.NoUniqueSite,"ambiguous match");
            using (var input=new MemoryStream(Encoding.UTF8.GetBytes(secret)))
                Check(ParentBonus.Run(args,input,r=>new Reply())==ParentBonus.Unavailable,"IPC error");
        }
    }
}
