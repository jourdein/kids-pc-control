# Changelog

Versions follow [semver](https://semver.org). The number is set in `Directory.Build.props`.

## Unreleased

- Lock screen with a working PIN, warnings before a lock, and the Windows service that runs them.
- The lock covers extra desktops, and falls back to the Windows sign-in screen if it cannot stay in front.
- Service trial for Windows (`WINDOWS-SERVICE-TRIAL.md`). Passed on the kids' PC on 2026-12-30.
- Blocked apps are closed when they start, Roblox included.
- The internet switch, using Windows Firewall. The home network stays reachable.
- Home detection by the router's MAC address.
- Rules trial for Windows (`WINDOWS-RULES-TRIAL.md`). Not yet run on a Windows PC.
- Installer: install, update, uninstall, new PIN, repair, and the page's address with a QR code. Not yet run on a Windows PC.
- The control page runs on the kids' PC itself, over HTTPS, reachable only from the home network.
- Install steps (`WINDOWS-INSTALL.md`).

## 0.1.0 - 2026-12-29 (pre-release)

- Lock rules: lock now, lock timer, weekly breaks, temporary unlock, and locking when away from home Wi-Fi.
- Parent PIN, with a pause after repeated wrong tries.
- Control page for a phone or computer, with its API. It shows the version at the bottom.
- 60-second lock screen trial for Windows. Not yet run on a Windows PC.
