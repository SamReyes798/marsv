using System;
using System.Windows;
using System.Windows.Automation;

namespace MarsV
{
    internal static class ProbeTests
    {
        public static void Run(string tempDirectory)
        {
            var frame=new Rect(0,0,2560,1080);
            Check(!BrowserProbe.VisibleBar(frame,new Rect(104,-33,2248,24)),"hidden Edge fullscreen toolbar");
            Check(!BrowserProbe.VisibleBar(frame,new Rect(104,-23,2248,24)),"sliver of hidden toolbar");
            Check(BrowserProbe.VisibleBar(new Rect(-1920,-1080,1920,1080),new Rect(-1810,-1010,1500,32)),
                "visible toolbar on secondary monitor");
            Check(!BrowserProbe.VisibleBar(frame,Rect.Empty),"missing address bar");
            var exit=new PlaybackStop.FullscreenExit();
            var window=new IntPtr(12);
            var doc=new[]{42,1};
            Check(exit.Next(window,5,doc,true,0)==27,"first try Escape");
            Check(exit.Next(window,5,doc,true,190)==0,"allow fullscreen transition");
            Check(exit.Next(window,5,new[]{42,1},true,400)==122,"F11 after Escape");
            Check(exit.Next(window,5,doc,true,700)==0,"no repeated F11");
            Check(exit.Next(window,5,new[]{42,2},true,1100)==27,"changed tab");
            Check(exit.Next(window,5,doc,true,1500)==27,"replaced document");
            Check(exit.Next(window,5,doc,false,1900)==27,"not monitor fullscreen");
            Check(exit.Next(window,5,doc,true,2400)==27,"new fullscreen");
            Check(exit.Next(window,5,doc,true,4500)==27,"expired attempt");
            Check(exit.Next(new IntPtr(13),5,doc,true,4900)==27,"switched browser window");
            exit.Reset();
            Check(exit.Next(new IntPtr(13),5,doc,true,5400)==27,"toolbar restored");
            Check(PictureTracker.HasMarker("示例视频 - 在画中画模式下播放视频 - 内存使用率 - 43 MB","示例视频"),"Edge PiP");
            Check(PictureTracker.HasMarker("示例视频 - 视频正在“画中画”模式中播放","示例视频"),"Chrome PiP");
            Check(!PictureTracker.HasMarker("示例视频 - 正在播放音频","示例视频"),"ordinary audio");
            Check(!PictureTracker.HasMarker("其他示例视频 - 在画中画模式下播放视频","示例视频"),"wrong tab");
            if (!PlaybackStop.PlayerAddress("www.bilibili.com","https://www.bilibili.com/video/BV1xx/?q=1") ||
                !PlaybackStop.PlayerAddress("www.bilibili.com","www.bilibili.com/zh-Hans/video/BV111") ||
                !PlaybackStop.PlayerAddress("live.bilibili.com","live.bilibili.com/123") ||
                !PlaybackStop.PlayerAddress("www.bilibili.com","www.bilibili.com/bangumi/play/ep123") ||
                PlaybackStop.PlayerAddress("www.bilibili.com","https://www.bilibili.com/editor?from=/video/123") ||
                PlaybackStop.PlayerAddress("www.bilibili.com","https://other.example/video/BV1xx/") ||
                PlaybackStop.PlayerAddress("bilibili.com.fake.net","https://bilibili.com.fake.net/video/BV1xx/") ||
                PlaybackStop.PlayerAddress("www.bilibili.com","https://www.bilibili.com/"))
                throw new InvalidOperationException("Viewer URL isolation failed");
            // Synthetic samples only. No foreground window, local profiles or browser history.
            Expect("HTTPS://WWW.BILIBILI.COM:443/video/abc?source=x#y", "www.bilibili.com");
            Expect("live.bilibili.com/123", "live.bilibili.com");
            Expect("bilibili.com.:8443", "bilibili.com");
            Expect("BILI.BILI.COM?x=y", "bili.bili.com");
            Expect("http://bilibili.com#fragment", "bilibili.com");
            Expect("https://example.net/?url=https://bilibili.com", "example.net");
            Expect("https://bilibili.com.example.net", "bilibili.com.example.net");
            Expect("例子.测试/中文", "xn--fsqu00a.xn--0zwm56d");
            Expect("HTTPS://XN--FSQU00A.XN--0ZWM56D/a", "xn--fsqu00a.xn--0zwm56d");
            Expect("www。bilibili。com", "www.bilibili.com");
            foreach (string bad in new[]
            {
                null, "", " ", "about:blank", "edge://newtab", "chrome://settings/", "file:///C:/test",
                "view-source:https://www.bilibili.com", "ftp://bilibili.com", "https://", "https:///bilibili.com",
                "//bilibili.com", "bilibili.com 搜索", " https://bilibili.com", "https://bili bili.com",
                "user:pw@bilibili.com", "https://bilibili.com@example.com", "https://@bilibili.com",
                "https://bilibili.com\\@example.com", "https://bilibili.com%2f.example.net",
                "bili..com", ".bilibili.com", "bilibili.com..", "-bilibili.com", "bili-.com", "bili_bili.com",
                "bilibili.com:", "bilibili.com:65536", "bilibili.com:abc", "bilibili.com:-80", "bilibili.com:80:80",
                "bilibili.com:80\0", "bili\u200bbili.com", "127.0.0.1", "[::1]", "localhost",
                new string('a', 64) + ".net", new string('b', 1025) + ".net"
            }) Expect(bad, "");

            Check(BrowserProbe.ParseHost("bilibili.com", true) == "", "document requires scheme");
            Check(BrowserProbe.ParseHost("https://bilibili.com/x", true) == "bilibili.com", "document URL");
            Check(!BrowserProbe.IsContainer(ControlType.Document), "never traverse page");
            Check(!BrowserProbe.IsContainer(ControlType.Edit), "never traverse edit");
            Check(BrowserProbe.IsContainer(ControlType.ToolBar), "inspect toolbar");
            Check(BrowserProbe.AddressControl(true, true, "urlbar-input", "", ""), "Firefox ID");
            Check(BrowserProbe.AddressControl(false, false, "", "OmniboxViewViews", ""), "Chromium class");
            Check(BrowserProbe.AddressControl(false, true, "", "", "地址和搜索栏"), "Chinese toolbar");
            Check(BrowserProbe.AddressControl(false, true, "", "", "Address and search bar"), "English toolbar");
            Check(!BrowserProbe.AddressControl(false, false, "", "", "Address and search bar"), "fake label");
            Check(!BrowserProbe.AddressControl(false, true, "", "", "Search"), "generic search field");
            Check(!BrowserProbe.AddressControl(true, true, "searchbar", "", "地址栏"), "Firefox search field");
        }

        private static void Expect(string address, string expected)
        {
            Check(BrowserProbe.ParseHost(address) == expected, "host parsing, expected '" + expected + "'");
        }

        private static void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException("BrowserProbe test failed: " + name);
        }
    }
}
