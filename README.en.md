# MarsV · Website time limits for families

[简体中文](https://github.com/SamReyes798/marsv#marsv-网站时间管理) · **English**

MarsV is a free Windows app for families who share a PC. Set daily limits for individual sites or groups of sites, give your child a way to stop early, and let them earn red flowers they can trade for extra time with your approval.

[Download MarsV 1.5.0 for Windows x64](https://github.com/SamReyes798/marsv/releases/download/v1.5.0/MarsV-Setup-1.5.0-x64.exe) · [Release notes](https://github.com/SamReyes798/marsv/releases/tag/v1.5.0) · [SHA-256 checksum](https://github.com/SamReyes798/marsv/releases/download/v1.5.0/SHA256SUMS.txt)

**New in 1.5.0 — shared time.** Give Bilibili, Douyin and YouTube a combined allowance of 30 minutes a day. See how much time your child spent on each site and add time to the whole group. [Set up a shared limit](#share-time-across-sites)

<img src="docs/shared-overview-en.png" width="780" alt="The Entertainment group has 10 minutes left out of 30 across three sites">

**Switching languages**

MarsV supports English and Simplified Chinese. Choose **English** in the top right during setup. After installation, right-click the MarsV tray icon, open **Settings** (系统设置) and select **English** or **简体中文** at the top. Confirm with your MarsV administrator password. The change takes effect immediately and survives a restart.

## How MarsV works

You can keep using the same Windows account. There’s no browser extension to install. Parents manage website limits in **Settings** (系统设置). Children can open MarsV to see their total time across all managed sites and how many flowers they’ve earned.

### If my child switches browsers, does the timer start over?

No. Suppose you agree on 30 minutes of Bilibili a day. After 20 minutes in Chrome and 5 minutes in Edge, your child has **5 minutes left**. When time runs out, MarsV restricts access to Bilibili and tries to pause any player it can identify. Sites outside a shared group keep their own limits.

If an episode ends with time to spare, your child can choose **I’m done for today** (今天就看到这里), then **Confirm** (确认结束). This ends access to **all managed sites for the rest of the day** and gives up the unused time. Choosing **Let me think** (再想想) cancels the action.

Stopping early earns a red flower. The whole PC can earn one flower per day, including any flower a parent gives manually. Running out of time earns no flower and leaves previously earned flowers intact.

The examples below show a child with three flowers and a parent setting the reward at five flowers for ten extra minutes.

<p align="center">
  <img src="docs/child-view-en.png" width="44%" alt="Child’s view showing total time today, three of five red flowers, and the button to finish early">
  <img src="docs/reward-settings-en.png" width="50%" alt="Parent settings showing five flowers for ten extra minutes on the next viewing day">
</p>

### When can my child use the extra time?

By default, five flowers unlock the option to **Request 10 min** (申请 10 分钟). Choose an individual site or a shared group and enter your MarsV password to approve. MarsV deducts the flowers only after approval.

Suppose you approve ten extra minutes on Friday for a group with a daily limit of 30 minutes. Your child skips Saturday and visits a site in the group on Sunday. With the default settings, the group gets **40 minutes on Sunday** and returns to 30 minutes on Monday. You can also choose to grant time on the day you approve the request.

<details>
<summary>See how a child requests time and a parent reviews it</summary>

<p align="center">
  <img src="docs/time-request-en.png" width="44%" alt="Child’s view with all five flowers collected and a button to request ten minutes">
  <img src="docs/parent-review-en.png" width="50%" alt="Parent review screen with a website selector, password field, and buttons to approve or decline">
</p>
</details>

### Does my own browsing count too?

Yes. MarsV tracks website use on the PC and can’t tell who is watching. Before watching a video yourself, open **Settings** and choose **Pause** (暂停保护). Set a duration and enter your password. Protection resumes automatically when the pause ends. You can resume it sooner with **Resume** (恢复保护).

Usage and rewards stay on your PC. Standalone video apps, ordinary background tabs, and some floating players fall outside what MarsV can reliably track or stop. See [What MarsV can detect and block](#what-marsv-can-detect-and-block).

## Download and install

MarsV requires 64-bit Windows 10 or 11 and .NET Framework 4.8. Download the installer above or choose the `.exe` file on the [latest release page](https://github.com/SamReyes798/marsv/releases/latest). Double-click the file to begin. This release is unsigned, so Windows may show an unknown publisher warning.

The first installation requires Windows administrator approval. Create a separate MarsV administrator password of 8 to 128 characters and select **Install and start protection** (安装并开启保护). Store the password somewhere safe. This version has no online password recovery.

A new installation starts with a 30-minute daily limit for Bilibili. If MarsV is already installed, running the installer opens your existing copy without upgrading it.

Double-click the MarsV icon in the Windows notification area to see today’s usage and flower count. Closing the window leaves the timer running. When a site reaches its limit, the overlay shows only today’s usage.

## License

MarsV is available under the [MIT License](LICENSE). You may use it for free, including commercially, and modify, distribute, or sell copies. Include the copyright and permission notices in copies or substantial portions of the software. The installer contains the full license text.

## Set up rewards

Right-click the MarsV icon in the notification area and open **Settings** (系统设置) → **Rewards** (成长奖励) → **Reward rules** (奖励规则). You can turn rewards on or off, set a goal of 1–365 flowers, and choose 1–1,440 bonus minutes. The daily allowance for a site or shared group, including extra time, cannot exceed 1,440 minutes. If approval would exceed that limit, the child keeps the flowers.

The option to finish early appears once the child has used a managed site that still has time left. You can also use **Give a flower** (手动送花) to recognize a day your child chose to skip watching. Both ways of earning a flower share the same daily limit. Flowers carry over without a daily streak.

Your child can have one pending request at a time. In **Requests** (兑换审批), choose an individual site or a shared group and select **Approve** (批准兑换) or **Decline** (暂不批准). Saving rules, giving a flower, and reviewing a request each require the MarsV password. Declining, changing the reward terms, or disabling rewards clears the pending request without taking away flowers. Disabling rewards hides the child’s reward panel and preserves any approved time.

**Next viewing day** (下一个观看日) saves the bonus for the first timed visit to the chosen site or any site in the chosen group on a later date. **Day of approval** (批准当天) adds the time immediately. If your child has already finished for the day, a same-day bonus or manual extension reopens only the chosen site or group for the newly granted minutes.

## Share time across sites

In **Settings**, add the sites first, then select **Share time**. Create a group called “Video”, select Bilibili, Douyin and YouTube, and set a daily limit of 30 minutes. After 12 minutes on Bilibili and 8 on Douyin, your child has 10 minutes left across all three sites. When time runs out, all three are restricted together. A single extension reopens the group.

<img src="docs/shared-time-en.png" width="480" alt="Three sites selected with 20 minutes used and 10 minutes remaining today">

You can create several groups. Each needs at least two sites, and each site can belong to only one group. Only the group limit applies while a site is in a group. Changing membership recalculates today's total using the current members’ usage. Sites that leave keep today's usage and return to their individual limits. Dissolving a group cancels its extra time and reserved rewards. Deleting a site dissolves the group if fewer than two sites remain.

## Manage daily limits

Right-click the MarsV icon and select **Settings** (系统设置). Enter your MarsV password to view the website list and daily allowances. Close the parent panel when you’re done. Reopening it requires the password again.

**Add site** (添加网站). Paste a web link or type a domain, then set the daily limit in minutes. Leave the site name blank to use the domain. MarsV saves `www.bilibili.com`, `bilibili.com` and `*.bilibili.com` as `bilibili.com`, with one shared limit for the domain and all its subdomains. Enter `live.bilibili.com` to limit only that subdomain and its own subdomains. MarsV discards the scheme, port, path, query and fragment. Editing a rule preserves time already used that day.

**Add time** (加时). Choose a preset or enter a number of minutes. A manual extension applies only to today. Daily allowances reset at midnight according to the PC’s local date.

**Password protection.** You can add and edit sites, shared groups and daily limits for five minutes after opening Settings with your password. Saving does not extend this window. Closing Settings ends access immediately. If time runs out while editing, your entries stay in place while you enter your password again. Removing a site, dissolving a group, adding time, pausing or resuming protection, changing the password, stopping protection and uninstalling each require your password. Five consecutive incorrect attempts trigger a 60-second lockout. Viewing usage and closing the child’s window require no password.

**Stop protection** (安全与退出 → 停止保护并退出). This removes MarsV’s restrictions and stops its service. Opening MarsV again or restarting Windows starts the service again. Starting it manually may require Windows administrator approval.

**Uninstall** (安全与退出 → 卸载 MarsV). You can also uninstall through Windows Settings. Confirm Windows administrator access and enter the MarsV password. Uninstalling removes local settings and usage data. Restart Windows to finish removing files in use before reinstalling.

## What MarsV can detect and block

MarsV counts time when it can identify a managed site in the foreground browser. Native picture-in-picture in Chrome and Edge can continue to count after you switch tabs if MarsV can verify the original player. If the foreground page and the floating player share a limit, each second counts once and is recorded against the foreground site. Different limits accrue time independently.

MarsV samples the active local desktop session. It skips ordinary background tabs, unidentified windows, and time while the PC is locked or asleep. Switching windows can introduce about a second of variation. A sudden loss of power can lose the most recent few seconds of usage.

The desktop component uses Windows UI Automation to send matching domains to the local service. MarsV stores your language preference, rules, time, rewards, requests, pause status, and password verification data. It does not save full browsing histories, video titles, or page contents. Password verification uses a random salt and 600,000 iterations of PBKDF2-HMAC-SHA256.

When your child opens MarsV to finish early, the desktop component briefly remembers the most recently verified player in memory. It rechecks the window, process, page, media title, and service status before asking Windows to pause a uniquely matched session. If the match fails, background audio may continue. Returning to a restricted page triggers the foreground controls.

At the daily limit, MarsV covers each identified restricted browser window, centers today’s usage in it and requests a pause. New windows share the same limit. Other sites remain available. For recognized Bilibili videos, series, live streams, and some YouTube pages, it may navigate that tab to a local blank page to unload the player and stop buffered playback. The browser stays open and the system volume stays unchanged. Unsaved input or playback position may be lost.

In Chrome and Edge, the video player and the browser can both be in full screen. When time runs out, MarsV checks the active page and tries to exit each full-screen mode before unloading the verified player. If Windows cannot match the media title, audio may continue for a few seconds. After you grant time, go back or reopen the original page and press play.

For native picture-in-picture, MarsV checks the original window, tab marker, browser, and floating player before closing the matching video window.

The service also adds specific hostnames to the Windows hosts file. This applies across the PC. Coverage includes the main domain, common aliases, some observed subdomains, and common Bilibili live and short-link domains. Existing connections may remain open. Proxies, alternative DNS resolution, unlisted domains, multiple floating players, and missing browser accessibility or media information can limit enforcement.

The parent panel, desktop monitor, and Windows service run separately. Closing the panel leaves the service running. If the monitor exits unexpectedly, the service attempts to restrict managed domains after about five seconds. Reopen MarsV to restore monitoring. If you see **Check** (请检查), read the warning at the bottom of the parent panel. Windows administrators retain the ability to stop the service or remove files outside the app.

## Changes to Windows

After installation is confirmed, MarsV creates `%ProgramFiles%\MarsV`, a protected `State` directory, the automatic `MarsVGuard` service, a sign-in startup entry, an uninstall entry, and a Start menu shortcut where supported. It leaves Windows accounts unchanged and installs no root certificates, drivers, or browser extensions.

When blocking a site, the service updates the section between `# MarsV / BEGIN v1` and `# MarsV / END` in `%SystemRoot%\System32\drivers\etc\hosts` and flushes the local DNS cache. It preserves other entries and warns about conflicting mappings. Leave the marked section intact so MarsV can remove its own rules.

## Build and test

Open 64-bit PowerShell in the project root. The standard build uses Windows components and requires no package downloads.

```powershell
.\Build.ps1
.\Build.ps1 -Test
.\Build.ps1 -BrowserTest
```

The first command builds the single-file installer at `output\MarsV.exe`. The second runs automated checks and generates sample interface images. Named pipe tests need an interactive Windows session. The third opens isolated Chrome and Edge profiles against a local test page. Keep the browser in the foreground during that test.

These checks use temporary data under `output`. They do not install a service or change the system hosts file.

## Test playback on an installed PC

These optional checks open real videos and consume the PC’s actual website allowance. A parent should run them with enough time remaining. Use Python with Playwright and compile `Tests/AudioPeak.cs` separately as `output/AudioPeak.exe`. The meter reads audio output peaks without recording sound or changing the volume. Close other audio sources and avoid switching windows.

After running `Build.ps1 -Test`, replace `VIDEO_ID` with a public Bilibili video ID in the command you want to run.

```powershell
python Tests/LiveModes.py normal chrome VIDEO_ID --rewards
python Tests/LiveModes.py fullscreen msedge VIDEO_ID
```

The first command tests one flower for three minutes in an isolated WPF process with a temporary password and a simulated hosts file. It checks that the child’s window is in front, buffered playback stops, audio falls silent, a wrong password fails, and playback with sound resumes after approval. It leaves the installed app’s reward balance and approvals unchanged.

The second tests the installed service’s actual time limit. Supported modes are `normal`, `fullscreen`, and `pip`. Browser choices are `chrome` and `msedge`. Picture-in-picture mode switches to a blank test tab. Confirm that the service reached the limit, playback stopped, and audio fell silent. Check separately for site prompts, lost focus, or network interruptions.

At `waitingForBonus`, grant time in Settings. Once the service confirms the extension, create an empty file named `grant-confirmed` in that run’s `output/mode-…` directory. This signals the test to continue and cannot grant time itself.

The installed app also supports `MarsV.exe --bonus bilibili.com 1`. It accepts the password only as a single UTF-8 line piped to standard input. It rejects password arguments and regular file input. Exit code 0 means success. Code 27 means the extension was saved with a warning. Check the allowance and network status before retrying to avoid a duplicate extension.
