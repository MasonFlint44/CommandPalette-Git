# Git Repos — Command Palette Extension

A [Command Palette](https://learn.microsoft.com/windows/powertoys/command-palette/) extension that discovers your local git repositories and gives you quick access to open them in Explorer, VS Code, or Terminal.

![Screenshot](https://img.shields.io/badge/Platform-Windows-blue)
![License](https://img.shields.io/badge/License-MIT-green)

## Features

- **Scan & discover** — Recursively finds git repositories under your configured root directories
- **Open in VS Code** — `Enter` opens the repository in VS Code
- **Open in Terminal** — `Ctrl+Enter` opens Windows Terminal at the repo directory
- **Open in Explorer** — Opens the repo folder in Windows Explorer, from the context menu
- **Open on GitHub** — Opens the repo's remote (GitHub, GitLab, Bitbucket, Azure DevOps or any other host) in the browser
- **Terminal profiles** — Pick the Windows Terminal profile repos open with: globally, per WSL distro, or per repo
- **Copy path** — Copy the full repository path to your clipboard
- **WSL repositories** — Repos under `\\wsl.localhost\<distro>\` open in VS Code's WSL mode and in a WSL shell, and show their Linux path
- **Submodules** — Browse a repo's submodules, check out the missing ones, and find the rest by searching (see [Submodules](#submodules))
- **Location labels** — Each repo is tagged "Windows" or with its WSL distro name
- **Search & ranking** — Fuzzy search by name, path or location, with the repos you use most at the top (see [How repos are ordered](#how-repos-are-ordered))
- **Dock pinning** — Pin your favorite repos to the Command Palette Dock for instant access
- **Theme-aware icons** — Git icons that adapt to light and dark themes
- **Inline setup** — Configure scan paths directly from the extension, no need to dig into settings

## Getting started

This is a fork of [niels9001/CommandPalette-Git](https://github.com/niels9001/CommandPalette-Git) with its own package name, so it installs alongside the original. If you have both, disable one in Command Palette's extension settings so repos aren't listed twice. The fork keeps its own settings, so scan paths need setting up again.

### Install

You need [PowerToys](https://github.com/microsoft/PowerToys) with Command Palette enabled, and Windows Developer Mode (Settings > System > For developers), because releases aren't signed. Then run this in PowerShell:

```powershell
irm https://github.com/MasonFlint44/CommandPalette-Git/releases/latest/download/Install.ps1 | iex
```

Run it again to update; your settings are kept. Then run Command Palette's **Reload** command, which otherwise keeps listing the old version too. The [changelog](CHANGELOG.md) says what's new. To uninstall, remove "Git repositories for Command Palette (fork)" in Settings > Apps.

### Build and install from source

**Prerequisites:**
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) or later
- [PowerToys](https://github.com/microsoft/PowerToys) with Command Palette enabled
- Windows Developer Mode (Settings > System > For developers), to install a build that isn't signed

**Build & install:**

```powershell
git clone https://github.com/MasonFlint44/CommandPalette-Git.git
cd CommandPalette-Git
.\scripts\Install-Dev.ps1
```

This builds the extension and installs it for your user from the build output. Run it again after making changes; `-Uninstall` removes it. You can also deploy from Visual Studio 2022 (17.13+).

## Configuration

When you first open the extension, you'll be prompted to configure your scan paths.

| Setting | Description | Default |
|---------|-------------|---------|
| **Scan paths** | Semicolon-separated root directories (e.g. `D:\Projects;C:\repos`). For WSL, use the distro's network path (e.g. `\\wsl.localhost\Ubuntu\home\me\git`) | *(empty)* |
| **Scan depth** | How deep to recurse into directories (2–6) | 3 |
| **Terminal profile** | Windows Terminal profile to open repos with. Order: the repo's own choice, then for WSL repos the distro's choice, the distro app's profile (e.g. the Ubuntu app's) and the profile Terminal generated for the distro, then this setting, then Windows Terminal's default. Repo and distro choices are made from a repo's context menu | Windows Terminal default |
| **Default action** | What `Enter` does on a repository: open in VS Code, open in terminal, or open folder. `Ctrl+Enter` runs the next of those in that order (terminal, or VS Code if terminal is on `Enter`), and the third is in the context menu | Open in VS Code |
| **After checking out a submodule** | Switch to its branch at the latest commit, or stay on the commit its repo records (see [Submodules](#submodules)) | Switch to its branch |

You can change these anytime via the "Change scan paths" item at the bottom of the repo list, or through the extension's settings page.

## Actions per repository

| Action | Trigger | Description |
|--------|---------|-------------|
| Open in VS Code | `Enter` (default; see **Default action**) | Runs `code <path>`, or `code --folder-uri=vscode-remote://wsl+<distro><linux path>` for WSL repos |
| Open in terminal | `Ctrl+Enter` (default) | Opens Windows Terminal with the repo's profile (`-p <profile> -d <path>`), so the profile's command line, including any startup command, runs in the repo folder. For WSL repos using a profile that only launches the distro (Terminal's generated profile or a distro app's), runs `wsl.exe -d <distro> --cd <linux path>` with that profile's look instead, since launchers like `ubuntu.exe` start in the home folder. Falls back to `wt.exe` if Terminal isn't a Store install |
| Open folder | Context menu | Opens in Windows Explorer |
| Open on GitHub | Context menu (repos with a remote) | Opens the `origin` remote's page (or the first remote's) in the browser. Named for the host: GitHub, GitLab, Bitbucket or Azure DevOps, otherwise "Open remote in browser". SSH remotes open their web page; user names and tokens in the remote are left out |
| Browse submodules | `Ctrl+S` or context menu (repos with submodules) | Lists the repo's submodules (see [Submodules](#submodules)) |
| Set terminal profile… | Context menu | Chooses the Windows Terminal profile this repo opens with |
| Set terminal profile for all &lt;distro&gt; repos… | Context menu (WSL repos only) | Chooses the profile every repo in that distro opens with; repos with their own choice keep it |
| Copy path | Context menu | Copies full path to clipboard (the Linux path for WSL repos) |
| Copy Windows path | Context menu (WSL repos only) | Copies the `\\wsl.localhost\...` path |

## Submodules

A repo with submodules is tagged with how many it has, and `Enter` still opens the repo itself. Its submodules can be reached two ways:

- **Browse submodules** (`Ctrl+S`) lists them all, sorted by the folder they're in. Searching there matches names and folders, best match first. A submodule with submodules of its own can be browsed the same way.
- **Searching the repo list** finds checked-out submodules by name, at any level, tagged with the repo they're in. If you also have your own clone of one, the clone comes first. Without a search, they aren't listed.

Checked-out submodules have the same actions as any repo. For one that's **not checked out**, `Enter` checks it out and then opens it: `git submodule update --init` runs for that submodule in a Windows Terminal tab, where you can see its progress and sign in if git asks. The tab closes when the submodule opens and stays if git or opening it fails. 
Git checks a submodule out at the commit its repo records, not on a branch. So that you can start working, it's then switched to its branch (the one `.gitmodules` names, or else the remote's default) at the latest commit. Commits you already have on that branch are never discarded. If the switch fails, for example because you're offline, the submodule still opens and the tab stays to say so.

When the branch is ahead of the recorded commit, git lists the submodule as modified in its repo. That's harmless, but leave it out of your commits there unless you mean to update it. To stay on the recorded commit instead, change **After checking out a submodule** in the settings. Submodules you already had checked out are never switched.

Windows repos need git installed on Windows for this; WSL repos use the distro's git. Submodules whose path has characters special to the command line (such as `&` or `%`) are listed but can't be checked out from here. A submodule has its own terminal profile choice; it doesn't follow its repo's.

## How repos are ordered

The list follows Command Palette's own ranking, so repos you use rise to the top:

- **Without a search**, the most used and most recently used repos come first, then the rest alphabetically. Opening a repo in VS Code, a terminal or Explorer counts as a use; copying its path doesn't. A repo's last git activity (commit, checkout, pull, merge or rebase, from `.git/logs/HEAD`) counts towards how recently it was used, but not towards how often, so repos you work on outside the palette rise too.
- **With a search**, how the name matches comes first: an exact name, then names starting with the search, then a word in the name starting with it or its initials (`cpg` for `CommandPalette-Git`), then any fuzzy match of the name, path or location. Within each of those, better matches and more used repos come first.

Usage is kept in `GitExtension.history.json` next to the extension's settings.

## Releasing

1. In a PR, add the version to `CHANGELOG.md` and set it in `GitExtension.csproj` and `Package.appxmanifest` (`1.2.3` is `1.2.3.0` there).
2. Once merged, tag it: `git tag v1.2.3` and `git push origin v1.2.3`. The Release workflow runs the tests, builds x64 and ARM64, and drafts a release with the changelog entry.
3. Try the draft's zip with `scripts\Install.ps1 -Zip <file>`, then publish it. The install command only sees published releases.

## Running the tests

The tests need Windows and the .NET 10 SDK (they target .NET 9, which the .NET 10 SDK can build):

```
dotnet test --project GitExtension.Tests\GitExtension.Tests.csproj -p:Platform=x64
```

They don't touch your real Windows Terminal settings, extension settings or WSL distros: each test uses its own temporary files and a fixed list of distros, and records command lines instead of launching anything.

`LaunchTests` go further: they open real Windows Terminal, VS Code and Explorer windows against your own Terminal settings and Ubuntu distro, check where each one opened, then close them. They're skipped unless you opt in:

```
set GITEXTENSION_LAUNCH_TESTS=1
dotnet test --project GitExtension.Tests\GitExtension.Tests.csproj -p:Platform=x64 --filter-class GitExtension.Tests.LaunchTests
```

They need an `Ubuntu` WSL distro and VS Code with the WSL extension. Each test works in its own scratch folders and closes only the windows it opened (Terminal is told to use a new window, so your existing tabs aren't affected).

## Known limitations

- **Distro app profiles on Windows repos.** A distro app's profile (e.g. the Ubuntu app's) runs a launcher such as `ubuntu.exe`, which ignores the starting folder, so a Windows repo opened with it lands in the Linux home folder. Choose Terminal's generated profile for the distro (e.g. "Ubuntu (WSL)") instead; it runs `wsl.exe`, which opens `C:\...` folders as `/mnt/c/...`.
- **Command Prompt profiles on WSL repos.** cmd.exe can't use a `\\wsl.localhost` folder as its starting directory and starts in `C:\Windows` instead.
- **SSH host aliases.** A remote using a host alias from `~/.ssh/config` (e.g. `git@github-work:owner/repo`) opens at the alias, which isn't a real web address.
- **Windows opening behind the palette.** Command Palette versions bundled before PowerToys 0.101 only let an extension bring windows to the front when you first open its page, and typing a search cancels that, so VS Code and other apps can open behind other windows. Update PowerToys to fix it.

## Contributing

Contributions are welcome! Please open an issue or submit a pull request.

1. Fork the repository
2. Create your feature branch (`git checkout -b feature/amazing-feature`)
3. Commit your changes (`git commit -m 'Add amazing feature'`)
4. Push to the branch (`git push origin feature/amazing-feature`)
5. Open a Pull Request

## Credits

- [Niels Laute](https://github.com/niels9001) created [the original extension](https://github.com/niels9001/CommandPalette-Git), which this is a fork of.
- [BambinoSK](https://github.com/BambinoSK) wrote the **Default action** setting this one grew from ([niels9001/CommandPalette-Git#5](https://github.com/niels9001/CommandPalette-Git/pull/5)).
- [Joe Finney](https://github.com/TheJoeFin) fixed the missing menu on pinned repos, and worked on opening terminals in front ([niels9001/CommandPalette-Git#6](https://github.com/niels9001/CommandPalette-Git/pull/6)).

## License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

## Privacy

This extension does not collect any data and makes no network requests of its own. Checking out a submodule runs your own git, which downloads from the submodule's remote. See [PRIVACY.md](PRIVACY.md) for details.
