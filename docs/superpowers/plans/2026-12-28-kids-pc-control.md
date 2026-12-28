# Kids' PC Control Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows 11 service that locks the kids' PC on a schedule, on a timer, or on command from a browser on the home network, with a parent PIN to unlock at the PC.

**Architecture:** All rules live in a pure, clock-injected library that runs and is tested on the Mac. A web project exposes them over HTTPS and is also tested on the Mac. A thin Windows service applies the decisions (lock screen, firewall, process blocking), and a WPF program draws the lock screen and warnings.

**Tech Stack:** C# / .NET 10, ASP.NET Core, WPF, xUnit, QRCoder; plain HTML/CSS/JS for the control page.

**Spec:** `2026-12-28-kids-pc-control-design.md` (workspace root)

## Global Constraints

- Core and Web target `net10.0`; Service and Cover target `net10.0-windows` with `<EnableWindowsTargeting>true</EnableWindowsTargeting>`.
- Publish self-contained for `win-x64`. Nothing else may need installing on the PC.
- No feature may need internet. The control page loads no external fonts, scripts or images.
- Control page address: `https://<PC's IP>:8443`. IP address only; no `.local` name.
- PIN: exactly 6 digits. 5 wrong tries pause that source for 5 minutes; a pause at the PC never affects the phone.
- Warning: 5 minutes before a lock. Off-home grace: 5 minutes. Unlock choices: 15m, 30m, 1h, next break.
- Test installs unlock any lock after 2 minutes.
- Never log a PIN or a session token.
- Steps marked **[Windows]** cannot run on the Mac: a person runs them on a Windows 11 machine and reports the result. Never mark one passed without that report.

## Review Focus

1. Overnight breaks (9pm-7am) stay locked across midnight and end on the next day. Task 2.
2. Restarting the PC does not reset wrong-PIN pauses, timers or an away-from-home lock. Tasks 2, 3.
3. Waking from sleep does not cause a false "away from home" lock while Wi-Fi reconnects. Task 2.
4. A settings file damaged by a power cut recovers from the backup rather than losing the rules. Task 3.
5. Safe Mode does not get past the lock. Task 8.

## File Structure

    KidsPc.sln
    src/KidsPc.Core/      Models.cs  RuleEngine.cs  HomeMonitor.cs  PinHasher.cs
                          PinGate.cs  StateStore.cs  Controller.cs
    src/KidsPc.Web/       WebApp.cs  Sessions.cs  wwwroot/{index.html,app.css,app.js}
    src/KidsPc.DevHost/   Program.cs             runs the page on the Mac with fake data
    src/KidsPc.Service/   Program.cs  Enforcer.cs  SessionLauncher.cs  CoverPipe.cs
                          AppBlocker.cs  InternetSwitch.cs  GatewayProbe.cs
                          Installer.cs  Certificate.cs
    src/KidsPc.Cover/     App.xaml  LockDesktop.cs  LockWindow.xaml  WarningWindow.xaml
    tests/KidsPc.Core.Tests/   tests/KidsPc.Web.Tests/
    build.sh   WINDOWS-TESTS.md

---

### Task 1: Project setup and lock-screen trial

The lock screen is the riskiest part, so prove it on Windows before building on it.

**Files:** Create the solution and projects above, `.gitignore`, `build.sh`, `src/KidsPc.Cover/LockDesktop.cs`, `src/KidsPc.Cover/LockWindow.xaml`

**Interfaces:**
- Produces: `static class LockDesktop { static int Run(Func<Window> createWindow, CancellationToken stop); }`
- Produces: `./build.sh`, which writes `publish/service/` and `publish/cover/`

- [ ] **Step 1:** With the user's approval, install the .NET 10 SDK on the Mac. Check: `dotnet --version` prints `10.`.
- [ ] **Step 2:** `git init`, create the solution and projects with an empty test in each test project. Run `dotnet test`. Expected: PASS.
- [ ] **Step 3:** Write `build.sh`: `dotnet publish -c Release -r win-x64 --self-contained` for Service and Cover. Run it. Expected: both folders contain an `.exe`.
- [ ] **Step 4:** Implement `LockDesktop.Run`. Create the desktop `KidsPcLock` with access for SYSTEM only; on a new STA thread call `SetThreadDesktop` before creating any window; then `SwitchDesktop`. Every 500 ms, switch back if the `Default` desktop has become active, but leave the Windows sign-in desktop alone. On stop, return to `Default` and close the desktop.
- [ ] **Step 5:** Add a `--trial` mode that shows a PIN box on every monitor and always exits after 60 seconds.
- [ ] **Step 6: [Windows]** Run the trial as SYSTEM in the signed-in session (`psexec -s -i KidsPc.Cover.exe --trial`). Expected: digits can be typed; Alt+Tab, the Windows key and Ctrl+Shift+Esc reveal nothing; cancelling Ctrl+Alt+Del returns to the lock; the desktop comes back after 60 seconds.
- [ ] **Step 7:** If step 6 fails, stop and bring the result to the user. Fallback to propose: a topmost full-screen window, backed by the normal Windows lock.
- [ ] **Step 8:** Commit: `feat: project setup and lock screen trial`

### Task 2: Rules

**Files:** Create `Models.cs`, `RuleEngine.cs`, `HomeMonitor.cs`; Test `RuleEngineTests.cs`, `HomeMonitorTests.cs`

**Interfaces:**
- Produces:

```csharp
record Break(DayOfWeek Day, TimeOnly Start, TimeOnly End);   // End < Start: ends next day
record BlockedApp(string Id, string Name, string[] ProcessNames, string[] PathContains, bool Blocked);
record Settings(string TimeZoneId, Break[] Breaks, BlockedApp[] Apps, bool InternetOn,
                string[] HomeGatewayMacs, string[] ExemptSids, string PinHash, bool TestMode);
enum ActionKind { None, LockNow, Unlock }
record PinFailures(int Count, DateTimeOffset? PausedUntil);
record Session(string TokenHash, DateTimeOffset ExpiresAt);
record ControlState(ActionKind Action, DateTimeOffset? UnlockUntil, DateTimeOffset? TimerAt,
                    bool AwayLocked, Dictionary<string, PinFailures> PinFailures, Session[] Sessions);
enum LockReason { None, LockNow, Break, Timer, Away }
record Decision(bool Locked, LockReason Reason, DateTimeOffset? Until);

static class RuleEngine {
  static Decision Evaluate(Settings s, ControlState c, DateTimeOffset now);
  static DateTimeOffset? NextBreakStart(Settings s, DateTimeOffset now);          // strictly after now
  static DateTimeOffset? LockWithin(Settings s, ControlState c, DateTimeOffset now, TimeSpan window);
}
class HomeMonitor { bool Observe(bool atHome, bool awayLocked, DateTimeOffset now); }  // new AwayLocked
```

- [ ] **Step 1:** Write failing tests. Time zone `Asia/Kuala_Lumpur`; Monday breaks 13:00-15:00 and 16:00-18:00.

| Test | Expected |
|---|---|
| `BothBreaksLock` | 12:59 open; 13:00 locked until 15:00; 15:00 open; 16:30 locked until 18:00 |
| `OvernightBreakCrossesMidnight` | Mon 21:00-07:00: locked Tue 06:59, open Tue 07:00 |
| `SaturdayNightRunsIntoSunday` | Sat 21:00-07:00: locked Sun 03:00 |
| `OverlappingBreaksEndAtTheLaterEnd` | 13:00-15:00 plus 14:00-16:00: `Until` is 16:00 |
| `LockNowHasNoEnd` | `Locked`, reason `LockNow`, `Until == null` |
| `UnlockBeatsBreakThenBreakResumes` | unlocked at 13:10 for 30m: open 13:39, locked 13:40 |
| `UnlockBeatsAwayLock` | open while the unlock lasts, locked (`Away`) when it ends |
| `TimerLocksWithNoEnd` | open before `TimerAt`; locked from then on, `Until == null` |
| `NextBreakFromInsideABreak` | at 13:30 returns 16:00 |
| `NextBreakWithNoBreaks` | returns null |
| `WarnsFiveMinutesBeforeBreak` | `LockWithin` 5m at 12:55 returns 13:00; at 12:54 returns null |
| `NoWarningWhenUnlockCoversTheBreak` | unlocked until 13:30: at 12:56 null, at 13:26 returns 13:30 |
| `NoWarningWhenUnlockEndsOutsideABreak` | unlock ends 15:30: at 15:26 null |

- [ ] **Step 2:** Write failing `HomeMonitor` tests: away 4m59s gives false; 5m gives true; returning home gives false; an existing `awayLocked` stays true on a new instance until home is seen (restart); a gap over 30 seconds between observations restarts the 5 minutes (sleep).
- [ ] **Step 3:** Run `dotnet test tests/KidsPc.Core.Tests`. Expected: FAIL.
- [ ] **Step 4:** Implement. `Evaluate` order: a timer whose time has come, active unlock, LockNow, break, away. `LockWithin` tests each candidate time (timer, unlock end, break starts) with `Evaluate` and returns the earliest that locks; it returns null if already locked.
- [ ] **Step 5:** Run the tests. Expected: PASS. Commit: `feat: lock rules`

### Task 3: PIN, saved state and parent actions

**Files:** Create `PinHasher.cs`, `PinGate.cs`, `StateStore.cs`, `Controller.cs`; matching test files

**Interfaces:**
- Consumes: Task 2 types
- Produces:

```csharp
static class PinHasher { static string Hash(string pin); static bool Verify(string pin, string hash); }
enum PinResult { Ok, Wrong, Paused }
class StateStore(string directory) { (Settings, ControlState)? Load(); void Save(Settings s, ControlState c); }
class Controller(StateStore store, TimeProvider clock) {
  Settings Settings { get; }  ControlState State { get; }  Decision Current { get; }
  event Action? Changed;
  PinResult CheckPin(string pin, string source);     // "pc" or "web:<ip>"
  DateTimeOffset? PausedUntil(string source);
  void LockNow();
  void Unlock(int? minutes);                         // 15, 30, 60; null = next break, or 24h if none
  bool LockIn(int minutes);                          // false if already locked
  void CancelTimer();
  void SetBreaks(Break[] breaks);
  void SetInternet(bool on);
  void SetAppBlocked(string id, bool blocked);
  void AddApp(string name, string processName);  void RemoveApp(string id);
  bool ChangePin(string current, string next, string source);
  void ObserveHome(bool atHome);
  void AddSession(Session s);  bool HasSession(string tokenHash);
}
```

- [ ] **Step 1:** Write failing tests with `FakeTimeProvider` and a temporary folder:
  - `HashIsSaltedAndVerifies`: the same PIN hashed twice differs; both verify; a wrong PIN does not.
  - `FifthWrongPinPausesThatSourceOnly`: the 5th wrong try on `pc` makes the 6th `Paused`, even with the right PIN; `web:1.2.3.4` still gets `Ok`; after 5 minutes `pc` gets `Ok`.
  - `CorrectPinClearsFailures`: 4 wrong, 1 right, 4 wrong is not paused.
  - `PauseTimerAndLockSurviveRestart`: a second `Controller` on the same folder sees all three.
  - `DamagedFileUsesBackup`: truncate `state.json`; `Load` returns the previous save.
  - `BothFilesDamagedThrows`: throws `InvalidDataException`.
  - `UnlockClearsLockNowAndPendingTimer` and `LockNowClearsUnlockAndTimer`.
  - `TimerSetDuringUnlockStillFires`: unlock 1h, then `LockIn(15)`: locked at 15m.
  - `LockInWhileLockedIsRefused`: returns false, state unchanged.
  - `UnlockToNextBreakWithNoBreaksLasts24Hours`: `Unlock(null)` sets `UnlockUntil` to 24 hours ahead, and opens the PC after `LockNow` and while `AwayLocked`.
  - `RejectsBadInput`: a break with `Start == End`, a PIN that is not 6 digits, and unlock minutes outside the list each throw `ArgumentException`.
  - `ChangingPinEndsSessions`.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement. Hash with PBKDF2-SHA256, 600,000 iterations, 16-byte salt. `Save` writes a temporary file, flushes it to disk, then `File.Replace` with `state.json.bak`. `Controller` serialises every call with one lock and saves before raising `Changed`.
- [ ] **Step 4:** Run. Expected: PASS. Commit: `feat: PIN, saved state and parent actions`

### Task 4: Web API

**Files:** Create `WebApp.cs`, `Sessions.cs`; Test `ApiTests.cs`

**Interfaces:**
- Consumes: `Controller`
- Produces: `static class WebApp { static void Map(WebApplication app, Controller c, Func<string[]> runningApps); }`

| Request | Body | Result |
|---|---|---|
| `POST /api/login` | `{pin}` | 204 with cookie; 401 wrong; 429 `{pausedUntil}` |
| `GET /api/state` | | `{now, locked, reason, until, unlockUntil, timerAt, nextBreak, internetOn, apps, breaks}` |
| `POST /api/lock` | | 204 |
| `POST /api/unlock` | `{minutes}`: 15, 30, 60 or null | 204 |
| `POST` / `DELETE /api/timer` | `{minutes}`, 1-720 | 204; 409 if already locked |
| `PUT /api/breaks` | `[{day,start,end}]` | 204 |
| `PUT /api/internet` | `{on}` | 204 |
| `GET /api/running-apps` | | process names, for "add app" |
| `POST /api/apps`, `PUT` / `DELETE /api/apps/{id}` | `{name,processName}` / `{blocked}` | 204 |
| `PUT /api/pin` | `{current,next}` | 204; 401 |

- [ ] **Step 1:** Write failing tests with `WebApplicationFactory`: every route except login and static files returns 401 without a cookie; login then lock makes `/api/state` report `locked: true`; the 6th try after 5 wrong PINs returns 429; invalid bodies return 400; the cookie is `HttpOnly`, `Secure` and `SameSite=Strict`; a session still works after rebuilding the app on the same folder.
- [ ] **Step 2:** Run `dotnet test tests/KidsPc.Web.Tests`. Expected: FAIL.
- [ ] **Step 3:** Implement. Session token: 32 random bytes, 30 days; only its SHA-256 is saved. PIN source: `web:` plus the caller's IP address.
- [ ] **Step 4:** Run. Expected: PASS. Commit: `feat: control API`

### Task 5: Control page

**Files:** Create `wwwroot/index.html`, `app.css`, `app.js`, `src/KidsPc.DevHost/Program.cs`

**Interfaces:** Consumes the Task 4 API.

- [ ] **Step 1:** Build `DevHost`: the Task 4 app on `https://localhost:8443`, a temporary folder, PIN `123456`, Roblox and the spec's Monday breaks.
- [ ] **Step 2:** Build the page to the spec's sketch: PIN screen; status; LOCK NOW; Unlock with 15m / 30m / 1h / Next break; Lock in 15m / 30m / 1h with Cancel; Internet switch; app switches and add app; break editor per day, showing "ends next day" for overnight breaks; change PIN. Read `/api/state` every 3 seconds. If it stops answering, show "Can't reach the PC. It may be off or asleep." and disable the buttons.
- [ ] **Step 3:** Run `dotnet run --project src/KidsPc.DevHost` and check in a browser at 375px wide and at desktop width: every control works, two tabs stay in step, no request leaves localhost, and the message appears when DevHost stops.
- [ ] **Step 4:** Show the user the page and make the changes they ask for. Commit: `feat: control page`

### Task 6: Lock screen and warnings on Windows

**Files:** Create `CoverPipe.cs`, `SessionLauncher.cs`, `Enforcer.cs`, `Program.cs`; complete `LockWindow.xaml`; create `WarningWindow.xaml`

**Interfaces:**
- Consumes: `Controller`, `LockDesktop.Run`
- Produces:

```csharp
record CoverView(string Title, string? BackAt, DateTimeOffset? PinPausedUntil);  // service -> cover
record PinAttempt(string Pin, int? Minutes);                                     // cover -> service
static class SessionLauncher {
  static int StartCover(uint sessionId);                    // as SYSTEM, in the user's session
  static void ShowWarning(uint sessionId, string text);     // as the signed-in user
  static IReadOnlyList<(uint Id, string Sid)> ActiveSessions();
}
```

- [ ] **Step 1:** Implement the pipe `KidsPc.Cover`, SYSTEM access only, one JSON object per line.
- [ ] **Step 2:** Implement `Enforcer`, a one-second loop. For each active session whose SID is not in `ExemptSids`, run the cover while `Current.Locked` and stop it otherwise. If the cover exits while locked, restart it; after 3 exits in 30 seconds, call `WTSDisconnectSession` on every tick instead.
- [ ] **Step 3:** Text on the lock screen: `Break time` / `Back at 3:00pm` for a break; `Time to stop` / `Ask a parent to unlock` for Lock now and timers; `Not on home Wi-Fi` / `Reconnect to unlock` when away. A wrong PIN shows `Wrong PIN`; a pause shows `Try again at 3:05pm`.
- [ ] **Step 4:** When `LockWithin` 5 minutes first returns a time, show once: `Break time in 5 minutes. Save your game.` plus `Back at 3:00pm` for a break, or `Locking in 5 minutes. Save your game.` otherwise.
- [ ] **Step 5:** If the store throws `InvalidDataException`, lock with `Settings damaged. Sign in as the parent to repair.`
- [ ] **Step 6:** In `TestMode`, call `Unlock(null)` once a lock has lasted 2 minutes.
- [ ] **Step 7:** Run `./build.sh` and `dotnet test`. Expected: both succeed. Commit: `feat: lock screen and warnings`

### Task 7: App blocking, internet switch and home detection

**Files:** Create `AppBlocker.cs`, `InternetSwitch.cs`, `GatewayProbe.cs`; modify `Enforcer.cs`

**Interfaces:**
- Produces: `AppBlocker.Tick(BlockedApp[] apps, string[] exemptSids)`, `InternetSwitch.Apply(bool on)`, `GatewayProbe.CurrentMacs(): string[]`

- [ ] **Step 1:** `AppBlocker`: each second, end processes in non-exempt sessions whose name matches `ProcessNames` or whose path contains a `PathContains` entry. Roblox defaults: `RobloxPlayerBeta`, `RobloxPlayerLauncher`, path `ROBLOXCORPORATION.ROBLOX`. Confirm the names on the PC.
- [ ] **Step 2:** `InternetSwitch`: add or remove the outbound block rule `KidsPc Internet Off`, and re-check it every 30 seconds. Block these public addresses, which leaves the home network reachable:

```
1.0.0.0-9.255.255.255, 11.0.0.0-126.255.255.255, 128.0.0.0-169.253.255.255,
169.255.0.0-172.15.255.255, 172.32.0.0-192.167.255.255, 192.169.0.0-223.255.255.255, 2000::/3
```

- [ ] **Step 3:** `GatewayProbe`: the MAC address of the default gateway on every connected adapter, using `SendARP`. At home means any of them is in `HomeGatewayMacs`. Pass the result to `Controller.ObserveHome` every 10 seconds.
- [ ] **Step 4:** Run `./build.sh` and `dotnet test`. Expected: both succeed. Commit: `feat: app, internet and home network rules`

### Task 8: Install and uninstall

**Files:** Create `Installer.cs`, `Certificate.cs`; modify `Program.cs`

**Interfaces:** Produces commands `KidsPc.exe install [--test] | uninstall | address | reset-pin | repair`, all requiring administrator.

- [ ] **Step 1:** `install`: list the accounts with administrator rights and stop unless the parent confirms none belongs to the kids; ask for the PIN twice; record the time zone, the home gateway MAC and the installing administrator's SID; copy to `%ProgramFiles%\KidsPc`; store data in `%ProgramData%\KidsPc`, readable only by SYSTEM and Administrators.
- [ ] **Step 2:** Register the `KidsPc` service: automatic start, LocalSystem, restart on failure, and listed under `SafeBoot\Minimal` and `SafeBoot\Network` so it also runs in Safe Mode. Allow inbound TCP 8443 from the local subnet only.
- [ ] **Step 3:** Create a 10-year self-signed certificate for the PC's IP address. Print the address and a QR code (QRCoder). `address` does this again if the IP has changed.
- [ ] **Step 4:** `uninstall` removes the service, both firewall rules, the Safe Mode entries, files and data. `reset-pin` sets a new PIN. `repair` replaces damaged settings by asking the setup questions again.
- [ ] **Step 5:** Run `./build.sh`. Expected: succeeds. Commit: `feat: installer`

### Task 9: Test on Windows

**Files:** Create `WINDOWS-TESTS.md` with the steps below, plus setup instructions for the parent account, standard kids' account, router address reservation and BIOS password.

- [ ] **Step 1: [Windows]** Create the parent administrator account and confirm it can sign in. Only then make the kids' account standard. Run `KidsPc.exe install --test`.
- [ ] **Step 2: [Windows]** Check each one:
  - The QR code opens the page on the phone; the address opens it on the Mac.
  - Lock now works with the router's internet unplugged.
  - Two breaks in one day start and end on time with Wi-Fi off; the warning appears 5 minutes before.
  - Restarting, signing out, Ctrl+Alt+Del, Task Manager and Safe Mode do not get past a lock.
  - The PIN unlocks offline, and the PC locks again when the time is up.
  - Five wrong PINs pause the PC but not the phone, including after a restart.
  - Both versions of Roblox close on launch while blocked.
  - With internet off, websites fail and the control page still works.
  - Joining a phone hotspot locks the PC after 5 minutes; waking from sleep at home does not.
  - The kids' account cannot stop the service, end the lock screen, or open the data folder.
  - The parent account always signs in normally.
  - `uninstall` leaves nothing behind.
- [ ] **Step 3:** Fix failures, adding a Core or Web test wherever the cause is there, and repeat the failed checks.
- [ ] **Step 4: [Windows]** Uninstall the test version, install without `--test`, and repeat the restart and PIN checks. Commit: `docs: Windows test results`
