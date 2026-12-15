// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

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

        // No working directory for WSL: code is a .cmd and cmd.exe rejects UNC working directories.
        _launcher.Shell("code", Arguments(_repo), _repo.IsWsl ? null : _repo.FullPath);

        return CommandResult.Dismiss();
    }

    /// <summary>The arguments code opens the repository with.</summary>
    internal static string Arguments(GitRepoInfo repo)
    {
        if (repo.IsWsl)
        {
            // Open through the WSL remote so VS Code runs its server inside the distro.
            // The trailing slash says it's a folder: VS Code doesn't check remote paths, and takes
            // one with a dot in its name (my.repo) for a file, which opens a window without it.
            var folder = $"{repo.LinuxPath!.TrimEnd('/')}/";
            return $"--remote \"wsl+{repo.Distro}\" \"{folder}\"";
        }

        return $"\"{repo.FullPath}\"";
    }
}
