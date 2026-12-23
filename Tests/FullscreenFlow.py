"""Windows opt-in QA. Pass channel and player/f11/both/normal, optionally --matched.
Only local video is served. Use a desktop without other audio or a quota for the fixture host.
Requires output/Checks.exe, output/AudioPeak.exe and output/FullTest.mp4 (H264 + AAC).
Generate the local fixture with ffmpeg, e.g.
ffmpeg -f lavfi -i testsrc2=size=144x80:rate=10 -f lavfi -i sine=frequency=440 -t 36
    -c:v libx264 -crf 36 -pix_fmt yuv420p -c:a aac -b:a 32k -movflags +faststart output/FullTest.mp4
"""
import base64
from pathlib import Path
import subprocess
import sys
import time
import threading
import uuid

from playwright.sync_api import sync_playwright, Error

out = Path(__file__).resolve().parents[1] / "output"
channel, mode = sys.argv[1:3]
matched = "--matched" in sys.argv[3:]
assert channel in ("chrome", "msedge") and mode in ("player", "f11", "both", "normal")
token = uuid.uuid4().hex
target = "https://" + "www.youtube.com" + "/watch?v=" + token
clip = base64.b64encode((out / "FullTest.mp4").read_bytes()).decode("ascii")
# By default the media and tab titles differ. Unloading must work without media keys.
html = (f"<title>Fixture {token}</title><video loop id=v src='data:video/mp4;base64,{clip}'></video>"
        "<script>v.volume=0.04; navigator.mediaSession.metadata=new MediaMetadata("
        "{title:" + ("document.title" if matched else "'Local recording'") + "});</script>")


def play(page):
    page.goto(target, wait_until="domcontentloaded")
    page.bring_to_front()
    page.wait_for_timeout(1200)
    page.evaluate("full=>v.onclick=()=>{v.play(); if(full)v.requestFullscreen()}",
                  mode in ("player", "both"))
    page.locator("video").click()
    page.wait_for_function("v.currentTime>0.6 && v.buffered.length && v.buffered.end(0)>10",
                           timeout=8000)
    if mode != "normal":
        for _ in range(20):
            if page.evaluate("innerHeight>=screen.height-8"):
                break
            page.wait_for_timeout(300)
    state = page.evaluate("[!!document.fullscreenElement, innerHeight>=screen.height-8,"
                          "document.hasFocus(), v.webkitAudioDecodedByteCount>0]")
    print(channel, mode, "DOM, screen, focus, audio", state,
          page.evaluate("[outerWidth,outerHeight,innerWidth,innerHeight,screen.width,screen.height]"),flush=True)
    assert state[0] == (mode in ("player", "both")) and state[2:] == [True, True]
    assert mode == "normal" or state[1], "fullscreen request did not fill monitor"


def check(ctx):
    ctx.route("**/*", lambda r: r.fulfill(content_type="text/html", body=html)
              if r.request.url == target else r.abort())
    page = ctx.pages[0]
    play(page)
    times = []
    page.on("framenavigated", lambda frame: times.append(time.time_ns()//1000000)
            if frame == page.main_frame and frame.url == "about:blank" else None)
    meter = subprocess.Popen([out / "AudioPeak.exe"], stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE, text=True)
    readings = []
    reader = threading.Thread(target=lambda: readings.extend(line.split() for line in meter.stdout))
    reader.start()
    try:
        proc = subprocess.Popen([out / "Checks.exe", out, "--fullscreen", token],
                                stdout=subprocess.PIPE, text=True)
        while proc.poll() is None:
            page.wait_for_timeout(40)
        log = proc.stdout.read().splitlines()
        print(log, flush=True)
    finally:
        meter.stdin.close()
        reader.join()
        meter.wait()
    if page.url != "about:blank":
        print("remaining video time, paused, DOM, screen", page.evaluate(
            "[v.currentTime,v.paused,!!document.fullscreenElement,innerHeight>=screen.height-8]"))
    print("test code",proc.returncode,"meter",meter.returncode)
    expiry = next((int(line.split()[1]) for line in log if line.startswith("expired ")), None)
    assert expiry is not None, "did not confirm enough foreground samples to expire quota"
    peaks = [(int(t)-expiry, float(p)) for t, p in readings]
    before = max(p for t, p in peaks if -1500<t<0)
    after = max(p for t, p in peaks if 1500<t<6000)
    print("blank ms", [t-expiry for t in times], "audio peak before/after", before, after,
          "last sound ms", max((t for t,p in peaks if p>0.00001),default=None))
    assert proc.returncode == 0 and meter.returncode == 0
    assert times and times[0]>=expiry and page.url == "about:blank"
    page.goto(target)
    page.evaluate("v.play()")
    page.wait_for_function("v.currentTime>0.6 && !v.paused && v.webkitAudioDecodedByteCount>0",
                           timeout=4000)
    print("PASS unload, authorized extension and replay")
    assert before > 0 and after < 0.00001, "audio still playing after 1.5 seconds"
    assert times[0]-expiry < (6500 if matched else 1500), "late unload"
    print("PASS expiry and silence")


with sync_playwright() as runner:
    context = runner.chromium.launch_persistent_context(str(out / ("fullscreen-" + token)),
        channel=channel, headless=False, chromium_sandbox=True, no_viewport=True,
        ignore_default_args=["--enable-automation"],
        args=["--no-first-run", "--no-default-browser-check", "--disable-sync",
              "--disable-features=msEdgeFirstRunExperience,msEdgeFre,msEdgeStartupBoost",
              "--start-fullscreen" if mode in ("f11", "both") else "--window-size=1230,760"])
    try:
        check(context)
    except Error as exc:
        sys.exit(type(exc).__name__)
    finally:
        context.close()
