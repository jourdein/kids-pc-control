# SDD ledger — plan: docs/superpowers/plans/2026-12-28-kids-pc-control.md
Branch feat/kids-pc-control, base 78c2582. User approved: .NET 10 SDK install, multiple agents, building Task 1. Stop after Task 1 for the Windows trial result.

## Pre-flight scan
| Pair / task | Shared | Finding |
|---|---|---|
| 1-6 | LockDesktop.Run, LockWindow.xaml | 6 extends the trial window; signatures agree |
| 2-3 | Settings, ControlState | 3 consumes as defined; agree |
| 3-4 | Controller | every route has a method; agree |
| 4-5 | API | page uses only listed routes; agree |
| 3-6 | Controller.Current, Unlock(null) | agree; damaged store throws, 6 handles it |
| 6-7 | Enforcer.cs | sequential edits; agree |
| 4-8 | WebApp.Map | GAP: no task hosts the web app inside the service |
| 3-8 | StateStore.Save | installer writes the first settings directly; agree |
| 1 | self | git init, .gitignore, global.json already done by controller |
| 2, 3, 4, 5, 6, 7, 9 | self | tests and code agree |
| 8 | self | see gap above |

Ruling: Task 8 also hosts WebApp in the service on 0.0.0.0:8443 with its certificate — the spec needs it and no task owned it — small rework if misplaced.
Ruling: global.json pins SDK 10 (latestFeature) — Homebrew also installs 11 — none if wrong.
Task 1: implementer reported DONE_WITH_CONCERNS (c17a261, base 78c2582). SDK 10.0.405 verified.
Ruling: start the UI process on KidsPcLock via STARTUPINFO.lpDesktop instead of SetThreadDesktop on an STA thread — COM's hidden STA window can cause error 170 and waste the person's Windows trial — costs a small rework of LockDesktop; the plan's step 4 wording is superseded.
Task 1: rework 397582b done (new: LockDesktop.Supervise(string workerArguments, CancellationToken stop); Run is worker side). Review dispatched.
Task 1 review 1: Needs fixes. Important 1 (5-minute recovery limit can strand the person). Fix round 1 sent with Important 1 and Minors 1-4.
Ruling: include Minors 1-4 in round 1 — they affect the one Windows run a person must do by hand — small extra diff.
Parked: Minor 5 (split LockDesktop.cs) and Minor 6 (pure decision function with tests) — for Task 6, which builds on this file.
Task 1: round 1 fixes in 0e456ae; re-review dispatched. Note for Task 6: lock may flicker back when the worker ends early.
Task 1: fix round 1/5 (5 addressed, 0 open; commits 397582b..0e456ae)
Task 1: minor (deferred): Trial.cs:65-66 release before logging; Program.cs:20 refusal text uses the relative path
Task 1: code complete (commits 78c2582..0e456ae, review clean). WAITING for the person's Windows trial (steps 6-7) before Task 2.
User approved building Tasks 2-5 while the Windows trial runs. Stop before Task 6 until the trial result is in.
Ruling: overlapping or touching breaks count as one block for Until and NextBreakStart — "unlock until next break" should not relock halfway through a continuous break — small change in RuleEngine if wrong.
Task 2 dispatched, base 074a12a.
Task 2: implemented b08cdfa (Core 36/36), DONE_WITH_CONCERNS, none blocking. Review dispatched.
Task 2: complete (commits 074a12a..b08cdfa, review clean)
Ruling: Task 2 minors 1, 2, 5 are fixed at the start of Task 3 as a separate commit — same library, small — none if wrong. Minor 4 is covered by Task 3 RejectsBadInput.
Task 2: minor (deferred): away count restarts on sleep/restart, so sleeping at least every 5 min off home Wi-Fi avoids the away lock; tell the user at the end.
Ruling: Controller refuses to block Windows-critical processes and KidsPc itself — a mistaken "add app" would make the PC unusable — small list to maintain.
Ruling: a parent action takes effect in memory even if saving fails, and the error is surfaced — a full disk must not stop Lock now — state may be lost on restart in that case.
Task 3 dispatched, base b08cdfa.
Task 3: implemented 7e459a2, 01a71e6 (Core 117/117), DONE_WITH_CONCERNS, none blocking. AddApp creates apps already blocked. Review dispatched.
Task 3 review 1: Needs fixes. Important: 1 pause survives clock correction (locks parent out of PIN at PC); 2 repeat action after failed save not saved; 3 (plan-mandated) per-IP sources give the kids' PC unlimited tries. Fix round 1 sent.
Ruling: a pause with more than 5 minutes left is invalid and is dropped — the parent must never be locked out — a kid could gain 5 tries per BIOS clock change plus reboot, which is negligible.
Ruling: Important 3 — Task 4 maps loopback and every address of the PC itself to one source "web:this-pc", listens on IPv4 only, and Core drops expired pauses and caps PinFailures at 256 entries — supersedes the plan's "web: plus the caller's IP address" — small mapping function if wrong.
Ruling: round 1 also takes Task 3 minors 2, 3, 5, 6, 7, 8 and the missing tests in 9 — same files, cheap now. Minor 1 deferred (one hash under the lock). Minor 4: Task 6 must treat an exception from CheckPin as "try again", not a wrong PIN.
Task 3: round 1 fixes in 239dbad (Core 138/138); re-review dispatched.
Task 3: fix round 1/5 (3 Important + minors addressed, 0 open; commits 01a71e6..239dbad)
Task 3: complete (commits b08cdfa..239dbad, review clean)
Task 3: minor (deferred): StateStore.cs:29 backup read has no retry; hashing runs under the shared lock.
Carry to Task 6: catch ObserveHome save errors separately and still enforce Current; exception from CheckPin means "try again"; log inside Changed handlers.
Ruling: the page's files are embedded in KidsPc.Web.dll — no loose files, and DevHost and the service serve them the same way — small change if wrong.
Ruling: TestServer via UseTestServer is fine instead of WebApplicationFactory — the web project is a library with no entry point.
Task 4 dispatched, base 239dbad.
Task 4: implemented b9cce42 (Core 139/139, Web 87/87), DONE_WITH_CONCERNS, none blocking. Carry to Task 8: listen on IPv4 only; call Map before other middleware. Review dispatched.
Task 4 review 1: Needs fixes. Important 1: old-PIN sign-in can outlive a PIN change (reproduced 2/20). Fix round 1 sent with minors 1-5.
Ruling: Controller gains one locked SignIn(pin, source, session) and a ChangePin overload that adds the caller's session — closes the race for both — small API addition.
Ruling: Minor 3 — when the PIN is clearly correct and only saving fails, sign in anyway for this run — a full disk must not stop the parent locking the PC — supersedes "503 on save failure" for login; the session may be lost on restart. Wrong tries still count in memory.
Task 4: round 1 fixes in 87a91b3 (Core 143/143, Web 99/99); re-review dispatched.
Task 4: fix round 1/5 (6 addressed, 0 open; commits b9cce42..87a91b3)
Task 4: complete (commits 239dbad..87a91b3, review clean)
Ruling: the two small out-of-scope points (wrong current PIN with a failing disk gives 401; AddSession internal) go in as a separate first commit of Task 5 — none if wrong.
Carry to Task 6-8: log a failed TrySave.
Ruling: DevHost also serves http://localhost:8444 — the built-in browser may refuse a self-signed certificate; both listeners are loopback only and DevHost never ships — none if wrong.
Task 5 dispatched, base 87a91b3.
Task 5: implemented e6681b0, 69e6e84 (Core 143, Web 106), DONE_WITH_CONCERNS. Review dispatched.
Ruling: CancelTimer on a timer that is already due must not unlock — found by the Task 5 agent, real risk of an accidental unlock — goes into Task 5's fix round.
Carry to Task 8: save the time zone as an IANA name (Asia/Kuala_Lumpur), or the page falls back to the phone's zone.
Task 5 review 1: Needs fixes. Important: 1 LOCK NOW taps dropped by the 0.7s guard; 2 failure message erased by a later success; 3 stale status shown as live on resume; 4 timed-out PIN change leaves the parent unsure which PIN works. Fix round 1 sent with these, minors 1-10 and the CancelTimer fix.
Ruling: LOCK NOW is never guarded, queued or hidden behind a stale state — the safe action must always go through — a double tap on Unlock could relock, which is visible and harmless.
Ruling: minors 1-9 go into round 1, and minor 10 as a small fake-DOM or Node test of app.js if Node is present, with nothing added to the shipped page — the parent relies on this page — moderate diff.
The user is trying the running copy on 8443/8444 (started by the controller, do not stop it); the agent builds elsewhere and uses other ports.
Task 5: round 1 fixes in 9008feb (Core 144, Web 107, page 10/10); re-review dispatched.
Task 5: fix round 1/5 (16 addressed, 1 new open — stacked failure messages cover the status and LOCK NOW; commits 69e6e84..9008feb)
Ruling: round 2 also takes re-review minors 1-3 (requests sent hours later on resume, a guard test that cannot fail, copied days not checked) — the first can lock or unlock the PC long after the tap — small diff.
Task 5: minor (deferred): unlocking while away does not say it will lock again; PIN-change wording when the session still works.
Task 5: round 2 fixes in 2586c0f (Core 144, Web 107, page 26/26); re-review dispatched.
Task 5: fix round 2/5 (4 addressed, 0 open; commits 9008feb..2586c0f)
Task 5: complete (commits 87a91b3..2586c0f, review clean). Waiting on the user's page feedback (step 4) and the Windows trial.
Task 5: minor (deferred): failed "Keep locked" wording; lock failure outliving a lock made elsewhere; good news hidden while a failure shows; 10 s limit not covering internet/app/breaks/PIN; try the page on a real phone.
Task 5: controller found while showing the page — a tap on LOCK NOW's edge is lost: the :active style moves the button, so pointerup lands on lock-box and no click reaches the button. Important; fix round 3 sent.
Ruling: the edge-tap fix was made by the controller, not an agent (one CSS line) — verified in the browser with the exact tap that failed before; include it in the final whole-branch review.
STOPPED before Task 6: waiting for the user's Windows trial result and page feedback. DevHost is running on 8443/8444 for the user.
Task 5: complete (commits 87a91b3..8c0e148). User approved the control page as it is on 2026-12-29, no changes. Only the Windows trial result is still needed before Task 6.
Added on request after Task 5: version 0.1.0 (Directory.Build.props, shown at the bottom of the page), CHANGELOG.md, CLAUDE.md, private GitHub repo jourdein/kids-pc-control (3f0d138, 0a14b88). Controller-made; include in the final whole-branch review.
Ruling: this file is tracked in git although its folder is ignored (added with -f), so commit it whenever it changes — the user asked for the notes to be in the repo.
The user asked for v0.1.0 as a pre-release and for the repo to be public (2026-12-29). The trial zip was rebuilt with PathMap, so no Mac folder names are in it.
Windows trial PASSED on 2026-12-29: two runs, all five checks ticked by the user, log clean (locked in 1.0-1.7 s, focus on the PIN box, Default back after 60 s). One 1920x1080 monitor only; several monitors and a full-screen game are untested, so check both in Task 9.
User approved starting Task 6 on 2026-12-29. LICENSE, its CHANGELOG line and the ticks in WINDOWS-TRIAL.md stay uncommitted at the user's wish.
Ruling: enforcer logic goes in KidsPc.Core behind an interface — it can then be tested on the Mac — small move if wrong.
Ruling: a cover with no service for 2 minutes releases — never locked out for good; kids cannot stop the service — a dead service means no lock.
Ruling: with damaged settings, local Administrators are exempt and there is no PIN box — the exempt list cannot be read — a kid with an administrator account would be exempt, which setup already forbids.
Ruling: the cover verifies the pipe's server is SYSTEM in session 0 — a kid could create the pipe first and catch the PIN — small check.
Ruling: warnings give the real minutes left — a break can be added 2 minutes ahead — wording only.
Ruling: add `KidsPc.Service.exe trial` — starting the lock from a service is the next unproven step, and testing it before Tasks 7-8 is cheap — some extra code to remove later.
Task 6: implemented 2d50f71, 97fb0d7, a9f2b0d (Core 253, Web 107, page 27), DONE_WITH_CONCERNS, base 242bf1f. Review dispatched.
Task 6 review 1: Needs fixes. Important: 1 (plan-mandated) the lock only replaces a desktop named Default, so a tool such as Sysinternals Desktops gets past it; 2 slow or hung starts more than 15 s apart never reach the disconnect fallback. Fix round 1 sent with minors 1-4.
Ruling: while locked, cover every input desktop except KidsPcLock and Winlogon, Screen-saver included — a kid can use any name — supersedes the plan's "if Default has become active"; costs a screen saver not showing during a lock.
Ruling: if the lock cannot be kept in front, or its windows repeatedly fail, go to the disconnect fallback without the 30-second window — a lock that is up in name only is worse than the sign-in screen — a false alarm sends the kids to the sign-in screen until a parent unlocks from the phone.
Ruling: damaged settings on a test install do not unlock after 2 minutes — TestMode cannot be read; administrators are exempt — the parent signs in with their own account.
Carry to Task 8: %ProgramData%\KidsPc may already exist with a kid as owner or with links in it; take ownership and check, not only set permissions on a new folder.
Carry to Task 9: test the lock with Sysinternals Desktops running.
Task 6: round 1 fixes in a2d60ee (Core 298, Web 107); re-review dispatched. Ctrl+Alt+Del left no trace in the first trial's log, so the new trial must leave that screen up for 10 s.
Task 6: fix round 1/5 (5 addressed, 1 open — LockDesktop.ExitCode drops the worker's NotShown code after ready; commits a9f2b0d..a2d60ee). Fix round 2 sent, with the two minor watch gaps (LeaveWatch and FrontWatch around Winlogon visits) since they are in the same new code.
Task 6: round 2 fixes in ca8aeec (Core 319, Web 107); re-review dispatched.
Task 6: fix round 2/5 (3 addressed, 0 open; commits a2d60ee..ca8aeec)
Task 6: complete (commits 242bf1f..ca8aeec, review clean). Core 319, Web 107, page 27; build 0 warnings.
Task 6: minor (deferred): a purpose-written program can stay under the push limits and get about 15-20 s a minute; comment on CoverExit.NotShown; the desktop can show for 1-3 s after switching back to a session without a cover; warnings may not show over an exclusive full-screen game.
STOPPED before Task 7: waiting for the user's result of WINDOWS-SERVICE-TRIAL.md, above all Ctrl+Alt+Del held for 10 s.
Service trial PASSED on 2026-12-30: two runs, all checks ticked by the user, no errors. The service started the lock from session 0 (on screen in 1.2-1.9 s, focus on the PIN box, desktop back in 0.2-0.5 s after the PIN). Not confirmed by the logs: Ctrl+Alt+Del (no trace again), five wrong PINs then the automatic unlock (both runs ended with the PIN). Asked, not answered: which keyboard was used for Ctrl+Alt+Del, and whether the warning showed over full-screen Roblox.
User approved starting Task 7 with the extra logging on 2026-12-30. The ticks in WINDOWS-SERVICE-TRIAL.md stay uncommitted, like the first trial's.
Ruling: app blocking, internet switch and home probe run in their own loops, not in Enforcer.Tick — a slow ARP or firewall call must not delay a lock — supersedes the plan's "modify Enforcer.cs"; small move if wrong.
Ruling: no saved home gateway means the home check is off — otherwise the PC locks for good.
Ruling: NAT64 ranges are added to the internet block — they lead out of the home — none if wrong.
Ruling: if Windows Firewall is off, only log it — turning it on changes a setting the parent or an antivirus chose — internet off then silently does nothing. Carry to Task 8: the installer checks the firewall is on and says so.
Ruling: add `trial rules` with its own firewall rule name — firewall, Roblox names and gateway MAC are unproven on Windows — some extra code to remove later.
Known limit to tell the user: a renamed copy of a blocked program is not recognised.
Task 7 dispatched, base 7007ce3 plus this ledger commit.
Task 7: implemented fa46c62, ad23f46, a9c874f (Core 411, Web 107, page 27; build 0 warnings), DONE_WITH_CONCERNS (nothing run on Windows), base 4b3a25d. Review dispatched. For Task 8: AppRules.Roblox, GatewayProbe.CurrentMacs, InternetSwitch.RemoveRule, InternetSwitch.TurnedOffFor. CHANGELOG still needs its Task 7 line.
Task 7 review 1: Needs fixes. Important: 1 PsExec kills the trial on Ctrl+C, so no clean-up runs and the internet block stays, even after a restart. Fix round 1 sent with minors 1-3 (both removal commands, 8-byte SendARP buffer, log flooding).
Ruling: a separate guard process removes the trial's rule once the trial is gone; without a guard the trial does not turn the internet off — clean-up must not depend on the process that was killed — a restart mid-trial is covered by the instructions, not a startup task, to leave nothing else on the PC.
Ruling: keep SendARP for now and time a powered-off router in the trial — the brief names it, and the cache delay is unknown — swap to ResolveIpNetEntry2 if AWAY comes late or never.
Task 7: round 1 fixes in 65bf903 (Core 421, Web 107); re-review dispatched.
Task 7: fix round 1/5 (4 addressed, 0 open; commits a9c874f..65bf903)
Task 7: complete (commits 4b3a25d..65bf903, review clean). Core 421, Web 107, page 27; build 0 warnings.
Task 7: minor (deferred): if the guard dies mid-trial the console only says "Internet ON"; job breakaway refusal is only in the log; a proxy or VPN server on the home network still gets out; time a powered-off router (SendARP cache).
WAITING for the user's result of WINDOWS-RULES-TRIAL.md: firewall, Roblox names and paths, router MAC, Ctrl+C clean-up, Ctrl+Alt+Del log lines.
User approved starting Task 8 on 2026-12-30, while the rules trial is still to be run. Its result may still change Task 7's code.
Ruling: certificate valid 800 days and renewed by the service, not 10 years — Apple devices reject server certificates over 825 days (support.apple.com/103769), and the parent uses a Mac — costs one more browser warning about every two years.
Ruling: `install` over an existing install is the update path, and turns test mode off unless --test is given — there was no way to update or to leave test mode — small.
Ruling: the program keeps the name KidsPc.Service.exe — renaming gains nothing — the plan's KidsPc.exe is superseded.
Ruling: the inbound firewall rule is limited to the service program — a kid's program cannot take the port and catch the PIN from the phone — none if wrong.
Ruling: only the installing administrator is exempt, as planned; other administrator accounts are listed and must be confirmed as not the kids'.
Task 8: implemented 82cb6ff, 15fa6df, 2ca019f (Core 512, Web 116, page 27; build 0 warnings), DONE_WITH_CONCERNS (nothing run on Windows), base e03fb0b. Review dispatched.
Ruling: closing the lock screens for an update is asked through a file in the protected data folder, not a custom service control — Windows lets every local user send those — none if wrong.
Task 8 review 1: Needs fixes. Important 1: undoing a failed update can delete the only working version (path C reproduced). Fix round 1 sent with minors 1, 2, 4-10.
Ruling: all minors except 3 go into round 1 — a person tests this once by hand and it guards the PC being controlled — moderate diff.
Ruling: minor 3 (power loss between two renames) is accepted — a fraction of a second, install again recovers — the PC is uncontrolled until then.
Task 8: round 1 fixes in 4d2f77a, e46009e (Core 541, Web 116, page 27); re-review dispatched.
Task 8: fix round 1/5 (10 addressed, 0 open; commits 2ca019f..e46009e)
Task 8: complete (commits e03fb0b..e46009e, review clean). Core 541, Web 116, page 27; build 0 warnings.
Task 8: minor (deferred): the guard gives up after one look at a busy running-file, so retry for about 2 s; a left-over .old can be the wrong version to go back to; a failed DataFolder.Replace leaves its .new copy (with the PIN hash, protected) behind; power loss between two renames leaves the PC uncontrolled until install is run again; each crash may leave a small certificate key file.
Carry to Task 9: close the window during "Stopping parental control" and check that the service comes back; update with a kid signed in, and while locked; Safe Mode; real iPhone or Android phone and Mac accepting the certificate.
WAITING for the user's results of WINDOWS-RULES-TRIAL.md first, then WINDOWS-INSTALL.md (setup zip: publish/KidsPc-setup.zip, only on this Mac).
Rules trial PASSED on 2026-12-31: checks 1-10 ticked by the user, no errors in the logs. Confirmed by the logs: Roblox closed (RobloxPlayerBeta under the user's AppData\Local\Roblox\Versions); firewall rule in place for exactly minutes 1-4 with Windows Firewall on; after three early stops the guard found the rule gone within 0.2 s; Ctrl+Alt+Del switched to Winlogon for 23 s, then back to KidsPcLock; one wrong PIN, then the right one. Ctrl+Alt+Del is no longer an open point.
Rules trial, only from the user's ticks (the logs do not record it): router address, MAC and HOME; websites and video stopping. Not seen in the logs: a Microsoft Store path for Roblox, so the package name in AppRules is unproven. Not tried: AWAY by hotspot or by a powered-off router (SendARP cache stays open, carry to Task 9).
WAITING for the user's result of WINDOWS-INSTALL.md. No code changed, so publish/KidsPc-setup.zip is still the one to use.
Install done on the kids' PC on 2026-12-31: checks 1-13 ticked by the user. Confirmed by the logs (they end at 10:10:14): first install in test mode, page open 5 s later; LOCK NOW; PIN at the PC; Roblox closed; internet off for 19 s, then on; restart while locked (lock started before sign-in finished, on screen 0.5 s after the desktop appeared); an account switch during a lock with no lock screen in the other session; second install closed the covers cleanly and the page came back.
Not in the logs, only ticked: check 5, a test-mode unlock after 2 minutes (no "Test mode: unlocking" line); check 10, a break that locks (warned at 10:06:11 of a break in 3 minutes, so about 10:09, but no lock followed; an unlock from the page came at 10:08:21, and setup ran at 10:10:03, so a timed unlock, a removed break or signed-out kids would each explain it); check 13, a lock lasting over 2 minutes with test mode off (the logs were probably copied before it). Asked the user to run one break of 5 minutes or more, without unlocking, which covers 10 and 13.
Observed: when Windows shuts down during a lock, the service starts one or two more covers that fail harmlessly (0x40010004, "A desktop named KidsPcLock already exists").
For Task 9: the logs do not say why a lock started or ended (page, timer, break) or whether test mode is on, which made the above impossible to settle; consider logging both.
Scheduled break: the user confirmed on 2026-12-31 that the PC locked by itself when the break started (their word, no log seen). Check 10 is settled. Whether it was still locked after 3 minutes with test mode off (check 13) was ticked but not mentioned in that answer.
NEXT SESSION (the user asked on 2026-12-31 to save this for then; ask which parts to start):
1. Log why each lock starts and ends (page, timer, break, away, PIN, test mode), and whether test mode is on.
2. Fix the deferred minors listed above for Tasks 6, 7 and 8.
3. Write WINDOWS-TESTS.md for Task 9: Safe Mode, Task Manager, signing out during a lock, five wrong PINs, phone hotspot (AWAY after 5 minutes), powered-off router, stopping the service or opening its folder as the kids, Sysinternals Desktops, full-screen game, several monitors, Microsoft Store Roblox, updating while locked or with a kid signed in, closing the setup window during "Stopping parental control", uninstall.
4. Build a new publish/KidsPc-setup.zip (./build.sh). Installing over the current version keeps the PIN and breaks.
5. After the user's test results: the final whole-branch review.
Multiple agents are allowed only until 2027-01-04 08:00 Malaysia time.
