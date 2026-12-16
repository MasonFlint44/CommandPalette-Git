# Changelog

## 0.2.3 — 2026-12-15

- Terminal profiles work when you only have Windows Terminal Preview, or a Windows Terminal
  that wasn't installed as an app package.
- **Open on GitHub** finds remotes written in git's older `[remote.origin]` style.
- The [privacy policy](PRIVACY.md) says that what's saved on your device can include personal
  details, such as a user name in a repository's path.

## 0.2.2 — 2026-12-15

- Fixed the install script breaking the extension when it reinstalled the version you already
  have. If the extension disappeared from Command Palette after that, running the script again
  brings it back, with your settings.

## 0.2.1 — 2026-12-15

- Each setting has a title, with a shorter explanation under it.
- The install script says to run Command Palette's **Reload** command. After an update,
  Command Palette lists the old version next to the new one until then.

## 0.2.0 — 2026-12-15

The first release of this fork. Since [niels9001/CommandPalette-Git](https://github.com/niels9001/CommandPalette-Git):

- **WSL repos:** scan a distro's folders, and open its repos in VS Code's WSL mode and in a
  WSL shell. Each repo shows whether it's on Windows or in which distro.
- **Submodules:** browse a repo's submodules with `Ctrl+S`, find checked-out ones by
  searching, and check out missing ones. They're checked out on their branch at the latest
  commit, or on the commit the repo records if you change the setting.
- **Choose what `Enter` does:** open in VS Code, a terminal or Explorer. `Ctrl+Enter` does
  the next one. Based on [BambinoSK](https://github.com/BambinoSK)'s
  [PR](https://github.com/niels9001/CommandPalette-Git/pull/5).
- **Terminal profiles:** choose the Windows Terminal profile for a repo, a distro or
  everything.
- **Better ordering:** by how often and how recently you used a repo, and by how well its
  name matches when you search.
- **Open on GitHub**, or wherever the repo's remote is.
- Pinned repos keep their full menu, from [Joe Finney](https://github.com/TheJoeFin)'s
  [PR](https://github.com/niels9001/CommandPalette-Git/pull/6), and terminals open in front.
- The fork has its own package name, so it installs alongside the original.
