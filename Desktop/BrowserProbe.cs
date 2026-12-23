using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace MarsV
{
    // Called serially by the desktop sampler, never by the service or WPF dispatcher.
    internal sealed class BrowserProbe
    {
        private static readonly HashSet<string> Chromium = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "brave", "chromium", "opera", "vivaldi", "browser",
            "360se", "360chrome", "360chromeX", "QQBrowser", "SogouExplorer", "CentBrowser"
        };

        private static readonly HashSet<string> AddressLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Address and search bar", "Search or enter web address", "Search or enter address",
            "地址栏和搜索栏", "地址和搜索栏", "地址栏与搜索栏", "地址栏", "搜索或输入网址",
            "網址列和搜尋列", "網址列與搜尋列", "網址列", "搜尋或輸入網址",
            "アドレス検索バー", "Barre d’adresse et de recherche", "Adress- und Suchleiste",
            "Barra de direcciones y de búsqueda", "Barra de endereço e pesquisa"
        };

        private Task<string> pending;
        private AutomationElement address;
        private string browser;
        private string caption;
        private int processId;
        private bool player;
        private AutomationElement cachedBar;
        private FullscreenDocument cachedDocument;
        private IntPtr cachedWindow;
        private int cachedPid;
        private readonly Stopwatch barAge=new Stopwatch();
        internal IntPtr Window { get; private set; }
        internal int ProcessId { get { return Window==IntPtr.Zero ? 0 : processId; } }
        internal string BrowserName { get { return Window==IntPtr.Zero ? "" : browser; } }
        internal bool IsPlayer { get { return Window!=IntPtr.Zero && player; } }
        internal string Caption { get { return Window==IntPtr.Zero ? "" : caption; } }

        internal PlaybackStop.Viewer RememberPlayer(string host, string siteId, string day)
        {
            return new PlaybackStop.Viewer { Window=Window, Pid=processId, Browser=browser, Host=host,
                Title=caption, Control=address, SiteId=siteId, Day=day };
        }

        internal void StopPlayback(string host, Site rule,Func<Request,Reply> send=null)
        {
            if (rule == null || !rule.Blocked || !Engine.Matches(host,rule.Domain) ||
                Window == IntPtr.Zero || Window != GetForegroundWindow() || !OnInputDesktop()) return;
            var toolbar=cachedWindow==Window && cachedPid==processId ? cachedBar : null;
            PlaybackStop.Apply(Window, processId, browser, host, player ? address : null,
                PlaybackStop.FinishCheck(rule,host,send),caption,toolbar,
                ()=>PlaybackStop.Blocked(rule,host,send));
        }

        public string ReadHost() { return ReadHost(null); }

        internal string ReadHost(Reply rules)
        {
            Window = IntPtr.Zero;
            // A hung accessibility provider must not accumulate workers or return a late result.
            if (pending != null && !pending.IsCompleted) return "";
            pending = null;
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero || !OnInputDesktop() || IsIconic(window)) return "";
            int pid;
            if (GetWindowThreadProcessId(window, out pid) == 0) return "";
            var name = new StringBuilder(128);
            if (GetClassName(window, name, name.Capacity) == 0) return "";
            string windowClass = name.ToString();
            if (windowClass != "MozillaWindowClass" && !windowClass.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal))
                return "";

            pending = Task.Run(() => Sample(window, pid, windowClass, rules));
            if (!pending.Wait(650)) return "";
            string result = pending.Result;
            pending = null;
            int currentPid;
            if (result.Length == 0 || GetForegroundWindow() != window ||
                GetWindowThreadProcessId(window, out currentPid) == 0 || currentPid != pid ||
                !OnInputDesktop() || IsIconic(window)) return "";
            Window = window;
            return result;
        }

        private string Sample(IntPtr window, int pid, string windowClass, Reply rules)
        {
            try
            {
                address = null;
                caption = "";
                processId = pid;
                player = false;
                bool firefox = windowClass == "MozillaWindowClass";
                using (var process = Process.GetProcessById(pid))
                {
                    browser = process.ProcessName;
                    if (firefox ? !String.Equals(browser, "firefox", StringComparison.OrdinalIgnoreCase)
                                : !Chromium.Contains(browser)) return "";
                }
                if (GetForegroundWindow() != window || !OnInputDesktop()) return "";
                string host = Locate(window, pid, firefox);
                // Only an already recognised and managed viewing page needs a title.
                // Bracket a second live URL check with the title checks so a tab switch
                // cannot associate one page's player with the next page's caption.
                if (host.Length!=0 && player && rules!=null && rules.Ok && rules.Sites!=null &&
                    rules.Sites.Exists(site=>Engine.Matches(host,site.Domain)))
                {
                    if (window!=GetForegroundWindow() || !OnInputDesktop()) return "";
                    string before=WindowTitle(window);
                    if (before.Length!=0)
                    {
                        bool document=address.Current.ControlType==ControlType.Document;
                        if (address.Current.IsOffscreen || (!document && address.Current.HasKeyboardFocus) ||
                            ReadValue(address,document)!=host || !player || before!=WindowTitle(window)) return "";
                        caption=before;
                    }
                }
                return host;
            }
            catch (Exception)
            {
                // Providers and windows can disappear mid-read. Never log provider data or use an old URL.
                return "";
            }
        }

        private static string WindowTitle(IntPtr window)
        {
            var text=new StringBuilder(2050);
            int length=GetWindowText(window,text,text.Capacity);
            return length>0 && length<=2048 ? text.ToString() : "";
        }

        private string Locate(IntPtr window,int pid,bool firefox)
        {
            // Keep a short-lived reference to the browser's toolbar, never its text.
            // A deep or constantly changing tab tree can take hundreds of milliseconds
            // to traverse. Read a fresh value on every sample, even during the last second.
            Rect frame=WindowBounds(window);
            if (frame.IsEmpty) return "";
            bool fullscreen=!firefox && Fullscreen(window,frame);
            if (cachedBar != null && cachedWindow == window && cachedPid == pid &&
                !fullscreen && barAge.ElapsedMilliseconds < 15000)
            {
                try
                {
                    var current = cachedBar.Current;
                    if (!current.IsOffscreen && !current.HasKeyboardFocus && current.ProcessId == pid &&
                        !current.IsPassword && VisibleBar(frame,current.BoundingRectangle))
                    {
                        string host = ReadValue(cachedBar,false);
                        if (host.Length!=0 && !cachedBar.Current.HasKeyboardFocus && !cachedBar.Current.IsOffscreen)
                            return host;
                    }
                }
                catch (Exception) { /* A replaced toolbar requires a fresh search. */ }
            }
            if (!fullscreen) cachedBar = null;
            if (!firefox && cachedDocument!=null && cachedDocument.Window==window &&
                cachedDocument.Pid==pid && cachedDocument.Age.ElapsedMilliseconds<8000)
            {
                try
                {
                    string host=ReadFullscreen(frame,cachedDocument);
                    if (host.Length!=0) return host;
                }
                catch (Exception) { /* A replaced tab requires a fresh search. */ }
            }
            cachedDocument=null;
            var root = AutomationElement.FromHandle(window);
            if (root == null || root.Current.ProcessId != pid) return "";
            string result = Inspect(root, window, pid, firefox, fullscreen);
            if (address != null && address.Current.ControlType == ControlType.Edit && !address.Current.IsOffscreen)
                RememberBar(window,pid,address);
            return result;
        }

        void RememberBar(IntPtr window,int pid,AutomationElement bar)
        {
            cachedWindow=window;
            cachedPid=pid;
            barAge.Restart();
            cachedBar=bar;
        }

        // Revisit only the parent that supplied a unique top-level document. Never
        // descend into page content or reuse a previous page's address or title.
        private sealed class FullscreenDocument
        {
            internal IntPtr Window;
            internal int Pid;
            internal int[] RuntimeId;
            internal AutomationElement Parent;
            internal readonly Stopwatch Age=Stopwatch.StartNew();
        }

        // Chromium can report IsOffscreen=false even when F11 has moved the
        // omnibox above its window. Coordinates may be negative on another monitor.
        internal static bool VisibleBar(Rect frame,Rect bounds)
        {
            return !bounds.IsEmpty && bounds.Width>0 && bounds.Height>0 &&
                frame.Contains(new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { internal int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Bounds bounds);

        // Avoid rebuilding the accessibility root just to get the frame on every
        // cached read, especially while Chromium is restoring the browser toolbar.
        internal static Rect WindowBounds(IntPtr window)
        {
            Bounds b;
            if (!GetWindowRect(window,out b) || b.Right<=b.Left || b.Bottom<=b.Top) return Rect.Empty;
            return new Rect(b.Left,b.Top,b.Right-b.Left,b.Bottom-b.Top);
        }

        internal static bool Fullscreen(IntPtr window,Rect frame)
        {
            var screen=System.Windows.Forms.Screen.FromHandle(window).Bounds;
            return frame.Left==screen.Left && frame.Top==screen.Top &&
                frame.Width==screen.Width && frame.Height==screen.Height;
        }

        internal static bool CoversWindow(Rect frame, Rect page)
        {
            if (frame.IsEmpty || frame.Width<=0 || frame.Height<=0 || page.IsEmpty ||
                !page.Contains(new Point(frame.Left+frame.Width/2,frame.Top+frame.Height/2))) return false;
            Rect visible=Rect.Intersect(frame,page);
            return visible.Width>=Math.Max(frame.Width-16,frame.Width*.97) &&
                visible.Height>=Math.Max(frame.Height-16,frame.Height*.97);
        }

        private string ReadFullscreen(Rect bounds, FullscreenDocument original)
        {
            if (bounds.IsEmpty || original.Parent.Current.ProcessId!=original.Pid) return "";
            var center=new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
            var match=new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document),
                new PropertyCondition(AutomationElement.AutomationIdProperty,"RootWebArea"));
            AutomationElement current=null;
            foreach (AutomationElement candidate in original.Parent.FindAll(TreeScope.Children,match))
            {
                if (candidate.Current.ProcessId!=original.Pid || candidate.Current.IsOffscreen) continue;
                Rect rect=candidate.Current.BoundingRectangle;
                if (!rect.Contains(center)) continue;
                if (current!=null || !CoversWindow(bounds,rect) ||
                    !Automation.Compare(original.RuntimeId,candidate.GetRuntimeId())) return "";
                current=candidate;
            }
            if (current==null) return "";
            string host=ReadValue(current,true);
            // Leaving fullscreen exposes the toolbar. Resolve it on this same sample
            // instead of feeding the page document to ordinary address-bar navigation.
            return !current.Current.IsOffscreen &&
                CoversWindow(WindowBounds(original.Window),current.Current.BoundingRectangle) ? host : "";
        }

        private sealed class Branch
        {
            internal AutomationElement Element;
            internal bool Toolbar;
            internal int Depth;
        }

        private string Inspect(AutomationElement root, IntPtr window, int pid, bool firefox, bool fullscreen)
        {
            // Fetch metadata one level at a time. Never request names, text or values in bulk.
            var cache = new CacheRequest { TreeFilter = Automation.RawViewCondition, TreeScope = TreeScope.Element };
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ProcessIdProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            var queue = new Queue<Branch>();
            queue.Enqueue(new Branch { Element = root });
            var watch = Stopwatch.StartNew();
            int remaining = 320;
            AutomationElement document = null;
            AutomationElement documentParent = null;
            bool ambiguous = false;
            Rect bounds = root.Current.BoundingRectangle;
            if (bounds.IsEmpty) return "";
            var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            using (cache.Activate())
            {
                while (queue.Count != 0)
                {
                    // The caller still discards late readings after 650 ms. A slow first
                    // enumeration can finish locating the toolbar for the next fresh read.
                    if (watch.ElapsedMilliseconds > 1800) return "";
                    Branch parent = queue.Dequeue();
                    foreach (AutomationElement node in parent.Element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition))
                    {
                        if (--remaining < 0) return "";
                        var item = node.Cached;
                        if (item.ProcessId != pid || item.IsOffscreen) continue;
                        var type = item.ControlType;
                        string id = item.AutomationId;
                        if (type == ControlType.Document || id == "RootWebArea")
                        {
                            // Chromium exposes the top-level URL via ValuePattern even in fullscreen.
                            // Do not descend into a document, its forms or embedded frames.
                            if (!firefox && type == ControlType.Document && id == "RootWebArea"
                                && node.Current.BoundingRectangle.Contains(center))
                            {
                                if (document != null) ambiguous = true;
                                document = node;
                                documentParent = parent.Element;
                            }
                            continue;
                        }
                        if (type == ControlType.Edit && !node.Current.IsPassword
                            && AddressControl(firefox, parent.Toolbar, id, node.Current.ClassName,
                                parent.Toolbar ? node.Current.Name : ""))
                        {
                            // Chromium may report a tiny visible omnibox even in F11.
                            // Only reuse the control once the browser has left fullscreen.
                            if (fullscreen) { RememberBar(window,pid,node); continue; }
                            // Focused address bars may contain an unsent query. Use only the committed
                            // document URL in this case, never the text currently being edited.
                            if (node.Current.HasKeyboardFocus || !VisibleBar(bounds,node.Current.BoundingRectangle)) continue;
                            string host = ReadValue(node, false);
                            if (host.Length!=0 && !node.Current.HasKeyboardFocus && !node.Current.IsOffscreen) return host;
                        }
                        if (parent.Depth < 18 && IsContainer(type))
                            queue.Enqueue(new Branch { Element = node, Depth = parent.Depth + 1,
                                Toolbar = parent.Toolbar || type == ControlType.ToolBar || id == "nav-bar" });
                    }
                }
            }
            if (ambiguous || document == null || document.Current.IsOffscreen ||
                !document.Current.BoundingRectangle.Contains(center)) return "";
            string value=ReadValue(document,true);
            if (value.Length!=0 && CoversWindow(bounds,document.Current.BoundingRectangle))
                cachedDocument=new FullscreenDocument { Window=window, Pid=pid, Parent=documentParent,
                    RuntimeId=document.GetRuntimeId() };
            return value;
        }

        internal static bool IsContainer(ControlType type)
        {
            return type == ControlType.Pane || type == ControlType.Group || type == ControlType.Custom
                || type == ControlType.ToolBar || type == ControlType.ComboBox || type == ControlType.Window;
        }

        internal static bool AddressControl(bool firefox, bool toolbar, string id, string className, string label)
        {
            if (firefox) return id == "urlbar-input" || (toolbar && id == "urlbar");
            return className == "OmniboxViewViews" || id == "kOmniboxElementId" || id == "addressEditBox"
                || (toolbar && AddressLabels.Contains(label));
        }

        private string ReadValue(AutomationElement node, bool document)
        {
            object pattern;
            if (!node.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return "";
            string value = ((ValuePattern)pattern).Current.Value;
            string host = ParseHost(value, document);
            if (host.Length==0) return "";
            address = node;
            player = PlaybackStop.PlayerAddress(host, value);
            return host;
        }

        // The address bar can elide the scheme. A document URL cannot.
        internal static string ParseHost(string value, bool requireScheme = false)
        {
            if (String.IsNullOrEmpty(value)) return "";
            int start = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8
                      : value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 : 0;
            if (requireScheme && start == 0) return "";
            int end = value.IndexOfAny(new[] { '/', '?', '#' }, start);
            if (end < 0) end = value.Length;
            if (end <= start || end - start > 1024) return "";
            string host = value.Substring(start, end - start);
            int port = host.IndexOf(':');
            if (port >= 0)
            {
                int number;
                string suffix = host.Substring(port + 1);
                foreach (char ch in suffix) if (ch < '0' || ch > '9') return "";
                if (suffix.Length > 5 || !Int32.TryParse(suffix, NumberStyles.None,
                    CultureInfo.InvariantCulture, out number) || number > 65535) return "";
                host = host.Substring(0, port);
            }
            foreach (char ch in host)
                if (Char.IsWhiteSpace(ch) || Char.IsControl(ch) || Char.GetUnicodeCategory(ch) == UnicodeCategory.Format
                    || ch == '@' || ch == '\\' || ch == '%') return "";
            try
            {
                var idn = new IdnMapping { UseStd3AsciiRules = true };
                host = idn.GetAscii(host).ToLowerInvariant();
                if (host.EndsWith(".", StringComparison.Ordinal)) host = host.Substring(0, host.Length - 1);
                if (host.Length > 253 || !host.Contains(".") || host.EndsWith(".", StringComparison.Ordinal)
                    || Uri.CheckHostName(host) != UriHostNameType.Dns) return "";
                if (host.Contains("xn--") && idn.GetAscii(idn.GetUnicode(host)).ToLowerInvariant() != host) return "";
                return host;
            }
            catch (ArgumentException) { return ""; }
        }

        internal static bool OnInputDesktop()
        {
            const int UoiIo = 6;
            int receivesInput, bytes;
            IntPtr desktop = GetThreadDesktop(GetCurrentThreadId());
            return desktop != IntPtr.Zero && GetUserObjectInformation(desktop, UoiIo, out receivesInput, 4, out bytes)
                && receivesInput != 0;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetUserObjectInformation(IntPtr handle, int index, out int value, int size, out int bytes);
    }
}
