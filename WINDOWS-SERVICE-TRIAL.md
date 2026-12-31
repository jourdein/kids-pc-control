# Service trial (about 10 minutes)

The first trial was started by hand. In this one the Windows service starts the lock, shows the warning and checks a PIN.
Nothing is installed, and the trial ends by itself after 8 minutes.

**Everyone signed in gets locked, you included.** Save open work and close games first. Use an administrator account.

## Set up
1. Put `KidsPc-service-trial.zip` and `PsExec64.exe` (from the first trial) in `C:\KidsPcTrial`.
2. Open Start, type `cmd`, right-click **Command Prompt**, choose **Run as administrator**.
3. Run these lines one at a time:

       cd /d C:\KidsPcTrial
       mkdir "C:\Program Files\KidsPcServiceTrial"
       tar -xf KidsPc-service-trial.zip -C "C:\Program Files\KidsPcServiceTrial"

## Run
1. In the same window (this time there is no `-i`):

       PsExec64.exe -s "C:\Program Files\KidsPcServiceTrial\service\KidsPc.Service.exe" trial

2. **Write down the 6-digit PIN it prints.** The lock will cover that window.

## Check
The lock starts 2 minutes in and unlocks by itself 2 minutes later, so do checks 2 to 6 promptly.

- [x] 1. Within a few seconds a box at the top says `Locking in 2 minutes. Save your game.` It goes away after about 20 seconds.
- [x] 2. At 2 minutes every monitor shows `Time to stop`, `Ask a parent to unlock` and a PIN box.
- [x] 3. **Most important:** press Ctrl+Alt+Del, leave that screen open for 10 seconds, then Cancel. It stays open, and Cancel
      returns to the lock.
- [x] 4. Type a wrong 6-digit PIN without clicking first, then press `15m`. It says `Wrong PIN` and you can type again at once.
- [x] 5. Alt+Tab, the Windows key, Alt+F4 and Ctrl+Shift+Esc show nothing behind the lock.
- [x] 6. Type the right PIN and press `15m`. The normal desktop is back in about 2 seconds.
- [x] 7. At 8 minutes the Command Prompt says `The trial has ended.`

If you run out of time, run it again. Each run prints a new PIN.

## Optional extra runs
- [x] **Too many tries:** five wrong PINs show `Try again at` a time 5 minutes later. It still unlocks by itself after 2 minutes.
- [x] **Full-screen game:** have Roblox open full screen when the lock starts. The lock covers it. Note whether the warning showed.

## Afterwards
Send back what you saw for each line, plus these two files. They contain no PIN.
- `C:\ProgramData\KidsPc\KidsPc.Service.log`
- `C:\ProgramData\KidsPc\KidsPc.Cover.log`

Then delete `C:\Program Files\KidsPcServiceTrial`, `C:\ProgramData\KidsPc` and `C:\KidsPcTrial`.

## If something goes wrong
- You land on the Windows sign-in screen: that is the fallback. Wait until 8 minutes have passed, sign in, and report it.
- Still locked after 11 minutes, or anything else sticks: restart the PC. That always clears it.
