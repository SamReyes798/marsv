using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.ServiceProcess;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyProduct("MarsV")]
[assembly: AssemblyTitle("MarsV")]
[assembly: AssemblyVersion("1.5.0.0")]

namespace MarsV
{
    internal static class Entry
    {
        const string Label="MarsV";
        internal static Process Launch(string path,string flag,bool elevate=false)
        {
            var start=new ProcessStartInfo(path,flag) { UseShellExecute=true, WorkingDirectory=Path.GetDirectoryName(path) };
            if (elevate) start.Verb="runas";
            return Process.Start(start);
        }
        static int Admin(string file,string flag)
        {
            using (var p=Launch(file,flag,true))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            string flag=args.Length>0 ? args[0] : "";
            if (flag=="--bonus") return ParentBonus.Run(args);
            if (flag=="--service")
            {
                if (Environment.UserInteractive) return 2;
                ServiceBase.Run(new GuardService()); return 0;
            }
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                app.Resources=(ResourceDictionary)Ui.Xaml("Theme.xaml");
                string file=Assembly.GetExecutingAssembly().Location;
                bool installedFile=String.Equals(file,Setup.Exe,StringComparison.OrdinalIgnoreCase);
                if (!Setup.Installed)
                {
                    if (installedFile || (flag!="" && flag!="--setup")) return 1;
                    if (Setup.Elevated)
                    {
                        var welcome=new Welcome();
                        welcome.ShowDialog();
                        if (!welcome.Done) return 1;
                    }
                    else if (Admin(file,"--setup")!=0) return 1;
                    if (flag!="--setup") Launch(Setup.Exe,"");
                    return 0;
                }
                if (!File.Exists(Setup.Exe)) throw new IOException("未找到已安装的 MarsV 程序。");
                if (!installedFile)
                {
                    if (flag=="" || flag=="--remove") Launch(Setup.Exe,flag);
                    return 0;
                }
                if (flag=="--observe") return Observer.Run(app);
                if (flag=="--remove")
                {
                    if (!Setup.Elevated) return Admin(file,flag);
                    if (!Setup.Running) Setup.Start();
                    Lang.Use(Channel.Send(new Request { Action="status" }));
                    var dialog=new ActionWindow("uninstall") { WindowStartupLocation=WindowStartupLocation.CenterScreen };
                    dialog.ShowDialog();
                    if (dialog.Result==null) return 1;
                    Setup.Remove();
                    MessageBox.Show(Lang.Pick("保护已停止，管理数据和服务已移除。重启电脑后会清除程序文件，届时可重新安装。","Protection has stopped. Settings, data and the service have been removed. Restart your PC to finish removing MarsV before reinstalling."),Label);
                    return 0;
                }
                if (flag=="--start" && Setup.Elevated) { Setup.Start(); return 0; }
                if (flag!="" && flag!="--tray") return 1;
                if (!Setup.Running)
                {
                    if (flag=="--tray")
                    {
                        using (var service=new ServiceController(Setup.Name))
                            service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));
                    }
                    else if (Admin(file,"--start")!=0) return 1;
                }
                return Desktop(app,flag=="--tray");
            }
            catch (Win32Exception e) { if (e.NativeErrorCode!=1223) MessageBox.Show(e.Message,Label); }
            catch (Exception e) { MessageBox.Show(Lang.Pick("操作未完成。","Operation failed. ")+Lang.Message(e.Message),Label,MessageBoxButton.OK,MessageBoxImage.Warning); }
            return 1;
        }

        static int Desktop(Application app, bool tray)
        {
            bool first;
            using (var open=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\MarsV.Open",out first))
            {
                // Starting the panel also restores sampling if the separate agent was closed.
                Launch(Setup.Exe,"--observe").Dispose();
                if (!first) { open.Set(); return 0; }
                var status=Channel.Send(new Request { Action="status" });
                Lang.Use(status);
                var panel=new Dashboard();
                panel.Paint(status);
                int ticks=0;
                var command=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(400) };
                command.Tick+=delegate
                {
                    if (open.WaitOne(0)) panel.BringUp();
                    if (++ticks%5==0 && !Setup.Installed) panel.End();
                };
                command.Start();
                if (!tray) panel.BringUp();
                return app.Run();
            }
        }
    }
}
