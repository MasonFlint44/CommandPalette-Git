// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Nodes;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions;

namespace GitExtension.Tests;

public class GitRepoSettingsManagerTests : TestEnvironment
{
    [Fact]
    public void Defaults()
    {
        var settings = NewSettings();

        Assert.Equal(string.Empty, settings.ScanPaths);
        Assert.Equal(3, settings.MaxDepth);
        Assert.Equal(GitRepoSettingsManager.OpenVSCodeAction, settings.DefaultAction);
        Assert.Equal(GitRepoSettingsManager.DefaultTerminalProfile, settings.TerminalProfile);
    }

    private static JsonArray SettingsForm(GitRepoSettingsManager settings) =>
        JsonNode.Parse(((IFormContent)settings.Settings.ToContent().Single()).TemplateJson)!["body"]!.AsArray();

    [Fact]
    public void The_form_shows_each_setting_as_a_title_a_description_and_an_input()
    {
        var form = SettingsForm(NewSettings());

        Assert.Equal(
            ["Scan paths", "Scan depth", "Default action", "Terminal profile", "After checking out a submodule"],
            form.Select(s => (string)s!["items"]![0]!["text"]!));
        Assert.All(form, s =>
        {
            Assert.NotEmpty((string)s!["items"]![1]!["text"]!);
            Assert.StartsWith("Input.", (string)s["items"]![2]!["type"]!, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_form_shows_network_paths_as_written()
    {
        // Text blocks take Markdown, but Command Palette shows backslashes as they are
        Assert.Contains(@" \\wsl.localhost\Ubuntu\home", (string)SettingsForm(NewSettings())[0]!["items"]![1]!["text"]!, StringComparison.Ordinal);
    }

    [Fact]
    public void Saving_the_form_saves_every_setting()
    {
        var settings = NewSettings();
        ((IFormContent)settings.Settings.ToContent().Single()).SubmitForm(
            """
            {
                "gitRepos.scanPaths": "\\\\wsl.localhost\\Ubuntu\\home\\me",
                "gitRepos.maxDepth": "5",
                "gitRepos.defaultAction": "open_folder",
                "gitRepos.terminalProfile": "{a}",
                "gitRepos.submoduleCheckout": "commit"
            }
            """,
            "{}");

        var reloaded = NewSettings();

        Assert.Equal(
            (@"\\wsl.localhost\Ubuntu\home\me", 5, GitRepoSettingsManager.OpenFolderAction, "{a}", false),
            (reloaded.ScanPaths, reloaded.MaxDepth, reloaded.DefaultAction, reloaded.TerminalProfile, reloaded.SwitchSubmodulesToBranch));
        var form = SettingsForm(reloaded);
        Assert.Equal(["5", "open_folder", "{a}", "commit"], form.Skip(1).Select(s => (string)s!["items"]![2]!["value"]!));
    }

    [Fact]
    public void Profile_choices_are_saved_and_read_back()
    {
        var settings = NewSettings();
        Assert.True(settings.SetRepoTerminalProfile("wsl:Ubuntu:/home/me/foo", "{a}"));
        Assert.True(settings.SetDistroTerminalProfile("Ubuntu", "{b}"));

        var reloaded = NewSettings();

        Assert.Equal("{a}", reloaded.GetRepoTerminalProfile("wsl:Ubuntu:/home/me/foo"));
        Assert.Equal("{b}", reloaded.GetDistroTerminalProfile("Ubuntu"));
        Assert.Null(reloaded.GetRepoTerminalProfile("wsl:Ubuntu:/home/me/other"));
    }

    [Fact]
    public void Clearing_a_choice_removes_it()
    {
        var settings = NewSettings();
        settings.SetDistroTerminalProfile("Ubuntu", "{b}");
        settings.SetDistroTerminalProfile("Ubuntu", null);

        Assert.Null(NewSettings().GetDistroTerminalProfile("Ubuntu"));
    }

    [Fact]
    public void Choice_keys_ignore_case()
    {
        var settings = NewSettings();
        settings.SetRepoTerminalProfile(@"C:\Code\Foo", "{a}");

        Assert.Equal("{a}", settings.GetRepoTerminalProfile(@"c:\code\foo"));
    }

    [Fact]
    public void Broken_choices_file_means_no_choices()
    {
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, "settings"));
        File.WriteAllText(Path.Combine(Directory, "settings", "GitExtension.terminalProfiles.json"), """{ "repos": [1, 2] , "distros": { "Ubuntu": 5, "Debian": "{d}" } }""");

        var settings = NewSettings();

        Assert.Null(settings.GetDistroTerminalProfile("Ubuntu"));
        Assert.Equal("{d}", settings.GetDistroTerminalProfile("Debian"));
    }

    [Fact]
    public void Failed_save_is_reported()
    {
        var settings = NewSettings();
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, "settings", "GitExtension.terminalProfiles.json"));

        Assert.False(settings.SetRepoTerminalProfile("x", "{a}"));
    }

    [Fact]
    public void Scan_paths_with_quotes_and_backslashes_round_trip()
    {
        var settings = NewSettings();
        var raised = false;
        settings.ScanPathsUpdated += (_, _) => raised = true;

        settings.UpdateScanPaths(@"\\wsl.localhost\Ubuntu\home\me;C:\a ""b""");

        Assert.True(raised);
        Assert.Equal(@"\\wsl.localhost\Ubuntu\home\me;C:\a ""b""", NewSettings().ScanPaths);
    }
}
