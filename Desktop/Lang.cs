using System;
using System.Collections.Generic;
using System.Globalization;

namespace MarsV
{
    // Each desktop process follows the service's saved choice. Windows culture stays unchanged.
    internal static class Lang
    {
        internal static bool English { get; private set; }
        internal static string Code { get { return English ? Locale.English : Locale.Chinese; } }
        internal static string Other { get { return English ? Locale.Chinese : Locale.English; } }
        internal static string SwitchLabel { get { return Pick("English","简体中文"); } }
        internal static void Toggle() { English=!English; }
        internal static void Use(Reply reply)
        {
            if (reply.Ok && Locale.Supported(reply.LocaleCode)) English=reply.LocaleCode==Locale.English;
        }

        internal static string Pick(string zh,string en) { return English ? en : zh; }
        internal static string Format(string zh,string en,params object[] args)
        {
            return String.Format(CultureInfo.GetCultureInfo(Code),Pick(zh,en),args);
        }
        internal static string SiteName(Site site)
        {
            return English && site.Domain=="bilibili.com" && site.Name=="哔哩哔哩" ? "Bilibili" : site.Name;
        }

        // Translate application diagnostics at the display boundary only. Never translate user input.
        internal static string Message(string value)
        {
            if (!English || String.IsNullOrEmpty(value)) return value;
            string translation;
            if (Messages.TryGetValue(value,out translation)) return translation;
            const string prefix="请在 ", suffix=" 秒后重试。";
            int seconds;
            if (value.StartsWith(prefix,StringComparison.Ordinal) && value.EndsWith(suffix,StringComparison.Ordinal)
                && Int32.TryParse(value.Substring(prefix.Length,value.Length-prefix.Length-suffix.Length),out seconds))
                return "Try again in "+seconds+" s.";
            return value;
        }
        static readonly Dictionary<string,string> Messages=new Dictionary<string,string> {
            {SharedLimits.Missing,"The group changed. Reopen Settings."},
            {SharedLimits.Members,"Choose at least two different sites."},
            {SharedLimits.Conflict,"A site is already in another group or has been removed."},
            {SharedLimits.Name,"Enter a group name of 1–40 characters."},
            {SharedLimits.Duplicate,"This group name is already in use."},
            {"不支持此语言。","Unsupported language."},
            {"管理员密码不正确。","Incorrect administrator password."},
            {"密码错误，请在 60 秒后重试。","Incorrect password. Try again in 60 seconds."},
            {"新密码需要 8 至 128 个字符，不能全为空格。","Use 8–128 characters, including at least one non-space character."},
            {"密码需要 8 至 128 个字符，不能全为空格。","Use 8–128 characters, including at least one non-space character."},
            {"无法使用 Windows 密码验证组件。","Windows password verification is unavailable."},
            {"已设置管理员密码，不能重复初始化。","An administrator password is already set."},
            {"无法写入本地数据，请检查磁盘空间和目录权限。","Could not save data. Check disk space and folder permissions."},
            {"本地数据损坏或格式不受支持，未重置管理员密码。","Invalid local data. Your administrator password was preserved."},
            {"请求无效。","Invalid request."},
            {"不支持此操作。","Unsupported action."},
            {"暂停时长需为 1 至 1440 分钟。","Enter a pause of 1–1,440 minutes."},
            {"系统日期早于上次使用日期，今日额度暂不重置。","The system date has moved back. Daily limits will reset after the last recorded date."},
            {"这个网站已不存在。","This site has been removed."},
            {"最多可以设置 100 个网站。","You can add up to 100 sites."},
            {"请输入 1 至 40 个字符的网站名称。","Enter a site name of 1–40 characters."},
            {SiteRules.InvalidAddress,"Check the website address and try again."},
            {EditorAccess.Expired,"Editing access expired. Enter your administrator password again."},
            {"该域名或其子域已有使用规则。","This domain overlaps with an existing rule."},
            {"每日时长需为 1 至 1440 分钟。","Enter a daily limit of 1–1,440 minutes."},
            {"每日额度和已预存的奖励合计不能超过 1440 分钟。","The daily limit plus saved rewards cannot exceed 1,440 minutes."},
            {"请填写正整数，今日总时长（含已预存奖励）不能超过 1440 分钟。","Enter whole minutes above zero. The daily total including rewards cannot exceed 1,440 minutes."},
            {"今天已经得到一朵小红花了。","You already earned a flower today."},
            {"小红花已满，请先兑换。","Redeem some flowers first."},
            {"请设置 1 至 365 朵小红花，奖励时长为 1 至 1440 分钟。","Choose 1–365 flowers and 1–1,440 minutes."},
            {"成长奖励已关闭。","Rewards are off."},
            {"日期已变更，请刷新后再试。","It’s a new day. Please try again."},
            {"当前没有可以提前结束的观看。","There’s no viewing session to end."},
            {"兑换条件有变化，请重新确认。","The reward changed. Please check it again."},
            {"暂时没有可以加时的网站。","No site is available for extra time."},
            {"已申请，正在等待家长确认。","Your parent has your request."},
            {"小红花还没有集齐。","You need more flowers."},
            {"申请已处理或已变更，请刷新后重试。","This request has changed. Reopen Rewards and try again."},
            {"小红花不足。","Not enough flowers."},
            {"加上预存奖励将超过 1440 分钟，请选择其他网站。","This reward would exceed 1,440 minutes. Choose another site."},
            {"今天的使用时长已超出额度，请先调整网站限额。","Today’s usage exceeds the limit. Adjust the site limit first."},
            {"无法连接本机保护服务，请检查服务状态后重试。","Check that the MarsV service is running and try again."},
            {"服务正在停止或请求无效。","The service is stopping or the request is invalid."},
            {"请在本机桌面上操作。","Please use this PC’s desktop."},
            {"当前会话未处于前台。","This desktop session is inactive."},
            {"服务正在停止。","The service is stopping."},
            {"未能保存记录或撤销网络规则，保护仍在运行。","Could not save data or remove network rules. Protection is still on."},
            {"系统域名限制未完全应用，请检查 hosts 权限或已有同名记录。","Some sites could not be blocked. Check hosts file permissions and existing entries."},
            {"桌面检测中断，暂时限制已添加的网站。重新打开 MarsV 可恢复检测。","Monitoring stopped. Managed sites are temporarily blocked. Reopen MarsV to resume."},
            {"未找到已安装的 MarsV 程序。","The installed MarsV application could not be found."},
            {"请先完成 Windows 管理员授权。","Windows administrator approval is required."},
            {"无法使用 64 位 Program Files 目录。","The 64-bit Program Files folder is unavailable."},
            {"安装目录含链接，已取消操作。","The installation folder contains a link. Operation canceled."},
            {"未找到与安装目录匹配的 MarsV 服务。","No MarsV service matches this installation folder."},
            {"请设置 8 至 128 个字符的密码。","Use a password of 8–128 characters."},
            {"MarsV 服务已存在，不能重复安装。","The MarsV service is already installed."},
            {"已有同名安装记录或启动项，未覆盖原有设置。","An installation or startup entry already exists. Existing settings were preserved."},
            {"MarsV 安装目录已存在，请检查旧版文件或重启后再试。","The MarsV folder already exists. Check for old files or restart the PC and try again."},
            {"安装中断，未能完整撤销，请检查 MarsV 安装目录。","Setup stopped before cleanup finished. Check the MarsV folder."},
            {"请从已安装的 MarsV 中卸载。","Uninstall from your installed copy of MarsV."},
            {"请在退出后检查 MarsV 安装目录中的残留文件。","After exiting, check the MarsV folder for remaining files."}
        };
    }
}
