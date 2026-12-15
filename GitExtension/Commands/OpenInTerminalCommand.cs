// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using GitExtension.Models;
using GitExtension.Services;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Commands;

/// <summary>
/// Opens Windows Terminal at the repository path, using the repository's terminal profile
/// (see <see cref="TerminalProfiles.Resolve"/>).
/// </summary>
internal sealed partial class OpenInTerminalCommand : InvokableCommand
{
    private readonly GitRepoInfo _repo;
    private readonly GitRepoSettingsManager _settingsManager;
    private readonly Launcher _launcher;

    public OpenInTerminalCommand(GitRepoInfo repo, GitRepoSettingsManager settingsManager, Launcher? launcher = null)
    {
        _repo = repo;
        _settingsManager = settingsManager;
        _launcher = launcher ?? Launcher.Default;
        Name = "Open in terminal";
        Icon = new IconInfo(""); // CommandPrompt icon
    }

    public override CommandResult Invoke()
    {
        _settingsManager.History.RecordOpen(_repo);

        _launcher.Terminal(Arguments(_repo, _settingsManager));

        return CommandResult.Dismiss();
    }

    /// <summary>The arguments wt.exe opens the repository with.</summary>
    internal static string Arguments(GitRepoInfo repo, GitRepoSettingsManager settingsManager)
    {
        var profile = TerminalProfiles.Resolve(repo, settingsManager, TerminalProfiles.Load());
        var profileArgument = profile is null ? string.Empty : $"-p \"{profile.Id}\" ";

        if (repo.IsWsl && (profile is null || profile.IsDistroLauncher))
        {
            // Profiles that only launch a distro (Terminal's generated ones, distro apps' ones) get
            // wsl.exe in place of their command line: a distro app's launcher such as ubuntu.exe
            // opens interactive shells in the home folder whatever the starting directory. The
            // profile still provides the look (colours, icon, font, tab title).
            return $"{profileArgument}wsl.exe -d \"{repo.Distro}\" --cd \"{repo.LinuxPath}\"";
        }

        // The profile keeps its own command line, startup commands included. wsl.exe-based
        // command lines start in the \\wsl.localhost folder's matching Linux path.
        return $"{profileArgument}-d \"{repo.FullPath}\"";
    }
}
