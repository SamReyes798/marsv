using System;
using System.Diagnostics;
using System.Security.Cryptography;

namespace MarsV
{
    // Access is scoped to a single verified settings window. Never serialized to local state.
    internal sealed class EditorAccess
    {
        internal const int LifetimeMs = 5 * 60 * 1000;
        internal const string Expired = "编辑授权已失效，请重新输入管理员密码。";
        readonly Func<long> milliseconds;
        int session, process;
        string ticket;
        long issued;

        internal EditorAccess(Func<long> clock = null)
        {
            var timer = Stopwatch.StartNew();
            milliseconds = clock ?? (() => timer.ElapsedMilliseconds);
        }

        internal static bool IsEdit(string action) { return action == "add" || action == "edit" || action == "saveGroup"; }

        internal string Open(int sessionId, int pid)
        {
            Clear();
            if (sessionId <= 0 || pid <= 0) return null;
            byte[] bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            session = sessionId;
            process = pid;
            issued = milliseconds();
            return ticket = Convert.ToBase64String(bytes);
        }

        internal bool Accepts(string key, int sessionId, int pid)
        {
            long age = milliseconds() - issued;
            if (age < 0 || age >= LifetimeMs) Clear();
            return ticket != null && ticket == key && session == sessionId && process == pid;
        }

        internal void Clear() { ticket = null; }
    }
}
