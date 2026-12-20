"""Opt-in Windows QA. Runs a dedicated test profile, never connects to existing sessions.
Use a public bilibili.com video identifier, with the installed service and a short quota.
Each test stops at expiry and waits for a separate password-authorized extension.
"""
import json
from pathlib import Path
import sys
import subprocess
import threading
import time
import uuid

from playwright.sync_api import sync_playwright, Error

root = Path(__file__).resolve().parent.parent / "output"
mode, channel, video_id = sys.argv[1:4]
assert channel in ("msedge", "chrome") and mode in ("normal", "fullscreen", "pip")
assert video_id.startswith("BV") and video_id.isalnum()
target = "https://www.bilibili.com/zh-Hans/video/" + video_id
profile = root / ("mode-" + uuid.uuid4().hex[:12])
result = root / (profile.name + ".jsonl")
meter = None
rewards = None
peaks = []


def now():
    return time.time_ns() // 1000000


def report(event, **values):
    entry = dict(event=event, ms=now(), browser=channel, mode=mode, **values)
    line = json.dumps(entry, ensure_ascii=True)
    with result.open("a", encoding="utf8") as f:
        f.write(line + "\n")
    print(line, flush=True)


def read_peaks():
    for line in meter.stdout:
        ts, value = line.split()
        peaks.append((int(ts), float(value)))


def peak(start, end):
    return round(max((v for ts, v in peaks if start <= ts <= end), default=-1), 5)


def sample(page):
    data = page.evaluate("""() => {
        const v = document.querySelector("video");
        if (!v) return null;
        const e = v.buffered.length ? v.buffered.end(v.buffered.length-1) : 0;
        return {time:+v.currentTime.toFixed(3), buffered:+e.toFixed(3), paused:v.paused,
                muted:v.muted, volume:v.volume, ready:v.readyState, focus:document.hasFocus(),
                full:!!document.fullscreenElement, screen:innerHeight>=screen.height-8,
                bounds:[window.outerWidth,window.outerHeight,screen.width,screen.height],
                pip:document.pictureInPictureElement===v, decoded:v.webkitAudioDecodedByteCount};
    }""")
    return data


def reward_step(expected, command=None):
    if command:
        rewards.stdin.write(command + "\n")
        rewards.stdin.flush()
    if rewards.stdout.readline().strip() != expected:
        raise ValueError("reward flow failed at " + expected)
    report("reward-" + expected)


def begin(page):
    page.bring_to_front()
    page.goto(target, wait_until="domcontentloaded", timeout=26000)
    page.locator("video").first.wait_for(state="attached", timeout=12000)
    page.wait_for_function("document.querySelector('video')?.readyState>=2", timeout=15000)
    time.sleep(2.2)
    if page.locator(".bili-mini-close-icon:visible").count():
        page.locator(".bili-mini-close-icon:visible").first.click(timeout=2000)
    if sample(page)["paused"]:
        page.keyboard.press("Space")
        time.sleep(.6)
    page.locator("video").first.evaluate("""async (v, mode)=>{
        if (v.muted) v.muted=false;
        if (v.volume===0) v.volume=0.15;
        if (v.paused) await v.play();
        if(mode==='fullscreen') await v.requestFullscreen();
        if(mode==='pip') await v.requestPictureInPicture();
    }""", mode)
    initial=sample(page)
    for i in range(12):
        time.sleep(.8)
        during=sample(page)
        if i==1:
            report("loaded",reading=during)
            if during and during["paused"]:
                page.screenshot(path=str(profile/"paused.png"))
                page.keyboard.press("Space")
        if page.locator(".bili-mini-close-icon:visible").count():
            page.locator(".bili-mini-close-icon:visible").first.click(timeout=2000)
        if i>=2 and during and not during["muted"] and not during["paused"] and during["time"]>initial["time"]+.6:break
        if during and (during["paused"] or during["muted"]):
            page.locator("video").first.evaluate("v=>{v.muted=false; if(v.paused) return v.play()}")
    if not during or during["paused"] or during["time"]<=initial["time"] or during["muted"]:
        raise ValueError("no confirmed playback")
    if mode=="fullscreen" and not during["full"] or mode=="pip" and not during["pip"]:
        raise ValueError("mode unavailable")
    return during


def run(ctx):
    page=ctx.pages[0] if ctx.pages else ctx.new_page()
    report("starting", profile=profile.name)
    playing=begin(page)
    report("playing", reading=playing, audio=peak(now()-1500,now()))
    if rewards:
        reward_step("captured", "capture")
    extra=None
    if mode=="pip":
        # Prove the original player is still in its own window after switching tabs.
        time.sleep(2)
        extra=ctx.new_page()
        extra.bring_to_front()
        time.sleep(1.5)
        during=sample(page)
        report("background", reading=during, otherBlank=extra.url=="about:blank")
        if not during["pip"] or during["paused"]:return 12
    if rewards:
        reward_step("confirming", "show")
        time.sleep(.5)
        before_click=sample(page)
        report("beforeConfirm",reading=before_click,audio=peak(now()-800,now()))
        # The WPF test checks the actual foreground HWND. Automated pages can
        # report document.hasFocus() even with another desktop window active.
        if (not before_click or before_click["paused"] or
                before_click["buffered"] <= before_click["time"] or peak(now()-800,now())<=0):
            return 21
        clicked=now()
        reward_step("childForeground","confirm")
        reward_step("blocked")
    before=None
    started=lastlog=now()
    stopped=None
    while now()-started<(5500 if rewards else 110000):
        try: current=sample(page)
        except Error:
            time.sleep(.05)
            continue
        if not rewards and current and current["paused"] and current["time"]>59:
            time.sleep(.6)
        if not rewards and current and current["paused"] and page.locator(".bili-mini-close-icon:visible").count():
            report("sitePrompt")
            page.locator(".bili-mini-close-icon:visible").first.click(timeout=2000)
            page.locator("video").first.evaluate("v=>v.play()")
            continue
        if current is None or current["paused"]:
            stopped=now()
            report("transition", last=before, first=current, audioBefore=peak(stopped-2400,stopped-200))
            break
        if now()-lastlog>10000:
            report("progress",reading=current,audio=peak(now()-1500,now()))
            lastlog=now()
        before=dict(time=now(), reading=current)
        time.sleep(.045)
    if not stopped:
        report("timeout")
        return 13
    time.sleep(1)
    a=sample(page)
    time.sleep(2.1)
    b=sample(page)
    still=b is None and page.url=="about:blank" or a and b and b["paused"] and abs(b["time"]-a["time"])<.01
    report("stopped",stable=bool(still), blank=page.url=="about:blank",last=b,
           audioAfter=peak(stopped+750,now()),otherIntact=not extra or extra.url=="about:blank")
    if not still or (b and b["pip"]):return 14
    if rewards:
        after=peak(stopped+750,now())
        silence=next((t for t,value in peaks if t>=clicked and round(value,5)==0),None)
        report("reward-stop",pauseMs=stopped-clicked,silenceMs=silence-clicked if silence else None)
        if after!=0 or not silence or (extra and extra.url!="about:blank"):return 22
    if "--stop-only" in sys.argv:
        return 0
    # The operator signals only after the password-verified service reply. A DNS
    # cache hit alone does not mean the parent has granted more time.
    if rewards:
        reward_step("pending")
        reward_step("approved","approve")
        if rewards.wait(timeout=10)!=0:return 23
    else:
        report("waitingForBonus")
        deadline=now()+85000
        while now()<deadline:
            if (profile/"grant-confirmed").is_file(): break
            time.sleep(.24)
        else:return 15
    if extra:extra.close()
    time.sleep(1.5)
    if page.url!="about:blank" and sample(page):
        page.bring_to_front()
        page.locator("video").first.evaluate("async v=>{await v.play();await v.requestPictureInPicture()}" if mode=="pip" else "async v=>{await v.play();}")
        time.sleep(2.5)
        restored=sample(page)
        if not restored or restored["paused"] or restored["time"]<=b["time"]+.5:return 16
    else:
        restored=begin(page)
    report("restored",reading=restored,audio=peak(now()-1500,now()))
    if rewards and (restored["muted"] or peak(now()-1500,now())<=0):return 24
    return 0


def main():
    global meter,rewards
    meter=subprocess.Popen([str(root/'AudioPeak.exe')],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                           creationflags=subprocess.CREATE_NO_WINDOW)
    threading.Thread(target=read_peaks,daemon=True).start()
    try:
        if "--rewards" in sys.argv:
            rewards=subprocess.Popen([str(root/"Checks.exe"),str(root),"--reward-playback",str(profile)],
                stdin=subprocess.PIPE,stdout=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW,
                text=True,encoding="utf8")
            reward_step("ready")
        with sync_playwright() as runner:
            ctx=runner.chromium.launch_persistent_context(str(profile),channel=channel,headless=False,
                no_viewport=True, chromium_sandbox=True,
                args=["--no-first-run","--no-default-browser-check","--disable-sync",
                      "--disable-features=msEdgeFirstRunExperience,msEdgeFre,msEdgeStartupBoost"]+
                     (["--start-fullscreen"] if mode=="fullscreen" else ["--start-maximized"]))
            try:return run(ctx)
            finally:ctx.close()
    except Exception as exc:
        # Do not print navigation URLs or media titles.
        kind=type(exc).__name__
        text=str(exc)
        category=next((s for s in ("ERR_NAME_NOT_RESOLVED","ERR_CONNECTION_REFUSED","ERR_ABORTED",
          "ERR_TIMED_OUT","Timeout","NotAllowedError","NotSupportedError","mode unavailable",
          "no confirmed playback","ERR_CERT","ERR_FAILED","ERR_NETWORK_CHANGED") if s in text),"unknown")
        report("error",kind=kind,detail=category)
        return 20
    finally:
        if rewards:
            rewards.stdin.close()
            rewards.wait(timeout=25)
        meter.stdin.close()
        meter.wait(timeout=4)

if __name__=="__main__":
    sys.exit(main())
