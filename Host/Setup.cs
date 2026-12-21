using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;

namespace MarsV
{
    // Only the elevated installer/remover uses the mutating methods in this class.
    internal static class Setup
    {
        internal const string Name = "MarsVGuard";
        private const string Product = "MarsV";
        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MarsV";
        private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\" + Name;
        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Product);
        internal static readonly string Exe = Path.Combine(Folder, "MarsV.exe");
        internal static readonly string Data = Path.Combine(Folder, "State");
        private static readonly string StateFile = Path.Combine(Data, "state.json");
        private static readonly string Shortcut = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MarsV.lnk");
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
        private static readonly string ServiceCommand = Command("--service");
        private static readonly string TrayCommand = Command("--tray");
        private static readonly string UninstallCommand = Command("--remove");

        private static string Command(string flag) { return "\"" + Exe + "\" " + flag; }

        internal static bool Elevated
        {
            get
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        internal static bool Installed
        {
            get { using (var key = Registry.LocalMachine.OpenSubKey(ServiceKey)) return key != null; }
        }

        internal static bool Running
        {
            get
            {
                using (var service = new ServiceController(Name))
                {
                    try { return service.Status == ServiceControllerStatus.Running; }
                    catch (InvalidOperationException) { return false; }
                }
            }
        }

        private static void RequireElevation()
        {
            if (!Elevated) throw new UnauthorizedAccessException("请先完成 Windows 管理员授权。");
            if (!Environment.Is64BitProcess || !Path.IsPathRooted(Folder))
                throw new InvalidOperationException("无法使用 64 位 Program Files 目录。");
        }

        private static void CheckLocation(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装目录含链接，已取消操作。");
        }

        private static void CheckService()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(ServiceKey))
            {
                if (key == null || !String.Equals(key.GetValue("ImagePath", null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                    ServiceCommand, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("未找到与安装目录匹配的 MarsV 服务。");
            }
        }

        internal static void Install(string password, string localeCode)
        {
            RequireElevation();
            if (!PasswordVerifier.Valid(password)) throw new ArgumentException("请设置 8 至 128 个字符的密码。");
            if (Installed) throw new InvalidOperationException("MarsV 服务已存在，不能重复安装。");
            using (var run = Registry.LocalMachine.OpenSubKey(RunKey))
            using (var app = Registry.LocalMachine.OpenSubKey(UninstallKey))
                if (app != null || (run != null && run.GetValue(Product) != null))
                    throw new InvalidOperationException("已有同名安装记录或启动项，未覆盖原有设置。");

            // CreateDirectoryW fails if anything already occupies this path. No merging with
            // old installations or inherited user-controlled directory contents.
            if (!CreateDirectory(Folder, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 183) throw new IOException("MarsV 安装目录已存在，请检查旧版文件或重启后再试。");
                throw new Win32Exception(error);
            }
            var undo = new Stack<Action>();
            undo.Push(() => DeleteEmpty(Folder));
            try
            {
                CheckLocation(Folder);
                var acl = new DirectorySecurity();
                acl.SetAccessRuleProtection(true, false);
                foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
                    acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null),
                        FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None, AccessControlType.Allow));
                Directory.CreateDirectory(Data, acl);
                undo.Push(() => DeleteEmpty(Data));
                CheckLocation(Data);
                Engine.Create(Data, password, localeCode);
                undo.Push(() => File.Delete(StateFile));
                File.Copy(Assembly.GetExecutingAssembly().Location, Exe, false);
                undo.Push(() => File.Delete(Exe));
                File.SetAttributes(Exe, FileAttributes.Normal);
                RegisterApp(undo);
                RegisterService(true);
                undo.Push(RollbackService);
                Start();
            }
            catch (Exception problem)
            {
                bool incomplete = false;
                foreach (var revert in undo)
                {
                    try { revert(); }
                    catch
                    {
                        incomplete = true;
                        // Preserve the executable and registration if service rollback failed.
                        if (revert == (Action)RollbackService) break;
                    }
                }
                if (incomplete) throw new IOException("安装中断，未能完整撤销，请检查 MarsV 安装目录。", problem);
                throw;
            }
        }

        private static void RegisterApp(Stack<Action> undo)
        {
            using (var run = Registry.LocalMachine.CreateSubKey(RunKey))
            {
                run.SetValue(Product, TrayCommand);
                undo.Push(RemoveRun);
            }
            using (var app = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                undo.Push(() => RemoveRegistration(true));
                app.SetValue("UninstallString", UninstallCommand);
                app.SetValue("DisplayName", Product);
                app.SetValue("DisplayVersion", typeof(Setup).Assembly.GetName().Version.ToString(3));
                app.SetValue("DisplayIcon", "\"" + Exe + "\",0");
                app.SetValue("InstallLocation", Folder);
                app.SetValue("NoModify", 1);
                app.SetValue("NoRepair", 1);
                if (Path.IsPathRooted(Shortcut) && !File.Exists(Shortcut) && !Directory.Exists(Shortcut))
                {
                    // The Start menu is optional on managed systems with Windows Script Host disabled.
                    try
                    {
                        var type = Type.GetTypeFromProgID("WScript.Shell");
                        if (type == null) return;
                        dynamic shell = Activator.CreateInstance(type);
                        dynamic link = shell.CreateShortcut(Shortcut);
                        link.TargetPath = Exe;
                        link.WorkingDirectory = Folder;
                        link.Description = "MarsV 网站时间管理";
                        link.Save();
                        undo.Push(RemoveShortcut);
                        app.SetValue("MarsVShortcut", 1);
                    }
                    catch (COMException) { }
                }
            }
        }

        internal static void Start()
        {
            RequireElevation();
            CheckService();
            CheckLocation(Folder);
            CheckLocation(Exe);
            using (var service = new ServiceController(Name))
            {
                if (service.Status == ServiceControllerStatus.StopPending)
                    service.WaitForStatus(ServiceControllerStatus.Stopped, Timeout);
                if (service.Status == ServiceControllerStatus.Stopped) service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, Timeout);
            }
        }

        private static void RollbackService()
        {
            CheckService();
            using (var service = new ServiceController(Name))
            {
                if (service.Status == ServiceControllerStatus.Running) service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, Timeout);
            }
            RegisterService(false);
        }

        // The caller obtains a successful "uninstall" response from the service first.
        // Never force-stop the service here. It must have saved data and reverted its rules.
        internal static void Remove()
        {
            RequireElevation();
            if (!String.Equals(Assembly.GetExecutingAssembly().Location, Exe, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请从已安装的 MarsV 中卸载。");
            CheckService();
            CheckLocation(Folder);
            CheckLocation(Exe);
            CheckLocation(Data);
            CheckLocation(StateFile);
            using (var service = new ServiceController(Name))
                service.WaitForStatus(ServiceControllerStatus.Stopped, Timeout);
            RegisterService(false);
            RemoveRun();
            RemoveRegistration(false);
            File.Delete(StateFile);
            DeleteEmpty(Data);
            // The running uninstaller is the installed image. The system can release it at boot.
            const int DelayUntilReboot = 4;
            if (!MoveFileEx(Exe, null, DelayUntilReboot) || !MoveFileEx(Folder, null, DelayUntilReboot))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "请在退出后检查 MarsV 安装目录中的残留文件。");
        }

        private static void DeleteEmpty(string folder)
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder, false);
        }

        private static void RemoveRun()
        {
            using (var run = Registry.LocalMachine.OpenSubKey(RunKey, true))
                if (run != null && TrayCommand == run.GetValue(Product) as string) run.DeleteValue(Product, false);
        }

        private static void RemoveShortcut()
        {
            if (!File.Exists(Shortcut)) return;
            try
            {
                var type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null) return;
                dynamic shell = Activator.CreateInstance(type);
                dynamic link = shell.CreateShortcut(Shortcut);
                if (String.Equals((string)link.TargetPath, Exe, StringComparison.OrdinalIgnoreCase))
                    File.Delete(Shortcut);
            }
            catch (COMException) { }
        }

        private static void RemoveRegistration(bool rollback)
        {
            using (var app = Registry.LocalMachine.OpenSubKey(UninstallKey, true))
            {
                if (app == null || (!rollback && UninstallCommand != app.GetValue("UninstallString") as string)) return;
                if (!rollback && Object.Equals(app.GetValue("MarsVShortcut"), 1)) RemoveShortcut();
                foreach (string value in new[] { "DisplayName", "DisplayIcon", "InstallLocation",
                    "DisplayVersion", "NoModify", "NoRepair", "MarsVShortcut", "UninstallString" })
                    app.DeleteValue(value, false);
                if (app.ValueCount != 0 || app.SubKeyCount != 0) return;
            }
            Registry.LocalMachine.DeleteSubKey(UninstallKey, false);
        }

        private static void RegisterService(bool create)
        {
            const int Connect = 1, Create = 2, Delete = 0x10000;
            const int OwnProcess = 0x10, AutoStart = 2, ErrorNormal = 1;
            IntPtr scm = OpenSCManager(null, null, create ? Connect | Create : Connect);
            if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            IntPtr service = IntPtr.Zero;
            try
            {
                service = create ? CreateService(scm, Name, "MarsV 网站时间管理", Delete, OwnProcess,
                    AutoStart, ErrorNormal, ServiceCommand, null, IntPtr.Zero, null, null, null)
                    : OpenService(scm, Name, Delete);
                if (service == IntPtr.Zero || (!create && !DeleteService(service)))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                if (service != IntPtr.Zero) CloseServiceHandle(service);
                CloseServiceHandle(scm);
            }
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManager(string machine, string database, int access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenService(IntPtr scm, string name, int access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateService(IntPtr scm, string name, string display, int access, int type,
            int start, int error, string path, string group, IntPtr tag, string dependencies, string account, string password);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DeleteService(IntPtr service);
        [DllImport("advapi32.dll")]
        private static extern bool CloseServiceHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string from, string to, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr securityAttributes);
    }
}
