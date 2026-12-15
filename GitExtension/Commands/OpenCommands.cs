// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using GitExtension.Models;
using GitExtension.Services;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Commands;

/// <summary>The ways to open a repository, as values of the Default Action setting.</summary>
internal static class OpenCommands
{
    private static readonly string[] Actions =
    [
        GitRepoSettingsManager.OpenVSCodeAction,
        GitRepoSettingsManager.OpenTerminalAction,
        GitRepoSettingsManager.OpenFolderAction,
    ];

    /// <summary>
    /// Every open action, the default one first. Command Palette runs the first item's command on
    /// Enter and the first context menu item on Ctrl+Enter.
    /// </summary>
    public static IEnumerable<string> InOrder(string defaultAction) => Actions.OrderByDescending(a => a == defaultAction);

    public static InvokableCommand Create(string action, GitRepoInfo repo, GitRepoSettingsManager settingsManager, Launcher? launcher = null) =>
        action switch
        {
            GitRepoSettingsManager.OpenTerminalAction => new OpenInTerminalCommand(repo, settingsManager, launcher),
            GitRepoSettingsManager.OpenFolderAction => new OpenFolderCommand(repo, settingsManager.History, launcher),
            _ => new OpenInVSCodeCommand(repo, settingsManager.History, launcher),
        };
}
