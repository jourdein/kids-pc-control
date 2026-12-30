# Installing on the kids' PC (about 40 minutes)

Do [WINDOWS-RULES-TRIAL.md](WINDOWS-RULES-TRIAL.md) first. This installs the app in **test mode**: every lock ends by itself after
2 minutes. Once everything works, one more command makes it permanent.

## Before you start
1. **Have an administrator account of your own**, with a password the kids don't know. Sign in to it once to be sure it works.
2. **Make the kids' account a standard one:** Settings, Accounts, Other users, choose their account, **Change account type**,
   **Standard User**. Their files and games stay.
3. **Sign the kids out** (Start, account picture, Sign out). Switching user is not enough.
4. **Be on your home network**, not on a phone hotspot.
5. Finish the clean-up at the end of the rules trial. Don't run the trials again once the app is installed.

## Install in test mode
1. Sign in to **your** account and put `KidsPc-setup.zip` in Downloads.
2. Open Start, type `cmd`, right-click **Command Prompt**, choose **Run as administrator**.
3. Run these lines one at a time:

       mkdir "C:\Program Files\KidsPcSetup"
       tar -xf "%USERPROFILE%\Downloads\KidsPc-setup.zip" -C "C:\Program Files\KidsPcSetup"
       "C:\Program Files\KidsPcSetup\service\KidsPc.Service.exe" install --test

   If you unlocked Command Prompt with another account's password, replace `%USERPROFILE%\Downloads` with the folder the zip is in.
4. Answer the questions. It names the account that will never be locked: that must be yours. Nothing shows while you type the PIN.
5. It ends with an address and a QR code.

- [ ] 1. It says `Done. Parental control is running.`

If a step fails, it undoes the changes. Send me a photo of the window.

## On your phone, on the home Wi-Fi
- [ ] 2. Scan the QR code. A certificate warning is expected the first time: choose **Advanced** or **Show Details** and go on.
      Before you do, check that the address is the one shown on the PC.
- [ ] 3. Sign in with your PIN. Then open the same address on your Mac.
- [ ] 4. In the router's settings, reserve this address for the PC.

## Try it, signed in as the kids
- [ ] 5. Press **LOCK NOW**. The PC locks at once. It unlocks by itself after 2 minutes, because of test mode.
- [ ] 6. Lock again and unlock with the PIN at the PC.
- [ ] 7. Roblox closes when it is opened (it is blocked from the start). Allow it on the page, and it opens.
- [ ] 8. Turn the internet off on the page. Websites fail, but your phone can still reach the page. Turn it on again.
- [ ] 9. Unplug the router's internet cable but leave the router on. **LOCK NOW** still works from the phone.
- [ ] 10. Add a break that starts in 6 or more minutes. The warning shows 5 minutes before, then the PC locks.
- [ ] 11. Lock the PC and restart it within the 2 minutes. It is locked again after signing in as the kids.
- [ ] 12. Sign in to your own account while the PC is locked. You are not locked.

## Make it permanent
Only when 1 to 12 are fine. Sign the kids out, then run this in the administrator Command Prompt:

    "C:\Program Files\KidsPcSetup\service\KidsPc.Service.exe" install

It keeps your PIN and breaks.
- [ ] 13. It says `Test mode is OFF.` Lock the PC, wait 3 minutes: it stays locked. Unlock it from the phone.

Then delete `C:\Program Files\KidsPcSetup` and the zip.

## If something goes wrong
All of these need the administrator Command Prompt.

| Problem | Do this |
|---|---|
| Forgot the PIN | `"C:\Program Files\KidsPc\service\KidsPc.Service.exe" reset-pin` |
| The address changed, or you need the QR code again | the same, ending in `address` |
| "Settings damaged" on the lock screen | the same, ending in `repair` |
| You want it gone | the same, ending in `uninstall` |
| The PC is locked and nothing works | Restart, sign in to **your** account, then run `uninstall` |

**Never delete `C:\ProgramData\KidsPc` or `C:\Program Files\KidsPc` by hand.** Use `uninstall`.

## Send back
What you ticked, a photo of anything unexpected, and these files (they contain no PIN). Copy them from the administrator
Command Prompt, because the folder is closed to other programs:

    copy "C:\ProgramData\KidsPc\*.log" "%USERPROFILE%\Desktop"
    copy "%TEMP%\KidsPc-setup.log" "%USERPROFILE%\Desktop"
