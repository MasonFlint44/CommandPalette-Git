// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using GitExtension.Commands;
using GitExtension.Models;
using GitExtension.Pages;
using GitExtension.Services;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace GitExtension.Tests;

public class SubmoduleTests : TestEnvironment
{
    private readonly string _root;
    private readonly string _workspace;
    private readonly GitRepoSettingsManager _settings;

    public SubmoduleTests()
    {
        _root = Path.Combine(Directory, "repos");
        _workspace = MakeRepo(Path.Combine(_root, "workspace"));
        _settings = NewSettings();
        _settings.UpdateScanPaths(_root);
    }

    private static string MakeRepo(string path)
    {
        System.IO.Directory.CreateDirectory(Path.Combine(path, ".git"));
        return path;
    }

    /// <summary>Adds submodules to a repository; those starting with ! aren't checked out.</summary>
    private static void AddSubmodules(string repo, params string[] paths)
    {
        foreach (var path in paths)
        {
            var name = path.TrimStart('!');
            File.AppendAllText(
                Path.Combine(repo, ".gitmodules"),
                $"[submodule \"{name}\"]\n\tpath = {name}\n\turl = https://github.com/me/{name.Split('/')[^1]}.git\n");

            var folder = Path.Combine(repo, name.Replace('/', '\\'));
            System.IO.Directory.CreateDirectory(folder);
            if (path[0] != '!')
            {
                // git gives a submodule a .git file pointing into the repository's own git folder
                var repoGit = Path.Combine(repo, ".git");
                if (File.Exists(repoGit))
                {
                    repoGit = Path.GetFullPath(File.ReadAllText(repoGit)["gitdir: ".Length..].Trim(), repo);
                }

                var gitFolder = Path.Combine(repoGit, "modules", name.Replace('/', '\\'));
                System.IO.Directory.CreateDirectory(gitFolder);
                File.WriteAllText(Path.Combine(folder, ".git"), $"gitdir: {Path.GetRelativePath(folder, gitFolder).Replace('\\', '/')}\n");
            }
        }
    }

    private List<GitRepoInfo> Scan() => GitRepoScanner.Scan(_root, 3);

    private IReadOnlyList<GitRepoInfo> Submodules() => Scan().Single(r => r.Name == "workspace").Submodules;

    private GitReposPage ScannedPage()
    {
        var page = new GitReposPage(_settings);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (page.GetItems().Length == 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(50);
        }

        return page;
    }

    private static CommandContextItem? BrowseItem(IListItem item) =>
        item.MoreCommands.OfType<CommandContextItem>().SingleOrDefault(c => c.Command is SubmodulesPage);

    private SubmodulesPage BrowseWorkspace() =>
        (SubmodulesPage)BrowseItem(ScannedPage().GetItems().Single(i => i.Title == "workspace"))!.Command!;

    private static string[] MenuNames(IListItem item) =>
        [.. item.MoreCommands.OfType<CommandContextItem>().Select(c => string.IsNullOrEmpty(c.Title) ? c.Command!.Name : c.Title)];

    // ---- reading .gitmodules ----

    [Fact]
    public void Reads_submodules_in_folders_whatever_the_scan_depth()
    {
        AddSubmodules(_workspace, "top", "a/b/c/d/deep", "!group/missing");

        var submodules = Submodules();

        Assert.Equal(["top", "deep", "missing"], submodules.Select(s => s.Name));
        Assert.Equal(["", "a/b/c/d", "group"], submodules.Select(s => s.SubmoduleFolder));
        Assert.Equal([true, true, false], submodules.Select(s => s.IsCheckedOut));
        Assert.Equal(Path.Combine(_workspace, @"a\b\c\d\deep"), submodules[1].FullPath);
        Assert.All(submodules, s => Assert.Equal("workspace", s.Parent!.Name));
    }

    [Fact]
    public void Repos_without_submodules_have_none()
    {
        Assert.Empty(Submodules());
    }

    [Fact]
    public void Reads_nested_submodules()
    {
        AddSubmodules(_workspace, "outer");
        AddSubmodules(Path.Combine(_workspace, "outer"), "inner", "!missing");

        var outer = Assert.Single(Submodules());

        Assert.Equal(["inner", "missing"], outer.Submodules.Select(s => s.Name));
        Assert.Equal("outer", outer.Submodules[0].Parent!.Name);
        Assert.Equal(["workspace", "outer", "inner", "missing"], GitSubmodules.Flatten(Scan()).Select(r => r.Name));
    }

    [Fact]
    public void Stops_at_a_submodule_linked_back_to_its_repo()
    {
        AddSubmodules(_workspace, "!loop");
        System.IO.Directory.Delete(Path.Combine(_workspace, "loop"));
        System.IO.Directory.CreateSymbolicLink(Path.Combine(_workspace, "loop"), _workspace);

        Assert.Equal(6, GitSubmodules.Flatten(Scan()).Count());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("a/../../outside")]
    [InlineData("/absolute")]
    [InlineData("C:/Windows")]
    [InlineData("a//b")]
    [InlineData(".")]
    public void Ignores_paths_that_could_leave_the_repo(string path)
    {
        File.WriteAllText(Path.Combine(_workspace, ".gitmodules"), $"[submodule \"x\"]\n\tpath = {path}\n\turl = https://github.com/me/x.git\n");

        Assert.Empty(Submodules());
    }

    [Fact]
    public void Ignores_entries_without_a_path_and_other_sections()
    {
        File.WriteAllText(
            Path.Combine(_workspace, ".gitmodules"),
            "[submodule \"x\"]\n\turl = https://github.com/me/x.git\n[other \"y\"]\n\tpath = y\n# LeadQueue\n[submodule \"z\"]\n\tpath = old\n\tpath = z\n");

        var submodule = Assert.Single(Submodules());
        Assert.Equal("z", submodule.SubmodulePath);
        Assert.Null(submodule.Remote);
    }

    [Fact]
    public void A_checked_out_submodules_remote_is_its_own()
    {
        AddSubmodules(_workspace, "fork", "!missing");
        File.WriteAllText(Path.Combine(_workspace, @".git\modules\fork\config"), "[remote \"origin\"]\n\turl = git@github.com:someone/fork.git\n");

        Assert.Equal(["https://github.com/someone/fork", "https://github.com/me/missing"], Submodules().Select(s => s.Remote!.Url));
    }

    [Theory]
    [InlineData("../other.git", "https://github.com/me/other")]
    [InlineData("../../you/other", "https://github.com/you/other")]
    [InlineData("./child.git", "https://github.com/me/repo/child")]
    [InlineData("git@gitlab.com:you/other.git", "https://gitlab.com/you/other")]
    public void Submodule_urls_can_be_relative_to_the_repos_remote(string url, string page)
    {
        Assert.Equal(page, GitRemotes.SubmodulePage(url, new RemotePage("https://github.com/me/repo", "GitHub"))?.Url);
    }

    [Fact]
    public void A_relative_url_needs_the_repo_to_have_a_remote()
    {
        Assert.Null(GitRemotes.SubmodulePage("../other.git", null));
    }

    // ---- the main list ----

    [Fact]
    public void The_list_shows_only_the_repo_and_its_submodule_count()
    {
        AddSubmodules(_workspace, "group/api", "!missing");
        MakeRepo(Path.Combine(_root, "plain"));

        var items = ScannedPage().GetItems();

        Assert.Equal(["plain", "workspace"], items.Select(i => i.Title));
        Assert.Equal(["Windows", "2 submodules"], items[1].Tags.Select(t => t.Text));
        Assert.Equal("Open in VS Code", items[1].Command.Name);
        Assert.Equal(["Open in terminal", "Open folder", "Browse submodules"], MenuNames(items[1]).Take(3));
        Assert.Null(BrowseItem(items[0]));
    }

    [Fact]
    public void Browse_has_a_shortcut()
    {
        AddSubmodules(_workspace, "api");

        var shortcut = BrowseItem(ScannedPage().GetItems().Single())!.RequestedShortcut;

        Assert.Equal((VirtualKeyModifiers.Control, (int)VirtualKey.S), (shortcut.Modifiers, shortcut.Vkey));
    }

    [Fact]
    public void Search_finds_checked_out_submodules_at_any_level()
    {
        AddSubmodules(_workspace, "group/quokka-api", "!quokka-missing");
        AddSubmodules(Path.Combine(_workspace, @"group\quokka-api"), "quokka-inner");
        var page = ScannedPage();

        page.SearchText = "quokka";
        var items = page.GetItems();

        Assert.Equal(["quokka-api", "quokka-inner"], items.Select(i => i.Title));
        Assert.Equal(["Windows", "in workspace", "1 submodule"], items[0].Tags.Select(t => t.Text));
        Assert.Equal(["Windows", "in quokka-api"], items[1].Tags.Select(t => t.Text));
        Assert.Equal("Open in VS Code", items[0].Command.Name);
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("windows")]
    public void Searching_for_the_repo_or_location_doesnt_list_its_submodules(string search)
    {
        AddSubmodules(_workspace, "group/api", "group/web");
        var page = ScannedPage();

        page.SearchText = search;

        Assert.Equal(["workspace"], page.GetItems().Select(i => i.Title));
    }

    [Fact]
    public void Your_own_clone_comes_before_the_submodule()
    {
        AddSubmodules(_workspace, "quokka");
        var clone = MakeRepo(Path.Combine(_root, "zz", "quokka"));
        for (var i = 0; i < 5; i++)
        {
            _settings.History.RecordOpen(Submodules().Single());
        }

        var page = ScannedPage();
        page.SearchText = "quokka";

        Assert.Equal([clone, Path.Combine(_workspace, "quokka")], page.GetItems().Select(i => i.Subtitle));
    }

    [Fact]
    public void A_submodule_under_its_own_scan_path_is_listed_once()
    {
        AddSubmodules(_workspace, "group/quokka");
        _settings.UpdateScanPaths($"{_root};{Path.Combine(_workspace, "group")}");
        var page = ScannedPage();

        page.SearchText = "quokka";

        Assert.Equal(["Windows"], Assert.Single(page.GetItems()).Tags.Select(t => t.Text));
    }

    [Fact]
    public void Pinned_submodules_resolve()
    {
        AddSubmodules(_workspace, "api", "!missing");
        var page = new GitReposPage(_settings);

        Assert.Equal("api", page.GetCommandItemById($"repo.{Path.Combine(_workspace, "api")}")?.Title);
        Assert.Null(page.GetCommandItemById($"repo.{Path.Combine(_workspace, "missing")}"));
    }

    // ---- browsing ----

    [Fact]
    public void Browse_sorts_by_folder_with_the_missing_ones_last()
    {
        AddSubmodules(_workspace, "!a/missing", "b/two", "top", "b/one", "a/three");

        var items = BrowseWorkspace().GetItems();

        Assert.Equal(["top", "three", "one", "two", "missing"], items.Select(i => i.Title));
        Assert.Equal(["", "a", "b", "b", "a"], items.Select(i => i.Subtitle));
        Assert.Empty(items[0].Tags);
        Assert.Equal("not checked out", Assert.Single(items[4].Tags).Text);
    }

    [Fact]
    public void Browse_searches_names_and_folders()
    {
        AddSubmodules(_workspace, "lead-buying/api", "lead-buying/x", "ranking/web");
        var page = BrowseWorkspace();

        page.SearchText = "lead-buying";
        Assert.Equal(["api", "x"], page.GetItems().Select(i => i.Title));

        page.SearchText = "web";
        Assert.Equal(["web"], page.GetItems().Select(i => i.Title));
    }

    [Fact]
    public void Browse_goes_down_into_nested_submodules()
    {
        AddSubmodules(_workspace, "outer");
        AddSubmodules(Path.Combine(_workspace, "outer"), "inner");

        var outer = BrowseWorkspace().GetItems().Single();

        Assert.Equal("1 submodule", Assert.Single(outer.Tags).Text);
        Assert.Equal(["inner"], ((SubmodulesPage)BrowseItem(outer)!.Command!).GetItems().Select(i => i.Title));
    }

    [Theory]
    [InlineData(GitRepoSettingsManager.OpenVSCodeAction, "Check out and open in VS Code", "Check out and open in terminal", "Check out and open folder")]
    [InlineData(GitRepoSettingsManager.OpenFolderAction, "Check out and open folder", "Check out and open in VS Code", "Check out and open in terminal")]
    public void Missing_submodules_are_checked_out_and_opened_like_a_repo(string action, string enter, string ctrlEnter, string inMenu)
    {
        _settings.Settings.Update($$"""{ "gitRepos.defaultAction": "{{action}}" }""");
        AddSubmodules(_workspace, "!missing");

        var item = BrowseWorkspace().GetItems().Single();

        Assert.Equal(enter, item.Command.Name);
        Assert.Equal([ctrlEnter, inMenu, "Open on GitHub"], MenuNames(item));
    }

    [Fact]
    public void Browse_notices_a_submodule_being_checked_out()
    {
        AddSubmodules(_workspace, "!missing");
        var page = BrowseWorkspace();
        Assert.NotEmpty(page.GetItems().Single().Tags);

        File.WriteAllText(Path.Combine(_workspace, @"missing\.git"), "gitdir: ../.git/modules/missing\n");

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (page.GetItems().Single().Tags.Length > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(50);
        }

        Assert.Equal("Open in VS Code", page.GetItems().Single().Command.Name);
    }

    // ---- checking out ----

    private static GitRepoInfo Missing(string parent, string path) =>
        new(path.Split('/')[^1], $@"{parent}\{path.Replace('/', '\\')}")
        {
            Parent = new GitRepoInfo("parent", parent),
            SubmodulePath = path,
            IsCheckedOut = false,
        };

    private static string Tab(string title, string command) =>
        $"wt -d \"{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}\" --title \"{title}\" cmd.exe /d /c {command}";

    [Theory]
    [InlineData(GitRepoSettingsManager.OpenVSCodeAction, @"code --remote ""wsl+Ubuntu"" ""/home/me/my ws/a/b.c/""")]
    [InlineData(GitRepoSettingsManager.OpenTerminalAction, @"wt.exe -w 0 wsl.exe -d ""Ubuntu"" --cd ""/home/me/my ws/a/b.c""")]
    [InlineData(GitRepoSettingsManager.OpenFolderAction, @"explorer.exe ""\\wsl.localhost\Ubuntu\home\me\my ws\a\b.c""")]
    public void Checks_out_in_the_distro_then_opens(string action, string open)
    {
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(@"\\wsl.localhost\Ubuntu\home\me\my ws", "a/b.c"), action, _settings, launcher).Invoke();

        Assert.Equal(
            Tab("b.c", $@"wsl.exe -d ""Ubuntu"" --cd ""/home/me/my ws"" -e git submodule update --init ""a/b.c"" && ( {open} & cd . ) || pause"),
            Assert.Single(launcher.Launches));
    }

    [Fact]
    public void Checks_out_on_Windows_then_opens()
    {
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(@"C:\my ws", "a/b"), GitRepoSettingsManager.OpenVSCodeAction, _settings, launcher).Invoke();

        Assert.Equal(
            Tab("b", @"git -C ""C:\my ws"" submodule update --init ""a/b"" && ( code ""C:\my ws\a\b"" & cd . ) || pause"),
            Assert.Single(launcher.Launches));
    }

    // .gitmodules comes with the repository, so its paths must not be able to run commands
    [Theory]
    [InlineData(@"C:\ws", "a\" & calc & \"")]
    [InlineData(@"C:\ws", "a&calc")]
    [InlineData(@"C:\ws", "a|calc")]
    [InlineData(@"C:\ws", "a%PATH%")]
    [InlineData(@"C:\ws", "a^b")]
    [InlineData(@"C:\ws", "a>b")]
    [InlineData(@"C:\ws", "a;calc")]
    [InlineData(@"C:\ws", "a)b")]
    [InlineData(@"C:\ws", "a\nb")]
    [InlineData(@"C:\ws", "--reference/x")]
    [InlineData(@"C:\a&b", "x")]
    public void Wont_put_special_characters_on_the_command_line(string parent, string path)
    {
        var launcher = new RecordingLauncher();

        var result = new CheckOutSubmoduleCommand(Missing(parent, path), GitRepoSettingsManager.OpenVSCodeAction, _settings, launcher).Invoke();

        Assert.Equal(CommandResultKind.ShowToast, result.Kind);
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public void A_submodule_that_cant_be_checked_out_can_still_be_seen()
    {
        AddSubmodules(_workspace, "!a&b");

        var item = BrowseWorkspace().GetItems().Single();

        Assert.IsType<NoOpCommand>(item.Command);
        Assert.Equal(["Open on GitHub"], MenuNames(item));
    }
}
