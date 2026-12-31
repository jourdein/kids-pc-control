# Lock screen trial (60 seconds)

Use a 64-bit Intel/AMD Windows 11 PC. Save open work and close games first.

## Set up
1. Download `KidsPc-trial.zip` from https://github.com/jourdein/kids-pc-control/releases/tag/v0.1.0 and extract it to `C:\KidsPcTrial`. `KidsPc.Cover.exe` should be directly inside.
2. Download PsTools from Microsoft: https://learn.microsoft.com/sysinternals/downloads/psexec
   Copy `PsExec64.exe` from it into `C:\KidsPcTrial`.

## Run
1. Open Start, type `cmd`, right-click **Command Prompt**, choose **Run as administrator**.
2. Run these two lines:

       cd /d C:\KidsPcTrial
       PsExec64.exe -s -i "%CD%\KidsPc.Cover.exe" --trial

3. Accept the PsExec licence if it asks. The lock screen should appear within a few seconds.

## Check during the 60 seconds
- [x] Every monitor is covered, with a countdown.
- [x] You can type digits straight away, without clicking (they show as dots; no PIN is checked).
- [x] Alt+Tab, the Windows key and Ctrl+Shift+Esc show nothing behind it.
- [x] Ctrl+Alt+Del, then Cancel, comes back to the lock.
- [x] After 60 seconds your normal desktop returns by itself.

## Afterwards
Send back what you saw for each line, plus `C:\KidsPcTrial\KidsPc.Cover.log`. Typed digits are not in it.

## If something goes wrong
- Nothing appears: send the log. If there is no log, send the text from the Command Prompt.
- Still locked after about 70 seconds: press Ctrl+Alt+Del and sign out, or restart the PC. Nothing is installed, so a restart clears it.

When finished, delete `C:\KidsPcTrial`.
