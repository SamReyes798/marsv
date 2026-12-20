using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace MarsV
{
    // One local request, no GUI, no automatic installation, service start or retry.
    internal static class ParentBonus
    {
        internal const int Success=0, BadArguments=20, NotInstalled=21, Stopped=22,
            BadInput=23, Unavailable=24, NoUniqueSite=25, Refused=26, SavedWithWarning=27;
        const int StandardInput=-10, Pipe=3;

        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int id);
        [DllImport("kernel32.dll")] static extern int GetFileType(IntPtr handle);

        internal static int Run(string[] args)
        {
            try
            {
                if (!String.Equals(Assembly.GetExecutingAssembly().Location,Setup.Exe,
                    StringComparison.OrdinalIgnoreCase) || !Setup.Installed) return NotInstalled;
                if (!Setup.Running) return Stopped;
                // Reject interactive input, files and missing standard handles.
                if (GetFileType(GetStdHandle(StandardInput))!=Pipe) return BadInput;
                using (var input=Console.OpenStandardInput())
                    return Run(args,input,Channel.Send);
            }
            catch (Exception) { return Unavailable; }
        }

        internal static int Run(string[] args, Stream input, Func<Request,Reply> send)
        {
            int minutes;
            if (args==null || args.Length!=3 || args[0]!="--bonus" ||
                !Int32.TryParse(args[2],NumberStyles.None,CultureInfo.InvariantCulture,out minutes) ||
                minutes<1 || minutes>SiteRules.MaxMinutes) return BadArguments;
            string domain=SiteRules.Domain(args[1]);
            if (domain==null) return BadArguments;
            if (input==null || !input.CanRead) return BadInput;

            var change=new Request { Action="bonus", Minutes=minutes };
            try
            {
                // Close stdin after writing. A sender that leaves the pipe open cannot hold us indefinitely.
                var read=Task.Run(()=>ReadLine(input));
                if (!read.Wait(TimeSpan.FromSeconds(5)) || read.Result==null) return BadInput;
                Reply status=send(new Request { Action="status" });
                if (status==null || !status.Ok || status.Sites==null) return Unavailable;
                var matches=status.Sites.Where(site=>site.Domain==domain).Take(2).ToList();
                if (matches.Count!=1 || String.IsNullOrEmpty(matches[0].Id)) return NoUniqueSite;

                change.Id=matches[0].Id;
                change.Password=read.Result;
                Reply result=send(change);
                if (result==null || result.Sites==null) return Unavailable;
                if (!result.Ok) return Refused;
                return String.IsNullOrEmpty(result.Warning) ? Success : SavedWithWarning;
            }
            catch (Exception) { return Unavailable; }
            finally { change.Password=null; }
        }

        private static string ReadLine(Stream input)
        {
            // At most 128 UTF-16 code units, UTF-8 BOM, CRLF and one overflow byte.
            var bytes=new byte[128*3+3+2+1];
            try
            {
                int count=0;
                while (count<bytes.Length)
                {
                    int size=input.Read(bytes,count,bytes.Length-count);
                    if (size==0) break;
                    count+=size;
                }
                if (count==bytes.Length) return null;
                int offset=count>=3 && bytes[0]==0xef && bytes[1]==0xbb && bytes[2]==0xbf ? 3 : 0;
                if (count>offset && bytes[count-1]=='\n') count--;
                if (count>offset && bytes[count-1]=='\r') count--;
                for (int i=offset;i<count;i++)
                    if (bytes[i]=='\r' || bytes[i]=='\n' || bytes[i]==0) return null;
                var value=new UTF8Encoding(false,true).GetString(bytes,offset,count-offset);
                return value.Length==0 || value.Length>128 ? null : value;
            }
            catch (DecoderFallbackException) { return null; }
            catch (IOException) { return null; }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }
    }
}
