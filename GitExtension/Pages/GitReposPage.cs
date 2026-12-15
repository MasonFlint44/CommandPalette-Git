// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitExtension.Commands;
using GitExtension.Models;
using GitExtension.Services;
using GitExtension.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace GitExtension.Pages;

internal sealed partial class GitReposPage : DynamicListPage
{
    private static readonly IconInfo GitIcon =
        IconHelpers.FromRelativePaths("Assets\\git.light.svg", "Assets\\git.dark.svg");

    // Windows blue for Windows repos; WSL repos use their distro's brand colour when known.
    private static readonly OptionalColor WindowsTagColor = ColorHelpers.FromRgb(0x00, 0x78, 0xD4);
    private static readonly OptionalColor WslFallbackTagColor = ColorHelpers.FromRgb(0x6B, 0x4F, 0xBB);

    // Matched as name prefixes so versioned distros (Ubuntu-22.04, kali-linux, archlinux) get their colour.
    private static readonly (string Prefix, OptionalColor Color)[] DistroTagColors =
    [
        ("Ubuntu", ColorHelpers.FromRgb(0xE9, 0x54, 0x20)),
        ("Debian", ColorHelpers.FromRgb(0xA8, 0x00, 0x30)),
        ("openSUSE", ColorHelpers.FromRgb(0x73, 0xBA, 0x25)),
        ("Fedora", ColorHelpers.FromRgb(0x51, 0xA2, 0xDA)),
        ("Arch", ColorHelpers.FromRgb(0x17, 0x93, 0xD1)),
        ("kali", ColorHelpers.FromRgb(0x36, 0x7B, 0xF0)),
        ("AlmaLinux", ColorHelpers.FromRgb(0x0F, 0x4E, 0x6E)),
        ("OracleLinux", ColorHelpers.FromRgb(0xC7, 0x46, 0x34)),
    ];

    private readonly GitRepoSettingsManager _settingsManager;
    private readonly SetupPage _setupPage;
    private List<GitRepoInfo> _repos = [];
    private int _isScanning;
    private Task _initialScan = Task.CompletedTask;

    // Makes a background scan's "are these results still current?" check and its update of
    // _repos one step with respect to a settings change's rescan
    private readonly Lock _reposLock = new();

    // Cache of command items for dock pinning lookup
    private readonly Dictionary<string, ICommandItem> _commandItemCache = [];

    public GitReposPage(GitRepoSettingsManager settingsManager)
    {
        _settingsManager = settingsManager;
        _setupPage = new SetupPage(settingsManager);

        Icon = GitIcon;
        Title = "Browse git repositories";
        Name = "Open";
        PlaceholderText = "Search repositories...";

        _settingsManager.Settings.SettingsChanged += OnSettingsChanged;
        _settingsManager.ScanPathsUpdated += (s, e) => OnSettingsChanged(s, _settingsManager.Settings);

        // Re-sort once an open is recorded, so the repo moves up next time the list is shown
        _settingsManager.History.Changed += (s, e) => RaiseItemsChanged();

        // Scan in the background so a stopped WSL distro (which has to boot when its
        // \\wsl.localhost path is first touched) doesn't hold up loading the extension.
        _initialScan = RefreshReposInBackground();
    }

    private void OnSettingsChanged(object? sender, Microsoft.CommandPalette.Extensions.Toolkit.Settings settingsArgs)
    {
        // Cached items were built with the old settings (e.g. Default Action), including pinned ones
        lock (_reposLock)
        {
            _commandItemCache.Clear();
            RefreshRepos();
        }

        RaiseItemsChanged();
    }

    private void RefreshRepos()
    {
        if (string.IsNullOrWhiteSpace(_settingsManager.ScanPaths))
        {
            _repos = [];
            return;
        }

        _repos = GitRepoScanner.Scan(_settingsManager.ScanPaths, _settingsManager.MaxDepth);
    }

    private Task RefreshReposInBackground()
    {
        if (string.IsNullOrWhiteSpace(_settingsManager.ScanPaths))
        {
            return Task.CompletedTask;
        }

        // Skip if a scan is already running
        if (Interlocked.CompareExchange(ref _isScanning, 1, 0) != 0)
        {
            return Task.CompletedTask;
        }

        IsLoading = true;
        return Task.Run(() =>
        {
            try
            {
                var (scanPaths, maxDepth) = (_settingsManager.ScanPaths, _settingsManager.MaxDepth);
                var newRepos = GitRepoScanner.Scan(scanPaths, maxDepth);

                bool changed;
                lock (_reposLock)
                {
                    // The scan paths or depth changed while scanning: the settings change has
                    // already listed the new repos, and these are the old folder's
                    if (scanPaths != _settingsManager.ScanPaths || maxDepth != _settingsManager.MaxDepth)
                    {
                        return;
                    }

                    changed = !GitSubmodules.SameRepos(_repos, newRepos);
                    if (changed)
                    {
                        _repos = newRepos;
                    }
                }

                if (changed)
                {
                    RaiseItemsChanged();
                }
            }
            finally
            {
                IsLoading = false;
                Interlocked.Exchange(ref _isScanning, 0);
            }
        });
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        RaiseItemsChanged();
    }

    /// <summary>
    /// Resolves a command item by ID for dock pinning support.
    /// Falls back to building the item on-demand from _repos so that
    /// pinned dock items resolve even before the page has been visited.
    /// </summary>
    internal ICommandItem? GetCommandItemById(string id)
    {
        if (_commandItemCache.TryGetValue(id, out var item))
        {
            return item;
        }

        // Dock pins can be resolved before the initial background scan finishes,
        // so give it a few seconds before giving up on the ID.
        if (!_initialScan.IsCompleted)
        {
            _initialScan.Wait(TimeSpan.FromSeconds(5));
        }

        // On-demand resolution: find the repo by ID and build the same
        // fully-populated list item used by GetItems, so pinned dock items
        // get their context menu (MoreCommands) even before this page has
        // been visited.
        var repo = CheckedOutRepos().FirstOrDefault(r => RepoCommandId(r) == id);
        if (repo == null)
        {
            return null;
        }

        var listItem = BuildRepoListItem(repo);
        _commandItemCache[id] = listItem;
        return listItem;
    }

    private static string RepoCommandId(GitRepoInfo repo) => $"repo.{repo.FullPath}";

    private static string LocationLabel(GitRepoInfo repo) => repo.Distro ?? "Windows";

    private static Tag LocationTag(GitRepoInfo repo)
    {
        var background = !repo.IsWsl
            ? WindowsTagColor
            : DistroTagColors
                .Where(d => repo.Distro!.StartsWith(d.Prefix, StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Color)
                .DefaultIfEmpty(WslFallbackTagColor)
                .First();

        return new Tag(LocationLabel(repo))
        {
            Foreground = ColorHelpers.FromRgb(0xFF, 0xFF, 0xFF),
            Background = background,
            ToolTip = repo.IsWsl ? $"WSL ({repo.Distro})" : "Windows",
        };
    }

    public override IListItem[] GetItems()
    {
        // Trigger a background rescan each time the page is shown
        RefreshReposInBackground();

        if (_repos.Count == 0)
        {
            // The first scan is still running; show the loading bar rather than "no repositories".
            if (!_initialScan.IsCompleted)
            {
                return [];
            }

            return
            [
                new ListItem(new NoOpCommand())
                {
                    Title = "No git repositories found",
                    Subtitle = "Check your scan paths and depth in settings",
                },
                new ListItem(_setupPage)
                {
                    Title = "Change scan paths",
                    Icon = new IconInfo("\uE713"),
                },
            ];
        }

        var filtered = FilterRepos();
        _commandItemCache.Clear();

        var items = filtered.Select(repo =>
        {
            var listItem = BuildRepoListItem(repo);

            // Register for dock pinning
            _commandItemCache[RepoCommandId(repo)] = listItem;

            return listItem;
        }).ToList();

        return items.ToArray();
    }

    private static readonly KeyChord BrowseSubmodulesShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.S);

    private CommandContextItem BrowseSubmodulesItem(GitRepoInfo repo) =>
        new(new SubmodulesPage(repo, _settingsManager.History, BuildSubmoduleListItem)) { RequestedShortcut = BrowseSubmodulesShortcut };

    private static Tag SubmoduleCountTag(GitRepoInfo repo) =>
        new(repo.Submodules.Count == 1 ? "1 submodule" : $"{repo.Submodules.Count} submodules");

    /// <summary>A submodule's item on its repository's <see cref="SubmodulesPage"/>.</summary>
    private ListItem BuildSubmoduleListItem(GitRepoInfo submodule)
    {
        if (submodule.IsCheckedOut)
        {
            var listItem = BuildRepoListItem(submodule);
            listItem.Subtitle = submodule.SubmoduleFolder;
            listItem.Tags = submodule.Submodules.Count > 0 ? [SubmoduleCountTag(submodule)] : [];
            return listItem;
        }

        // Enter and Ctrl+Enter open it as they would any repository, after checking it out
        string[] openActions = [GitRepoSettingsManager.OpenVSCodeAction, GitRepoSettingsManager.OpenTerminalAction, GitRepoSettingsManager.OpenFolderAction];
        ICommand[] commands = CheckOutSubmoduleCommand.CanCheckOut(submodule)
            ? [.. openActions
                .OrderByDescending(a => a == _settingsManager.DefaultAction)
                .Select(a => new CheckOutSubmoduleCommand(submodule, a, _settingsManager))]
            : [new NoOpCommand()];

        List<IContextItem> moreCommands = [.. commands.Skip(1).Select(c => new CommandContextItem(c))];
        if (submodule.Remote is not null)
        {
            moreCommands.Add(new CommandContextItem(new OpenRemoteCommand(submodule.Remote)));
        }

        return new ListItem(commands[0])
        {
            Title = submodule.Name,
            Subtitle = submodule.SubmoduleFolder,
            Icon = GitIcon,
            Tags = [new Tag("not checked out")],
            MoreCommands = [.. moreCommands],
        };
    }

    private ListItem BuildRepoListItem(GitRepoInfo repo)
    {
        // In order of preference: Command Palette runs the first context menu item on Ctrl+Enter
        (string Action, InvokableCommand Command)[] openCommands =
        [
            (GitRepoSettingsManager.OpenVSCodeAction, new OpenInVSCodeCommand(repo, _settingsManager.History)),
            (GitRepoSettingsManager.OpenTerminalAction, new OpenInTerminalCommand(repo, _settingsManager)),
            (GitRepoSettingsManager.OpenFolderAction, new OpenFolderCommand(repo, _settingsManager.History)),
        ];

        // The Default Action setting picks what Enter does; the other open actions go in the
        // context menu, the first of them on Ctrl+Enter. Command Palette already lists the
        // default there, so it isn't repeated.
        var defaultCommand = openCommands.FirstOrDefault(c => c.Action == _settingsManager.DefaultAction).Command
            ?? openCommands[0].Command;
        defaultCommand.Id = RepoCommandId(repo);

        List<IContextItem> moreCommands =
        [
            .. openCommands.Where(c => c.Command != defaultCommand).Select(c => new CommandContextItem(c.Command)),
        ];
        if (repo.Submodules.Count > 0)
        {
            moreCommands.Add(BrowseSubmodulesItem(repo));
        }

        if (repo.Remote is not null)
        {
            moreCommands.Add(new CommandContextItem(new OpenRemoteCommand(repo.Remote)));
        }

        moreCommands.Add(new CommandContextItem(new CopyRepoPathCommand(repo)));
        if (repo.IsWsl)
        {
            moreCommands.Add(new CommandContextItem(new CopyRepoPathCommand(repo, windowsPath: true)));
        }

        moreCommands.Add(new CommandContextItem(new RepoTerminalProfilePage(repo, _settingsManager)));
        if (repo.IsWsl)
        {
            moreCommands.Add(new CommandContextItem(new RepoTerminalProfilePage(repo, _settingsManager, wholeDistro: true)));
        }

        moreCommands.Add(new CommandContextItem(_settingsManager.Settings.SettingsPage) { Title = "Settings", Icon = new IconInfo("\uE713") });

        List<ITag> tags = [LocationTag(repo)];
        if (repo.Parent is not null)
        {
            tags.Add(new Tag($"in {repo.Parent.Name}"));
        }

        if (repo.Submodules.Count > 0)
        {
            tags.Add(SubmoduleCountTag(repo));
        }

        return new ListItem(defaultCommand)
        {
            Title = repo.Name,
            Subtitle = repo.DisplayPath,
            Icon = GitIcon,
            Tags = [.. tags],
            MoreCommands = [.. moreCommands],
        };
    }

    // Every repository with something to open: those found by the scan, then their submodules. A
    // submodule's folder can be under a scan path of its own too, and is then listed once.
    private IEnumerable<GitRepoInfo> CheckedOutRepos() =>
        _repos.Concat(GitSubmodules.Flatten(_repos).Where(r => r.Parent is not null && r.IsCheckedOut)).DistinctBy(r => r.ChoiceKey);

    // Submodules only show up in a search, and only by name: they all have their repository's name
    // in their path, so searching for it would list every one
    private List<GitRepoInfo> FilterRepos() =>
        RepoRanker.Rank(
            string.IsNullOrWhiteSpace(SearchText) ? _repos : CheckedOutRepos(),
            SearchText,
            _settingsManager.History,
            repo => repo.Parent is null ? LocationLabel(repo) : string.Empty,
            DateTimeOffset.UtcNow,
            repo => repo.Parent is null ? repo.DisplayPath : string.Empty);
}
