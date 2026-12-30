# Rules trial (about 20 minutes)

Tries app blocking, the internet switch and home detection, then the lock once more. Nothing is installed.

**The PC's internet goes off for 3 minutes in part 1.** Finish downloads and online games first. If you control the PC with
RustDesk, you may lose the connection, so sit at the PC. Use an administrator account.

## Set up
1. Put `KidsPc-rules-trial.zip` and `PsExec64.exe` (from the first trial) in `C:\KidsPcTrial`.
2. Open Start, type `cmd`, right-click **Command Prompt**, choose **Run as administrator**.
3. Run these lines one at a time:

       cd /d C:\KidsPcTrial
       mkdir "C:\Program Files\KidsPcRulesTrial"
       tar -xf KidsPc-rules-trial.zip -C "C:\Program Files\KidsPcRulesTrial"

## Part 1: the rules (6 minutes, no lock)

    PsExec64.exe -s "C:\Program Files\KidsPcRulesTrial\service\KidsPc.Service.exe" trial rules

Let it run to the end. The time is shown at the start of each line it prints.

- [ ] 1. In the first minute it prints your router's address and MAC address, then `HOME`.
- [ ] 2. Open Roblox from the website. It closes within a second or two, and a `Closed ...` line appears.
- [ ] 3. Open Roblox from the Microsoft Store, if installed. The same happens.
- [ ] 4. From minute 1 it says `Internet OFF`. Websites fail, but the router's address still opens in a browser.
- [ ] 5. A video that was already playing also stops, once it has used up what it had loaded.
- [ ] 6. At minute 4 it says `Internet ON` and websites work again.
- [ ] 7. At minute 6 it says `The trial has ended. Its firewall rule is gone.`

If Roblox stays open: in Task Manager, find it under **Details**, right-click, **Open file location**. Note the name and folder.

## Part 2: stopping it early
Do this after a full run of part 1.
- [ ] 8. Run the same line again. After `Internet OFF`, press Ctrl+C. Websites work again within about 15 seconds.

If they don't, see "If the internet stays off" below, and tell me.

## Part 3: Ctrl+Alt+Del
**This one locks everyone signed in, you included.** Save open work first.

    PsExec64.exe -s "C:\Program Files\KidsPcRulesTrial\service\KidsPc.Service.exe" trial

Write down the PIN. The lock starts after 2 minutes.
- [ ] 9. On the PC's own keyboard, press Ctrl+Alt+Del. Count to 10 with that screen open, then choose Cancel. The lock is back.
- [ ] 10. Type one wrong PIN, then the right one.

## Optional: leaving home
Run part 1 again.
- [ ] **Hotspot:** join a phone hotspot. It says `AWAY`. Go back to the home network. It says `HOME`.
- [ ] **Router off:** switch the router off. Note how long `AWAY` takes to appear, if it does.

## Afterwards
Send back what you saw, a photo or copy of what part 1 printed, and these two files. The files contain no PIN.
- `C:\ProgramData\KidsPc\KidsPc.Service.log`
- `C:\ProgramData\KidsPc\KidsPc.Cover.log`

Wait 15 seconds after the last run, then delete `C:\Program Files\KidsPcRulesTrial`, `C:\ProgramData\KidsPc` and `C:\KidsPcTrial`.

## If the internet stays off
This can happen if the PC restarts, or loses power, while the internet is off. In a Command Prompt run as administrator:

    netsh advfirewall firewall delete rule name="KidsPc Trial Internet Off"
    netsh advfirewall firewall delete rule name="KidsPc Trial Internet Off (old)"

It is fine if either says `No rules match`.
