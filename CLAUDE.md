# Kids' PC control

Lets a parent lock the kids' Windows 11 PC, set timers and breaks, switch off its internet and block apps, from a web
page over home Wi-Fi without needing the internet. Everything runs on that PC: a service, a lock screen and the page.

## Documents

- `2026-12-28-kids-pc-control-design.md`: approved design. It decides any question the plan leaves open.
- `docs/superpowers/plans/2026-12-28-kids-pc-control.md`: the 9-task plan.
- `.superpowers/sdd/2026-12-28-kids-pc-control/progress.md`: decisions, deferred points and notes for later tasks.
  Read it before continuing the plan, and commit it when it changes. It is tracked; the rest of `.superpowers/` is
  git-ignored working files that exist only on this Mac, so never run `git clean -x`.

## Status

- Tasks 1-8 are built and reviewed. The user approved the control page as it is.
- All three Windows trials passed on the kids' PC (lock screen 2026-12-29, service 2026-12-30, rules 2026-12-31; one
  monitor).
- Installed on the kids' PC on 2026-12-31. The user ticked every check in `WINDOWS-INSTALL.md` and confirmed that a
  scheduled break locks the PC. Task 9 has not started: the next steps are at
  the end of `progress.md`.

## Build and test (on the Mac)

.NET 10, pinned in `global.json`. If `dotnet` is not found: `export PATH=/usr/local/share/dotnet:$PATH`

- Tests: `dotnet test` and `node --test "tests/page/*.test.mjs"`
- Windows programs: `./build.sh` writes them to `publish/`. They cannot run on the Mac.
- Try the page: `dotnet run --project src/KidsPc.DevHost`, then http://localhost:8444. It controls a pretend PC; its
  test PIN is at the top of `src/KidsPc.DevHost/Program.cs`.

## Layout

- `src/KidsPc.Core`: rules, PIN, saved state and setup (`Setup/`). No Windows code. Only `Controller` changes state. Put new
  logic here, where it can be tested on the Mac.
- `src/KidsPc.Web`: the API and the page (`wwwroot`, embedded in the DLL).
- `src/KidsPc.Cover`: the lock screen (WPF), on its own Windows desktop.
- `src/KidsPc.Service`: the Windows service. A thin layer over `Enforcer` in Core, which decides what happens each second.

## Keep true

- LOCK NOW always goes through: never delay it, queue it, cover it or make it move when pressed.
- The parent must never be locked out for good, and a failed save must not stop a lock.
- The page is reached by IP address only, with no `.local` name. Android is out of scope.
- The GitHub repo is public: commit no passwords, real addresses or personal details.
- The version is set only in `Directory.Build.props`. Add each change to `CHANGELOG.md`.
