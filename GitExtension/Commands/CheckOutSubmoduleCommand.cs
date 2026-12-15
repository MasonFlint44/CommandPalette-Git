// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using GitExtension.Models;
using GitExtension.Services;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Commands;

/// <summary>
/// Checks out a submodule, then opens it the way <c>openAction</c> (a Default Action value)
/// opens a repository. Git runs in a Windows Terminal tab, which shows its progress and lets it
/// ask for a sign-in. The tab closes once the submodule opens, and stays if git fails.
/// </summary>
internal sealed partial class CheckOutSubmoduleCommand : InvokableCommand
{
    private readonly GitRepoInfo _submodule;
    private readonly string _openAction;
    private readonly GitRepoSettingsManager _settingsManager;
    private readonly Launcher _launcher;

    public CheckOutSubmoduleCommand(GitRepoInfo submodule, string openAction, GitRepoSettingsManager settingsManager, Launcher? launcher = null)
    {
        _submodule = submodule;
        _openAction = openAction;
        _settingsManager = settingsManager;
        _launcher = launcher ?? Launcher.Default;
        Name = openAction switch
        {
            GitRepoSettingsManager.OpenTerminalAction => "Check out and open in terminal",
            GitRepoSettingsManager.OpenFolderAction => "Check out and open folder",
            _ => "Check out and open in VS Code",
        };
        Icon = new IconInfo("\uE896"); // Download icon
    }

    /// <summary>
    /// Whether the submodule's paths are safe on a command line. .gitmodules comes with the
    /// repository, so a path in it could otherwise run commands of its own.
    /// </summary>
    public static bool CanCheckOut(GitRepoInfo submodule) =>
        submodule.Parent is { } parent &&
        !submodule.SubmodulePath!.StartsWith('-') &&
        IsSafe(submodule.SubmodulePath) &&
        IsSafe(parent.FullPath) &&
        IsSafe(submodule.FullPath);

    public override CommandResult Invoke()
    {
        if (!CanCheckOut(_submodule))
        {
            return CommandResult.ShowToast($"Can't check out {_submodule.Name}: its path has characters the command line can't take");
        }

        _settingsManager.History.RecordOpen(_submodule);
        _launcher.Terminal(Arguments());

        return CommandResult.Dismiss();
    }

    private string Arguments()
    {
        var parent = _submodule.Parent!;
        var git = parent.IsWsl
            ? $"wsl.exe -d \"{parent.Distro}\" --cd \"{parent.LinuxPath}\" -e git"
            : $"git -C \"{parent.FullPath}\"";
        var open = _openAction switch
        {
            GitRepoSettingsManager.OpenTerminalAction => $"wt.exe -w 0 {OpenInTerminalCommand.Arguments(_submodule, _settingsManager)}",
            GitRepoSettingsManager.OpenFolderAction => $"explorer.exe \"{_submodule.FullPath}\"",
            _ => $"code {OpenInVSCodeCommand.Arguments(_submodule)}",
        };

        // cmd.exe can't start in a \\wsl.localhost folder, where the default profile may start.
        // "cd ." succeeds, so only git failing pauses: explorer.exe returns 1 even when it works.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return $"-d \"{home}\" --title \"{_submodule.Name}\" cmd.exe /d /c " +
            $"{git} submodule update --init \"{_submodule.SubmodulePath}\" && ( {open} & cd . ) || pause";
    }

    // Characters special to cmd.exe or Windows Terminal (which splits its command line at ;).
    // Terminal only keeps the quotes around arguments with a space, so without one a
    // parenthesis would reach cmd.exe unquoted.
    private static bool IsSafe(string path) =>
        !path.Any(c => char.IsControl(c) || "\"%&|<>^;".Contains(c)) &&
        (path.Contains(' ') || !path.Any(c => c is '(' or ')'));
}
