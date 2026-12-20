using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MarsV
{
    // Compile this file alone. Pass one generated local MP4. First stdout line is the port,
    // followed by one JSON object per observation. No browser is launched by this process.
    internal static class PlaybackFixture
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly string[] Events = {
            "sample", "normal", "fullscreen", "pip", "loadedmetadata", "play", "playing", "pause",
            "ended", "waiting", "stalled", "error", "volumechange", "seeking", "seeked", "emptied",
            "fullscreenchange", "enterpictureinpicture", "leavepictureinpicture", "pagehide",
            "playfailed", "fullscreenfailed", "pipfailed", "normalfailed"
        };
        private static readonly string[] Fields = {
            "seq", "ms", "time", "buffered", "duration", "volume", "muted", "paused", "fullscreen", "pictureInPicture"
        };

        internal static int Main(string[] args)
        {
            if (args.Length != 1) { Console.Error.WriteLine("Usage: PlaybackFixture.exe local.mp4"); return 2; }
            try
            {
                string path = Path.GetFullPath(args[0]);
                if (!path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\", StringComparison.Ordinal)
                    || new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed) return 2;
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (file.Length == 0) return 2;
                    var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start(16);
                    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    Console.WriteLine(port);
                    Console.Out.Flush();
                    try
                    {
                        while (true)
                        {
                            var client = listener.AcceptTcpClient();
                            ThreadPool.QueueUserWorkItem(delegate
                            {
                                using (client)
                                {
                                    try { Serve(client, file, port); }
                                    catch (Exception) { /* An abort while seeking or unloading is normal. */ }
                                }
                            });
                        }
                    }
                    finally { listener.Stop(); }
                }
            }
            catch (Exception) { Console.Error.WriteLine("Cannot start the local video fixture."); return 1; }
        }

        private static void Serve(TcpClient client, FileStream file, int port)
        {
            if (!IPAddress.Loopback.Equals(((IPEndPoint)client.Client.RemoteEndPoint).Address)) return;
            client.ReceiveTimeout = 3000;
            client.SendTimeout = 5000;
            var stream = client.GetStream();
            using (var input = new BufferedStream(stream, 4096))
            {
                int budget = 16384;
                string[] request = Line(input, ref budget).Split(' ');
                if (request.Length != 3 || request[2] != "HTTP/1.1") return;
                string method = request[0], route = request[1];
                var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for (;;)
                {
                    string line = Line(input, ref budget);
                    if (line.Length == 0) break;
                    int split = line.IndexOf(':');
                    if (split <= 0) return;
                    headers.Add(line.Substring(0, split), line.Substring(split + 1).Trim());
                }
                string host, origin, site;
                if (!headers.TryGetValue("Host", out host) || (host != "127.0.0.1:" + port && host != "demo.marsv.test:" + port)
                    || (headers.TryGetValue("Origin", out origin) && origin != "http://" + host)
                    || (headers.TryGetValue("Sec-Fetch-Site", out site) && site != "same-origin" && site != "none")
                    || headers.ContainsKey("Transfer-Encoding"))
                {
                    Header(stream, "403 Forbidden");
                    return;
                }
                if (method == "POST" && route == "/state")
                {
                    string count;
                    int length;
                    if (!headers.ContainsKey("Origin") || !headers.TryGetValue("Content-Length", out count)
                        || !Int32.TryParse(count, NumberStyles.None, Invariant, out length) || length < 1 || length > 256)
                    {
                        Header(stream, "400 Bad Request");
                        return;
                    }
                    byte[] bytes = new byte[length];
                    ReadExactly(input, bytes, length);
                    Header(stream, Record(Encoding.ASCII.GetString(bytes)) ? "204 No Content" : "400 Bad Request");
                    return;
                }
                if (method != "GET" && method != "HEAD") { Header(stream, "405 Method Not Allowed"); return; }
                if (route == "/" || route == "/video/test")
                {
                    byte[] html = Encoding.UTF8.GetBytes(Page);
                    Header(stream, "200 OK", html.Length, "text/html; charset=utf-8");
                    if (method == "GET") stream.Write(html, 0, html.Length);
                }
                else if (route == "/clip.mp4")
                {
                    string range;
                    headers.TryGetValue("Range", out range);
                    Video(stream, file, range, method == "GET");
                }
                else Header(stream, "404 Not Found");
            }
        }

        private static string Line(Stream input, ref int budget)
        {
            var text = new StringBuilder();
            while (--budget >= 0)
            {
                int c = input.ReadByte();
                if (c == '\r' && input.ReadByte() == '\n') return text.ToString();
                if (c < 32 || c > 126) break;
                text.Append((char)c);
            }
            throw new InvalidDataException();
        }

        private static void ReadExactly(Stream input, byte[] bytes, int size)
        {
            for (int offset = 0; offset < size;)
            {
                int n = input.Read(bytes, offset, size - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
        }

        private static void Header(Stream stream, string status, long length = 0,
            string type = "text/plain", string extra = "")
        {
            string response = "HTTP/1.1 " + status + "\r\nConnection: close\r\nCache-Control: no-store\r\n"
                + "Referrer-Policy: no-referrer\r\nCross-Origin-Resource-Policy: same-origin\r\n"
                + "Content-Security-Policy: default-src 'none'; media-src 'self'; script-src 'unsafe-inline'; "
                + "style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'\r\n"
                + "Content-Type: " + type + "\r\n" + (status.StartsWith("204") ? "" : "Content-Length: " + length + "\r\n")
                + extra + "\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(response);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static bool ByteRange(string header, long size, out long start, out long end)
        {
            start = 0;
            end = size - 1;
            if (header == null) return true;
            if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
            string[] pair = header.Substring(6).Split('-');
            if (pair.Length != 2) return false;
            if (pair[0] == "")
            {
                long suffix;
                if (!Int64.TryParse(pair[1], NumberStyles.None, Invariant, out suffix) || suffix == 0) return false;
                start = Math.Max(0, size - suffix);
            }
            else
            {
                if (!Int64.TryParse(pair[0], NumberStyles.None, Invariant, out start)) return false;
                if (pair[1] != "" && !Int64.TryParse(pair[1], NumberStyles.None, Invariant, out end)) return false;
                end = Math.Min(size - 1, end);
            }
            return start <= end;
        }

        private static void Video(Stream stream, FileStream file, string range, bool body)
        {
            long size, first, last;
            lock (file) size = file.Length;
            const string ranges = "Accept-Ranges: bytes\r\n";
            if (!ByteRange(range, size, out first, out last))
            {
                Header(stream, "416 Range Not Satisfiable", 0, "video/mp4", ranges + "Content-Range: bytes */" + size + "\r\n");
                return;
            }
            string extra = range == null ? "" : "Content-Range: bytes " + first + "-" + last + "/" + size + "\r\n";
            Header(stream, range == null ? "200 OK" : "206 Partial Content", last - first + 1, "video/mp4", ranges + extra);
            if (!body) return;
            byte[] block = new byte[65536];
            while (first <= last)
            {
                int take = (int)Math.Min(block.Length, last - first + 1);
                lock (file)
                {
                    file.Position = first;
                    ReadExactly(file, block, take);
                }
                stream.Write(block, 0, take);
                first += take;
            }
        }

        private static bool Record(string payload)
        {
            // Only fixed media events and numeric/boolean observations can reach stdout.
            string[] parts = payload.Split(',');
            if (parts.Length != Fields.Length + 1 || Array.IndexOf(Events, parts[0]) < 0) return false;
            var line = new StringBuilder("{\"utc\":\"").Append(DateTime.UtcNow.ToString("o", Invariant))
                .Append("\",\"event\":\"").Append(parts[0]).Append('"');
            for (int i = 0; i < Fields.Length; i++)
            {
                string value = parts[i + 1];
                line.Append(",\"").Append(Fields[i]).Append("\":");
                if (i >= 6)
                {
                    if (value != "0" && value != "1") return false;
                    line.Append(value == "1" ? "true" : "false");
                }
                else
                {
                    decimal number;
                    if (!Decimal.TryParse(value, NumberStyles.AllowDecimalPoint, Invariant, out number)
                        || number > (i == 5 ? 1 : 1000000000)) return false;
                    line.Append(number.ToString(Invariant));
                }
            }
            Console.WriteLine(line.Append('}').ToString());
            return true;
        }

        private const string Page = @"<!doctype html>
<html lang='zh-CN'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<title>MarsV Playback Test</title>
<style>
body{margin:24px auto;padding:0 20px;max-width:880px;font:16px system-ui;background:#f2f7f5;color:#143c32}
h1{font-size:24px}button{font:inherit;font-weight:600;border:none;border-radius:10px;padding:11px 20px;
background:#13775e;color:white;cursor:pointer;margin:0 6px 10px 0}video{display:block;width:100%;
max-height:64vh;background:#111;border-radius:12px}video:fullscreen{max-height:none;border-radius:0}
output{display:block;margin-top:14px;font-variant-numeric:tabular-nums}
</style>
<h1>MarsV 本机播放测试</h1>
<button id='normal'>普通播放</button><button id='fullscreen'>全屏播放</button><button id='pip'>画中画播放</button>
<video id='player' controls playsinline preload='auto'></video>
<output id='status'></output><p id='notice' role='status'></p>
<script>
const v=document.getElementById('player'),statusBox=document.getElementById('status'),notice=document.getElementById('notice');
let seq=0;
const seconds=n=>Number.isFinite(n)?n.toFixed(3):'0';
function report(event){
  const t=v.currentTime,r=v.buffered;
  let end=0;
  for(let i=0;i<r.length;i++)if(r.start(i)<=t+.01 && t<=r.end(i)+.01)end=r.end(i);
  const fs=document.fullscreenElement===v,pip=document.pictureInPictureElement===v;
  const body=[event,++seq,Math.round(performance.now()),seconds(t),seconds(end),seconds(v.duration),
    v.volume.toFixed(3),+v.muted,+v.paused,+fs,+pip].join(',');
  statusBox.textContent=(v.paused?'暂停':'播放')+' · '+(fs?'全屏':pip?'画中画':'普通')+
    ' · 进度 '+seconds(t)+' 秒 · 缓冲至 '+seconds(end)+' 秒 · 音量 '+(v.muted?'静音':Math.round(100*v.volume)+'%');
  fetch('/state',{method:'POST',body,credentials:'omit',keepalive:true}).catch(()=>{});
}
async function start(mode){
  notice.textContent='';
  report(mode);
  v.play().catch(()=>{notice.textContent='视频无法播放，请检查编码。';report('playfailed')});
  try{
    if(mode==='fullscreen')await v.requestFullscreen();
    else if(mode==='pip')await v.requestPictureInPicture();
    else if(document.pictureInPictureElement===v)await document.exitPictureInPicture();
    else if(document.fullscreenElement===v)await document.exitFullscreen();
  }catch(e){notice.textContent='浏览器未允许该模式，请检查视频是否就绪。';report(mode+'failed')}
}
for(const mode of ['normal','fullscreen','pip'])document.getElementById(mode).onclick=()=>start(mode);
for(const name of ['loadedmetadata','play','playing','pause','ended','waiting','stalled','error','volumechange',
  'seeking','seeked','emptied','enterpictureinpicture','leavepictureinpicture'])v.addEventListener(name,()=>report(name));
document.addEventListener('fullscreenchange',()=>report('fullscreenchange'));
window.addEventListener('pagehide',()=>report('pagehide'));
if('mediaSession' in navigator && 'MediaMetadata' in window)
  navigator.mediaSession.metadata=new MediaMetadata({title:'MarsV Playback Test'});
v.volume=.2;
v.src='/clip.mp4';
setInterval(()=>report('sample'),200);
</script></html>";
    }
}
