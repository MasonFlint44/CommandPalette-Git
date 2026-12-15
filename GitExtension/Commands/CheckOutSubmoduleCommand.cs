// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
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
        // The list can be out of date. Checking it out again would take it off the branch it's on.
        var dotGit = DotGit(_submodule);
        if (File.Exists(dotGit) || Directory.Exists(dotGit))
        {
            return (CommandResult)OpenCommands.Create(_openAction, _submodule, _settingsManager, _launcher).Invoke();
        }

        if (!CanCheckOut(_submodule))
        {
            return CommandResult.ShowToast($"Can't check out {_submodule.Name}: its path has characters the command line can't take");
        }

        // Counts as a use even if git then fails, which the extension doesn't hear about
        _settingsManager.History.RecordOpen(_submodule);
        _launcher.Terminal(Arguments());

        return CommandResult.Dismiss();
    }

    private static string DotGit(GitRepoInfo submodule) => Path.Combine(submodule.FullPath, ".git");

    private string Arguments()
    {
        var parent = _submodule.Parent!;
        var git = parent.IsWsl
            ? $"wsl.exe -d \"{parent.Distro}\" --cd \"{parent.LinuxPath}\" -e git"
            : $"git -C \"{parent.FullPath}\"";
        var open = _openAction switch
        {
            GitRepoSettingsManager.OpenTerminalAction => $"wt.exe -w 0 {OpenInTerminalCommand.Arguments(_submodule, _settingsManager)}",
            // explorer.exe returns 1 even when it works; "cd ." succeeds
            GitRepoSettingsManager.OpenFolderAction => $"explorer.exe \"{_submodule.FullPath}\" & cd .",
            // Not the code command: if VS Code isn't running yet, the one it starts holds on to the
            // tab's console, which keeps the tab open until VS Code closes. start finds code.exe
            // where the installer registered it, as the normal open command does.
            _ => $"start code.exe {OpenInVSCodeCommand.Arguments(_submodule)}",
        };

        // cmd.exe can't start in a \\wsl.localhost folder, where the default profile may start.
        // Git succeeds without doing anything if the path isn't really a submodule, and the
        // repository could have a program there for explorer.exe to run. So check before opening.
        // --literal-pathspecs: a path of * would otherwise be every submodule.
        // --checkout: .gitmodules can say update = none, which skips it.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return $"-d \"{home}\" --title=\"{_submodule.Name}\" cmd.exe /d /c " +
            $"{git} --literal-pathspecs submodule update --init --checkout -- \"{_submodule.SubmodulePath}\" && " +
            $"( if exist \"{DotGit(_submodule)}\" ( {open} ) else ( echo Git did not check anything out: this may not be a submodule. & pause ) ) || pause";
    }

    // Characters special to cmd.exe or Windows Terminal (which splits its command line at ;).
    // Terminal only keeps the quotes around arguments with a space, so without one these would
    // reach cmd.exe unquoted, where they separate words or commands. A \ at the end would escape
    // the closing quote.
    private static bool IsSafe(string path) =>
        !path.Any(c => char.IsControl(c) || "\"%&|<>^;".Contains(c)) &&
        !path.EndsWith('\\') &&
        (path.Contains(' ') || !path.Any(c => "(),=".Contains(c)));
}
