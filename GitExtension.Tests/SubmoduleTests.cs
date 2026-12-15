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

        Assert.Equal(["workspace", "loop"], GitSubmodules.Flatten(Scan()).Select(r => r.Name));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("a/../../outside")]
    [InlineData("/absolute")]
    [InlineData("C:/Windows")]
    [InlineData("a//b")]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData(".. /outside")]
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

    [Fact]
    public void Reads_submodules_nested_several_levels_deep()
    {
        void Nest(string repo, int levels)
        {
            AddSubmodules(repo, "a", "b", "c");
            foreach (var name in levels > 1 ? (string[])["a", "b", "c"] : [])
            {
                Nest(Path.Combine(repo, name), levels - 1);
            }
        }

        // As deep as the scan goes: it stalled here when every level read its own in parallel
        Nest(_workspace, 5);

        var scan = Task.Run(Scan, TestContext.Current.CancellationToken);

        Assert.True(scan.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "The scan stalled");
        Assert.Equal(1 + 3 + 9 + 27 + 81 + 243, GitSubmodules.Flatten(scan.Result).Count());
    }

    [Fact]
    public void Lists_a_path_once()
    {
        AddSubmodules(_workspace, "api");
        File.AppendAllText(Path.Combine(_workspace, ".gitmodules"), "[submodule \"again\"]\n\tpath = api\n\turl = https://github.com/me/again.git\n");

        Assert.Equal(["api"], Submodules().Select(s => s.Name));
    }

    [Theory]
    [InlineData("git@a..b:me/r")]
    [InlineData("git@a%b:me/r")]
    [InlineData("<host>:me/r")]
    public void An_odd_remote_doesnt_stop_the_scan(string remote)
    {
        File.WriteAllText(Path.Combine(_workspace, @".git\config"), $"[remote \"origin\"]\n\turl = {remote}\n");
        File.WriteAllText(Path.Combine(_workspace, ".gitmodules"), "[submodule \"x\"]\n\tpath = x\n\turl = ../x.git\n");

        Assert.Equal("x", Assert.Single(Submodules()).Name);
    }

    [Fact]
    public void A_scan_path_that_is_a_repo_can_end_in_a_backslash()
    {
        var repo = Assert.Single(GitRepoScanner.Scan(_workspace + @"\", 3));

        Assert.Equal(("workspace", _workspace), (repo.Name, repo.FullPath));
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
    [InlineData(GitRepoSettingsManager.OpenTerminalAction, "Check out and open in terminal", "Check out and open in VS Code", "Check out and open folder")]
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

    // Command Palette only asks for items again when the page says they changed

    /// <summary>Counts the page's changes from here on; wait for one with <see cref="SpinWait"/>.</summary>
    private static Func<int> CountChanges(ListPage page)
    {
        var changes = 0;
        page.ItemsChanged += (_, _) => Interlocked.Increment(ref changes);
        return () => Volatile.Read(ref changes);
    }

    private static bool Eventually(Func<bool> condition) => SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10));

    /// <summary>Waits until the page has finished rereading, so that its next change is the test's.</summary>
    private static void Settle(Func<int> changes)
    {
        int before;
        do
        {
            before = changes();
            Thread.Sleep(300);
        }
        while (changes() != before);
    }

    [Fact]
    public void Searching_either_page_updates_its_list()
    {
        AddSubmodules(_workspace, "api");
        foreach (DynamicListPage page in (DynamicListPage[])[ScannedPage(), BrowseWorkspace()])
        {
            var changes = CountChanges(page);
            Settle(changes);
            var before = changes();

            page.SearchText = "x";

            Assert.True(changes() > before, $"{page.GetType().Name} didn't say its items changed");
        }
    }

    [Fact]
    public void Browse_updates_its_list_after_a_checkout()
    {
        AddSubmodules(_workspace, "!missing");
        var page = BrowseWorkspace();
        var changes = CountChanges(page);

        File.WriteAllText(Path.Combine(_workspace, @"missing\.git"), "gitdir: ../.git/modules/missing\n");
        page.GetItems();

        Assert.True(Eventually(() => changes() > 0));
    }

    [Fact]
    public void The_main_list_updates_after_a_nested_checkout()
    {
        AddSubmodules(_workspace, "outer");
        AddSubmodules(Path.Combine(_workspace, "outer"), "!inner");
        var page = ScannedPage();
        var changes = CountChanges(page);
        Settle(changes);
        var before = changes();

        File.WriteAllText(Path.Combine(_workspace, @"outer\inner\.git"), "gitdir: ../../.git/modules/inner\n");
        page.GetItems();

        Assert.True(Eventually(() => changes() > before));
    }

    [Fact]
    public void An_open_browse_page_follows_the_default_action()
    {
        AddSubmodules(_workspace, "api", "!missing");
        var repos = ScannedPage();
        var page = (SubmodulesPage)BrowseItem(repos.GetItems().Single())!.Command!;
        var changes = CountChanges(page);

        _settings.Settings.Update($$"""{ "gitRepos.defaultAction": "{{GitRepoSettingsManager.OpenFolderAction}}" }""");
        _settings.UpdateScanPaths(_root);

        Assert.True(changes() > 0);
        Assert.Equal(["Open folder", "Check out and open folder"], page.GetItems().Select(i => i.Command.Name));
        GC.KeepAlive(repos);
    }

    [Fact]
    public void A_checked_out_submodule_has_the_same_command_and_menu_on_both_pages()
    {
        AddSubmodules(_workspace, "quokka");
        var page = ScannedPage();
        page.SearchText = "quokka";

        var listed = page.GetItems().Single();
        var browsed = BrowseWorkspace().GetItems().Single();

        Assert.NotEmpty(browsed.Command.Id);
        Assert.Equal((listed.Command.Id, listed.Command.Name), (browsed.Command.Id, browsed.Command.Name));
        Assert.Equal(MenuNames(listed), MenuNames(browsed));
    }

    [Fact]
    public void No_matches_says_so()
    {
        AddSubmodules(_workspace, "api");
        foreach (DynamicListPage page in (DynamicListPage[])[ScannedPage(), BrowseWorkspace()])
        {
            page.SearchText = "zzzzzz";

            Assert.Empty(page.GetItems());
            Assert.StartsWith("No matching", page.EmptyContent?.Title, StringComparison.Ordinal);
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    [Fact]
    public void Typing_only_rereads_now_and_then()
    {
        var time = new ManualTime();
        var throttle = new RefreshThrottle(time);
        Assert.True(throttle.ShouldRefresh());
        Assert.True(throttle.ShouldRefresh());

        throttle.SearchChanged();
        Assert.False(throttle.ShouldRefresh());

        // Not a search: the page was opened again
        Assert.True(throttle.ShouldRefresh());

        time.Now = TimeSpan.FromMinutes(1);
        throttle.SearchChanged();
        Assert.True(throttle.ShouldRefresh());
    }

    // ---- checking out ----

    private void StayOnCommit() =>
        _settings.Settings.Update($$"""{ "gitRepos.submoduleCheckout": "{{GitRepoSettingsManager.StayOnCommit}}" }""");

    private static GitRepoInfo Missing(string parent, string path, string? branch = null) =>
        new(path.Split('/')[^1], $@"{parent}\{path.Replace('/', '\\')}")
        {
            Parent = new GitRepoInfo("parent", parent),
            SubmodulePath = path,
            SubmoduleBranch = branch,
            IsCheckedOut = false,
        };

    private const string NothingCheckedOut = "echo Git did not check anything out: this may not be a submodule. & pause";

    private static string Tab(string title, string command) =>
        $"wt -d \"{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}\" --title=\"{title}\" cmd.exe /d /c {command}";

    [Theory]
    [InlineData(GitRepoSettingsManager.OpenVSCodeAction, @"start code.exe --folder-uri=""vscode-remote://wsl+Ubuntu/home/me/my%20ws/a/b.c""")]
    [InlineData(GitRepoSettingsManager.OpenTerminalAction, @"wt.exe -w 0 wsl.exe -d ""Ubuntu"" --cd ""/home/me/my ws/a/b.c""")]
    [InlineData(GitRepoSettingsManager.OpenFolderAction, @"explorer.exe ""\\wsl.localhost\Ubuntu\home\me\my ws\a\b.c"" & cd .")]
    public void Checks_out_in_the_distro_then_opens(string action, string open)
    {
        StayOnCommit();
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(@"\\wsl.localhost\Ubuntu\home\me\my ws", "a/b.c"), action, _settings, launcher).Invoke();

        Assert.Equal(
            Tab("b.c", $@"wsl.exe -d ""Ubuntu"" --cd ""/home/me/my ws"" -e git --literal-pathspecs submodule update --init --checkout -- ""a/b.c"" && ( if exist ""\\wsl.localhost\Ubuntu\home\me\my ws\a\b.c\.git"" ( {open} ) else ( {NothingCheckedOut} ) ) || pause"),
            Assert.Single(launcher.Launches));
    }

    [Fact]
    public void Checks_out_on_Windows_then_opens()
    {
        StayOnCommit();
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(@"C:\my ws", "a/b"), GitRepoSettingsManager.OpenVSCodeAction, _settings, launcher).Invoke();

        Assert.Equal(
            Tab("b", $@"git -C ""C:\my ws"" --literal-pathspecs submodule update --init --checkout -- ""a/b"" && ( if exist ""C:\my ws\a\b\.git"" ( start code.exe ""C:\my ws\a\b"" ) else ( {NothingCheckedOut} ) ) || pause"),
            Assert.Single(launcher.Launches));
    }

    private const string ToBranch =
        @"-c ""alias.to-branch=!git fetch origin && (git remote set-head origin --auto || :) && " +
        "b=${1:-$(git rev-parse --abbrev-ref origin/HEAD | cut -c8-)} && " +
        @"git switch --guess $b && git merge --ff-only origin/$b && :"" to-branch ";

    private const string SayIfNotLatest =
        "( if defined GITEXT_STAY ( echo Could not bring the submodule to the latest commit on its branch. & pause ) )";

    [Theory]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\ws", @"wsl.exe -d ""Ubuntu"" --cd ""/home/me/ws/x"" -e git", @"explorer.exe ""\\wsl.localhost\Ubuntu\home\me\ws\x"" & cd .")]
    [InlineData(@"C:\ws", @"git -C ""C:\ws\x""", @"explorer.exe ""C:\ws\x"" & cd .")]
    public void Puts_a_submodule_on_its_branch_before_opening_it(string parent, string gitInSubmodule, string open)
    {
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(parent, "x"), GitRepoSettingsManager.OpenFolderAction, _settings, launcher).Invoke();

        Assert.Contains(
            $@"\.git"" ( ( {gitInSubmodule} {ToBranch}|| set GITEXT_STAY=1 ) & ( {open} ) && {SayIfNotLatest} ) else (",
            Assert.Single(launcher.Launches),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("release/2.x", "release/2.x ")]
    [InlineData(null, "")]
    [InlineData(".", "")]
    [InlineData("--orphan", "")]
    [InlineData("a & calc", "")]
    [InlineData("a;calc", "")]
    [InlineData("%PATH%", "")]
    [InlineData("a\nb", "")]
    [InlineData("a\n", "")]
    [InlineData("$(calc)", "")]
    public void Only_a_plain_branch_name_goes_on_the_command_line(string? branch, string argument)
    {
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(Missing(@"C:\ws", "x", branch), GitRepoSettingsManager.OpenFolderAction, _settings, launcher).Invoke();

        Assert.Contains($"to-branch {argument}|| set", Assert.Single(launcher.Launches), StringComparison.Ordinal);
    }

    [Fact]
    public void Reads_the_branch_a_submodule_follows()
    {
        AddSubmodules(_workspace, "plain", "release");
        File.AppendAllText(Path.Combine(_workspace, ".gitmodules"), "\tbranch = release/2.x\n");

        Assert.Equal([null, "release/2.x"], Submodules().Select(s => s.SubmoduleBranch));
    }

    [Fact]
    public void Checking_out_counts_as_a_use()
    {
        var submodule = Missing(@"C:\ws", "a/b");

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenVSCodeAction, _settings, new RecordingLauncher()).Invoke();

        Assert.True(_settings.History.Weight(submodule, DateTimeOffset.UtcNow) > 0);
    }

    // Checking it out again would take it off its branch
    [Fact]
    public void Only_opens_a_submodule_checked_out_since_it_was_listed()
    {
        AddSubmodules(_workspace, "!missing");
        var submodule = Submodules().Single();
        File.WriteAllText(Path.Combine(_workspace, @"missing\.git"), "gitdir: ../.git/modules/missing\n");
        var launcher = new RecordingLauncher();

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenVSCodeAction, _settings, launcher).Invoke();

        Assert.Equal($@"code ""{submodule.FullPath}"" (in {submodule.FullPath})", Assert.Single(launcher.Launches));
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
    [InlineData(@"C:\ws", "a,b")]
    [InlineData(@"C:\ws", "a=b")]
    [InlineData(@"D:\", "x")]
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
    public void A_submodule_that_cant_be_checked_out_says_why()
    {
        AddSubmodules(_workspace, "!a&b");

        var item = BrowseWorkspace().GetItems().Single();

        Assert.Equal("Check out and open in VS Code", item.Command.Name);
        Assert.Equal(CommandResultKind.ShowToast, ((CheckOutSubmoduleCommand)item.Command).Invoke().Kind);
    }
}
