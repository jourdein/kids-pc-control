# Kids' PC control: design

Status: approved 2026-12-28. Items marked **(proposed)** were Claude's suggestions, approved with the design.

## Why

You want to decide when the kids' Windows 11 PC stops: at once from your phone, or automatically on a schedule. It must keep working without internet. Remote-control apps such as RustDesk do more than you need and sometimes fail to find the PC on local Wi-Fi.

## Goals

- Lock the PC from your phone over home Wi-Fi, with or without internet.
- Several breaks a day (e.g. 1-3pm and 4-6pm), different for each day of the week.
- One-off timer: "lock in 30 minutes".
- Turn the internet off, and block chosen apps such as Roblox.
- Unlock at the PC itself with a parent PIN.

## Not included

- Android, screen sharing, activity monitoring, control from outside the home, more than one PC.
- Separate rules per child: they share one Windows account, so the rules cover everyone on it.

It has failed if a lock is easy to get past, if it locks you out, or if finding the PC is unreliable.

## Approaches considered

1. **The PC runs its own service and control page. Chosen.** No extra hardware, account or cloud. Works only at home.
2. **An always-on hub (Raspberry Pi).** Better for several devices, but one more thing to buy and maintain.
3. **Microsoft Family Safety plus a small lock tool.** Least to build, but two places to manage, and parents report unreliable locks and schedules.

## How it behaves

### Lock screen

    +------------------------------------------+
    |               Break time                 |
    |            Back at 3:00pm                |
    |                                          |
    |       Parent PIN: [ _ _ _ _ _ _ ]        |
    |   Unlock for: 15m  30m  1h  Next break   |
    +------------------------------------------+

- Covers every monitor and blocks access to everything behind it. Open programs keep running, so unsaved games are not closed.
- Signing out, restarting or closing the lock screen does not remove the lock.
- The PIN works with no network. After 5 wrong tries, PIN entry at the PC pauses for 5 minutes **(proposed)**; unlocking from the phone still works.
- "Next break" unlocks until the next scheduled break starts.
- If an unlock runs out while the break is still on, the PC locks again.
- "Lock now" has no end time. It stays until a parent unlocks it.

### Which rule wins

1. The most recent parent action (Lock now, Unlock, or PIN) wins.
2. When a timed unlock ends, normal rules resume.
3. Without a parent action, the PC is locked if a break is on, a timer has run out, or it has been off the home network too long.

Unlocking does not lift an app block or restore the internet. Those have their own switches.

### Warnings

Breaks, timers and expiring unlocks show a message 5 minutes before **(proposed)**. "Lock now" is immediate.

### Block apps and internet

- A blocked app is closed whenever it starts. Roblox is covered in both its website and Microsoft Store versions.
- Internet off blocks everything outside the home network. The phone can still reach the PC.
- Both stay as set until you change them.

### Leaving the home network

After 5 minutes off the home network the PC locks **(proposed)**. The home network is recorded during setup, by Wi-Fi or cable; a phone hotspot does not count. An internet outage does not trigger this, but a dead router does. The PIN unlocks it in that case.

### Control page

    Kids' PC                    online
    [ LOCK NOW ]            [ Unlock ]
    Lock in:   15m   30m   1h
    Internet:  ON
    Roblox:    BLOCKED      + add app
    Breaks:    Mon  1-3pm, 4-6pm   edit

- Opens in any browser on the home network (phone or Mac) at the PC's fixed IP address, e.g. `https://192.168.1.50:8443`, using the same PIN. IP address only: no `.local` name.
- The installer ends by showing that address and a QR code to scan with the phone. Repeated wrong PINs are slowed down.
- The connection is encrypted. Each device shows a certificate warning the first time only.
- If the PC is off or asleep, the page does not open. Its schedule applies as soon as it is back on.

## How it is built (builder's calls)

- C# on .NET 10, compiled on the Mac: WPF for the lock screen, ASP.NET Core for the control page. It runs as a Windows service with system rights, plus a lock-screen and message program that the service starts in the kids' session.
- The kids' account must not be able to stop either part or change their files. If the lock-screen program dies while locked, the service restarts it, and falls back to the normal Windows lock if it can't.
- Rules, timers and lock state are saved on the PC and survive a restart. The PIN is stored only as a salted hash.
- Schedules use a time zone fixed at setup, because standard accounts may be able to change the Windows time zone.
- Internet off uses Windows Firewall, for IPv4 and IPv6.
- The app installs and uninstalls itself when run as administrator.
- Early test versions unlock themselves after 2 minutes.

## Setup needed

1. A separate administrator account for a parent, with a password the kids don't know. It is exempt from the lock screen.
2. The kids' shared account changed to a standard account.
3. A fixed address for the PC, set on the router.
4. Recommended: a BIOS password.

## Known limits

- Starting from a USB stick, resetting Windows, or changing the BIOS clock can get around it. A BIOS password makes these much harder.
- Anyone who learns the PIN can unlock it. It can be changed from the control page.

## Done when, tested on the real PC

- Lock now works from the phone with the router's internet disconnected.
- Two breaks in one day start and end on time with Wi-Fi off.
- Restarting, signing out, Ctrl+Alt+Del and Task Manager do not get past a lock.
- The PIN unlocks offline, and the PC locks again when the time is up.
- Both versions of Roblox are closed on launch while blocked.
- With internet off, websites fail but the control page still works.
- The parent account always signs in normally.
