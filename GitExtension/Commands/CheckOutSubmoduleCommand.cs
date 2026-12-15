// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
/// Git leaves a submodule on a commit rather than a branch, so unless the settings say otherwise
/// it's then put on its branch, at the latest commit.
/// </summary>
internal sealed partial class CheckOutSubmoduleCommand : InvokableCommand
{
    // A git alias, since git runs those in a shell of its own on Windows too. $1 is the branch,
    // or empty for the remote's default one. Local branches from an earlier checkout may still
    // be there, with commits that were never pushed: --ff-only leaves those as they are.
    // Without " % or ; which cmd.exe or Windows Terminal would act on.
    private const string SwitchToBranchScript =
        "!git fetch origin && (git remote set-head origin --auto || :) && " +
        "b=${1:-$(git rev-parse --abbrev-ref origin/HEAD | cut -c8-)} && " +
        "git switch --guess $b && git merge --ff-only origin/$b && :";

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

        if (_settingsManager.SwitchSubmodulesToBranch)
        {
            // Still opens it if that fails (offline, or a branch that went its own way), then
            // keeps the tab open to say so
            open = $"( {GitIn(_submodule)} -c \"alias.to-branch={SwitchToBranchScript}\" to-branch {Branch(_submodule)}|| set GITEXT_STAY=1 ) & " +
                $"( {open} ) && ( if defined GITEXT_STAY ( echo Could not bring the submodule to the latest commit on its branch. & pause ) )";
        }

        // cmd.exe can't start in a \\wsl.localhost folder, where the default profile may start.
        // Git succeeds without doing anything if the path isn't really a submodule, and the
        // repository could have a program there for explorer.exe to run. So check before opening.
        // --literal-pathspecs: a path of * would otherwise be every submodule.
        // --checkout: .gitmodules can say update = none, which skips it.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return $"-d \"{home}\" --title=\"{_submodule.Name}\" cmd.exe /d /c " +
            $"{GitIn(parent)} --literal-pathspecs submodule update --init --checkout -- \"{_submodule.SubmodulePath}\" && " +
            $"( if exist \"{DotGit(_submodule)}\" ( {open} ) else ( echo Git did not check anything out: this may not be a submodule. & pause ) ) || pause";
    }

    private static string GitIn(GitRepoInfo repo) => repo.IsWsl
        ? $"wsl.exe -d \"{repo.Distro}\" --cd \"{repo.LinuxPath}\" -e git"
        : $"git -C \"{repo.FullPath}\"";

    // The branch in .gitmodules, as an argument followed by a space. Its . means the branch the
    // parent is on, which can be anything, so that gets the default too.
    private static string Branch(GitRepoInfo submodule) =>
        submodule.SubmoduleBranch is { } branch && BranchRegex().IsMatch(branch) ? $"{branch} " : string.Empty;

    // Like paths, branches come with the repository: only plain names go on the command line
    [GeneratedRegex(@"^[\w][\w./-]*\z", RegexOptions.ECMAScript)]
    private static partial Regex BranchRegex();

    // Characters special to cmd.exe or Windows Terminal (which splits its command line at ;).
    // Terminal only keeps the quotes around arguments with a space, so without one these would
    // reach cmd.exe unquoted, where they separate words or commands. A \ at the end would escape
    // the closing quote.
    private static bool IsSafe(string path) =>
        !path.Any(c => char.IsControl(c) || "\"%&|<>^;".Contains(c)) &&
        !path.EndsWith('\\') &&
        (path.Contains(' ') || !path.Any(c => "(),=".Contains(c)));
}
