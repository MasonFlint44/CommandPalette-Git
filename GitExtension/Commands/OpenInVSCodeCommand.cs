// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using GitExtension.Models;
using GitExtension.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Commands;

/// <summary>
/// Opens the repository in Visual Studio Code.
/// </summary>
internal sealed partial class OpenInVSCodeCommand : InvokableCommand
{
    private readonly GitRepoInfo _repo;
    private readonly RepoHistory? _history;
    private readonly Launcher _launcher;

    public OpenInVSCodeCommand(GitRepoInfo repo, RepoHistory? history = null, Launcher? launcher = null)
    {
        _repo = repo;
        _history = history;
        _launcher = launcher ?? Launcher.Default;
        Name = "Open in VS Code";
        Icon = new IconInfo(""); // Code icon
    }

    public override CommandResult Invoke()
    {
        _history?.RecordOpen(_repo);

        if (_repo.IsWsl)
        {
            // Open through the WSL remote so VS Code runs its server inside the distro.
            // No working directory: code can be a .cmd, and cmd.exe rejects UNC working directories.
            // A URI rather than --remote and the path: VS Code doesn't check remote paths, and
            // takes one with a dot in its name (my.repo) for a file, which opens a window without
            // it. (A trailing slash avoids that too, but then VS Code sees a different folder,
            // without the window and saved state the repository already has.)
            // The = matters: Chromium can drop an argument that is only a URL.
            _launcher.Shell("code", $"--folder-uri=\"{FolderUri(_repo)}\"");
        }
        else
        {
            _launcher.Shell("code", $"\"{_repo.FullPath}\"", _repo.FullPath);
        }

        return CommandResult.Dismiss();
    }

    private static string FolderUri(GitRepoInfo repo)
    {
        var path = string.Join('/', repo.LinuxPath!.TrimEnd('/').Split('/').Select(Uri.EscapeDataString));
        return $"vscode-remote://wsl+{repo.Distro}{(path.Length == 0 ? "/" : path)}";
    }
}
