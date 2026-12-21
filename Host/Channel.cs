using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace MarsV
{
    // Local, length-prefixed protocol. Both ends check the peer before trusting data.
    internal static class Channel
    {
        const string Name = "MarsV.Control.1";
        [DllImport("kernel32.dll")] internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle p, out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle p, out int pid);
        [DllImport("advapi32.dll", SetLastError=true)]
        static extern bool QueryServiceStatusEx(IntPtr service, int level,
            [Out] byte[] status, int size, out int needed);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string database, int access);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr manager, string name, int access);
        [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);

        static bool IsService(NamedPipeClientStream pipe)
        {
            int pid, needed;
            byte[] status = new byte[36];
            IntPtr manager = OpenSCManager(null, null, 1);
            if (manager == IntPtr.Zero) return false;
            IntPtr h = OpenService(manager, Setup.Name, 4); // SERVICE_QUERY_STATUS only
            try
            {
                return h != IntPtr.Zero && GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid) && pid > 0 &&
                    QueryServiceStatusEx(h, 0, status, status.Length, out needed) &&
                    pid == BitConverter.ToInt32(status, 28);
            }
            finally
            {
                if (h != IntPtr.Zero) CloseServiceHandle(h);
                CloseServiceHandle(manager);
            }
        }

        internal static Reply Send(Request request)
        {
            try
            {
                using (var pipe = Connect(Name))
                {
                    pipe.Connect(1600);
                    if (!IsService(pipe)) throw new UnauthorizedAccessException();
                    Write(pipe, request);
                    return Read<Reply>(pipe, 131072, 15000);
                }
            }
            catch (Exception)
            {
                return new Reply { Error = "无法连接本机保护服务，请检查服务状态后重试。" };
            }
        }

        internal static NamedPipeClientStream Connect(string name)
        {
            return new NamedPipeClientStream(".",name,PipeAccessRights.ReadWrite |
                PipeAccessRights.Synchronize, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification, HandleInheritability.None);
        }

        internal static NamedPipeServerStream Listen(string name=Name)
        {
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(Rule(WellKnownSidType.NetworkSid, PipeAccessRights.FullControl, AccessControlType.Deny));
            acl.AddAccessRule(Rule(WellKnownSidType.LocalSystemSid, PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(Rule(WellKnownSidType.InteractiveSid, PipeAccessRights.ReadWrite |
                PipeAccessRights.Synchronize, AccessControlType.Allow));
            return new NamedPipeServerStream(name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 131072, 8192, acl);
        }

        internal static bool WaitForClient(NamedPipeServerStream server, CancellationToken quit)
        {
            // The framework owns the native completion event. Let cancellation finish
            // before the listener disposes the pipe, including when no client connects.
            try { server.WaitForConnectionAsync(quit).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { if (!quit.IsCancellationRequested) throw; }
            return !quit.IsCancellationRequested;
        }

        static PipeAccessRule Rule(WellKnownSidType sid, PipeAccessRights access, AccessControlType type)
        {
            return new PipeAccessRule(new SecurityIdentifier(sid, null), access, type);
        }

        internal static int ClientSession(NamedPipeServerStream pipe)
        {
            int pid;
            return ClientSession(pipe,out pid);
        }

        internal static int ClientSession(NamedPipeServerStream pipe,out int pid)
        {
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out pid)) return -1;
            using (Process client = Process.GetProcessById(pid))
            {
                if (client.SessionId == 0 || !String.Equals(client.MainModule.FileName, Setup.Exe,
                    StringComparison.OrdinalIgnoreCase)) return -1;
                return client.SessionId;
            }
        }

        internal static void Write<T>(Stream stream, T packet)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(packet));
            byte[] len = BitConverter.GetBytes(bytes.Length);
            stream.Write(len, 0, 4);
            stream.Write(bytes, 0, bytes.Length);
        }

        internal static T Read<T>(Stream stream, int limit, int timeout)
        {
            int size = BitConverter.ToInt32(Fill(stream, 4, timeout), 0);
            if (size < 2 || size > limit) throw new InvalidDataException();
            string json = Encoding.UTF8.GetString(Fill(stream, size, timeout));
            return new JavaScriptSerializer { MaxJsonLength=limit, RecursionLimit=8 }.Deserialize<T>(json);
        }

        static byte[] Fill(Stream stream, int count, int timeout)
        {
            var bytes = new byte[count];
            var clock = Stopwatch.StartNew();
            int offset = 0;
            while (offset < count)
            {
                var read = stream.ReadAsync(bytes, offset, count-offset);
                int remaining = Math.Max(0, timeout - (int)clock.ElapsedMilliseconds);
                if (!read.IsCompleted && Task.WaitAny(new Task[] { read }, remaining) < 0)
                {
                    // Both endpoints close this single-request pipe on timeout. A late
                    // completion must still run EndRead and own its event until then.
                    read.ContinueWith(t => GC.KeepAlive(t.Exception), CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    throw new TimeoutException();
                }
                int n = read.GetAwaiter().GetResult();
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            return bytes;
        }
    }
}
