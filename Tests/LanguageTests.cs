using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MarsV
{
    internal static class LanguageTests
    {
        static void Check(bool pass,string message)
        {
            if (!pass) throw new InvalidOperationException("Language test failed: "+message);
        }

        static Canvas Page(Window w) { return (Canvas)((Viewbox)w.Content).Child; }
        static Button ButtonNamed(Window w,string name)
        {
            return Page(w).Children.OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        }

        static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static Reply Switch(Engine engine,string secret)
        {
            string before=Lang.Code, target=Lang.Other;
            var dialog=new ActionWindow("language",null,engine.Handle) {
                ShowInTaskbar=false,ShowActivated=false,Opacity=0
            };
            var page=Page(dialog);
            var password=page.Children.OfType<PasswordBox>().Single();
            var submit=page.Children.OfType<Button>().Single(b=>b.IsDefault);
            var watch=Stopwatch.StartNew();
            int attempts=0;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
            timer.Tick+=delegate
            {
                if (watch.Elapsed.TotalSeconds>20) throw new TimeoutException("Language change timed out");
                if (!page.IsEnabled || attempts>1) return;
                if (attempts==1)
                {
                    Check(page.Children.OfType<TextBlock>().Any(t=>t.Text==Lang.Pick("管理员密码不正确。",
                        "Incorrect administrator password.")),"wrong password feedback");
                    Check(password.Password.Length==0 && engine.Handle(new Request { Action="status" }).LocaleCode==before,
                        "wrong password must not change the language");
                }
                password.Password=attempts++==0 ? Guid.NewGuid().ToString("N") : secret;
                Click(submit);
            };
            timer.Start();
            try { dialog.ShowDialog(); }
            finally { timer.Stop(); }
            Check(dialog.Result!=null && dialog.Result.LocaleCode==target,"authenticated change");
            return dialog.Result;
        }

        internal static void Run(string directory,string output)
        {
            var welcome=new Welcome { ShowInTaskbar=false,ShowActivated=false,Opacity=0 };
            welcome.Show();
            Click(ButtonNamed(welcome,"English"));
            Check(Lang.English && ButtonNamed(welcome,"Install and start protection").IsDefault,"English setup");
            string secret=Guid.NewGuid().ToString("N");
            Engine.Create(directory,secret,Lang.Code);
            var status=new Request { Action="status" };
            Check(new Engine(directory).Handle(status).LocaleCode==Locale.English,"installer saves choice");
            Click(ButtonNamed(welcome,"简体中文"));
            welcome.Close();

            // Simulate a 1.3 state file that predates the language field.
            string file=Path.Combine(directory,"state.json");
            File.WriteAllText(file,File.ReadAllText(file).Replace("\"LocaleCode\":\"en-US\",",""));
            var engine=new Engine(directory);
            Check(engine.Handle(status).LocaleCode==Locale.Chinese,"missing preference");
            Check(!engine.Handle(new Request { Action="language",LocaleCode="invalid",Password=secret }).Ok,
                "invalid locale accepted");
            engine.Tick("bilibili.com",71);
            var initial=engine.Handle(status);
            var panel=new Dashboard(true) { ShowInTaskbar=false,ShowActivated=false,Opacity=0 };
            panel.Paint(initial);
            panel.Show();
            Check(ButtonNamed(panel,"English").IsEnabled,"switch in settings");
            var cover=new UsageWindow(true);
            cover.Paint(initial);
            var reply=Switch(engine,secret);
            panel.Paint(reply);
            cover.Paint(reply);
            Check(panel.Title=="MarsV · Settings" && ButtonNamed(panel,"简体中文").IsEnabled,"live parent view");
            Check(panel.Usage.Title==cover.Title && cover.Title=="MarsV · Time today","live child and cover");
            string en=Path.Combine(output,"en");
            Suite.Save(cover,en,"Cover");
            var units=Page(cover).Children.OfType<TextBlock>().SelectMany(t=>t.Inlines)
                .OfType<System.Windows.Documents.Run>().Select(r=>r.Text);
            Check(units.Contains(" min") && units.Contains(" sec"),"unchanged elapsed time must refresh");
            Check(!Page(cover).Children.OfType<Button>().Any(),"no cover actions");
            Check(Lang.SiteName(new Site { Name="我的网站",Domain="bilibili.com" })=="我的网站","custom name changed");
            Check(Lang.Message("请在 45 秒后重试。")=="Try again in 45 s.","lockout countdown");
            var flowers=Page(panel.Usage).Children.OfType<FlowerPanel>().Single();
            Click(flowers.Children.OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="FinishToday"));
            Suite.Save(panel.Usage,en,"Confirm");

            engine=new Engine(directory);
            var saved=engine.Handle(status);
            Check(saved.LocaleCode==Locale.English && saved.Sites.Single().Seconds==71,"saved setting or time lost");
            engine.Tick("bilibili.com",1800);
            var restored=Switch(engine,secret);
            panel.Paint(restored);
            cover.Paint(restored);
            Check(panel.Title=="MarsV · 系统设置" && cover.Title=="MarsV · 今日使用时长" &&
                panel.Usage.Title==cover.Title,"return to Chinese");
            var final=new Engine(directory).Handle(status);
            Check(final.LocaleCode==Locale.Chinese && final.Sites.Single().Blocked &&
                final.Sites.Single().Seconds==1800 && final.Sites.Single().Name=="哔哩哔哩","blocked site or saved name changed");
            panel.Usage.Close();
            cover.Close();
            panel.Close();
        }
    }
}
