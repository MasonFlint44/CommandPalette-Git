# Privacy Policy

## Git Repositories for Command Palette

**Last updated:** December 15, 2026

### Overview

Git Repositories for Command Palette is an extension that helps you discover and access git repositories on your computer. Your privacy is important to us.

### Data Collection

**This extension does not collect, transmit, or share any personal data.** What it saves stays on your device, and can include personal details such as a user name in a folder path (see [Local Data](#local-data)). Specifically:

- **No telemetry** — No usage data, analytics, or crash reports are collected
- **No network requests of its own** — The extension only uses the network when you ask it to, through other programs (see [Network use](#network-use))
- **No cloud storage** — All settings are stored locally on your device
- **No personal information gathered** — It doesn't ask for or look up names, email addresses, or identifiers

### Network Use

Two actions make other programs on your computer use the network, only when you choose them:

- **Checking out a submodule** runs your own git, which downloads from the submodule's remote, using the sign-in git already has
- **Opening a repository on GitHub** (or wherever its remote is) opens that page in your browser

### Local Data

The extension stores the following data locally on your device only:

- **Settings** (such as scan paths and the default action), and the terminal profiles you choose for repositories — saved to local JSON files in your app data folder
- **Usage history** (the paths of repositories you open, and when and how often) — saved to a local JSON file in the same folder, to order the list
- **Repository scan results** — held in memory only while the extension is running, never written to disk

### Permissions

The extension requires `runFullTrust` to scan your filesystem for git repositories and launch applications (Explorer, VS Code, Terminal, git). It does not use this capability to access data beyond what is needed to provide its features.

### Third-Party Services

The extension does not send data to any third-party services itself. Git and your browser contact the servers your repositories use, as described under [Network use](#network-use).

### Changes

If this privacy policy changes, the updated version will be posted in this repository.

### Contact

If you have questions about this privacy policy, please open an issue at [https://github.com/MasonFlint44/CommandPalette-Git/issues](https://github.com/MasonFlint44/CommandPalette-Git/issues).
