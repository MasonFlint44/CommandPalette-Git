// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitExtension.Models;
using GitExtension.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Pages;

/// <summary>
/// Lists a repository's submodules, including those not checked out. A submodule with its own
/// submodules has a page like this one.
/// </summary>
internal sealed partial class SubmodulesPage : DynamicListPage
{
    private readonly GitRepoInfo _repo;
    private readonly RepoHistory _history;
    private readonly Func<GitRepoInfo, IListItem> _buildItem;
    private IReadOnlyList<GitRepoInfo> _submodules;
    private readonly RefreshThrottle _throttle = new();
    private int _isReading;

    public SubmodulesPage(GitRepoInfo repo, RepoHistory history, Func<GitRepoInfo, IListItem> buildItem)
    {
        _repo = repo;
        _history = history;
        _buildItem = buildItem;
        _submodules = repo.Submodules;

        Icon = new IconInfo("\uE8FD"); // BulletedList icon
        Name = "Browse submodules";
        Title = repo.Name;
        PlaceholderText = $"Search submodules of {repo.Name}...";
        EmptyContent = new CommandItem(new NoOpCommand()) { Title = "No matching submodules", Icon = Icon };
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        _throttle.SearchChanged();
        RaiseItemsChanged();
    }

    /// <summary>Rebuilds the list's items, for when the settings they were built with change.</summary>
    public void RebuildItems() => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        // One may have been checked out since the repository was scanned
        if (_throttle.ShouldRefresh())
        {
            _ = RefreshInBackground();
        }

        var submodules = string.IsNullOrWhiteSpace(SearchText)
            ? _submodules
                .OrderByDescending(s => s.IsCheckedOut)
                .ThenBy(s => s.SubmoduleFolder, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            : RepoRanker.Rank(_submodules, SearchText, _history, _ => string.Empty, DateTimeOffset.UtcNow, s => s.SubmodulePath!).AsEnumerable();

        return [.. submodules.Select(_buildItem)];
    }

    private Task RefreshInBackground()
    {
        if (Interlocked.CompareExchange(ref _isReading, 1, 0) != 0)
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            var changed = false;
            try
            {
                var submodules = GitSubmodules.Read(_repo);
                changed = !GitSubmodules.SameRepos(_submodules, submodules);
                if (changed)
                {
                    _submodules = submodules;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _isReading, 0);
            }

            if (changed)
            {
                RaiseItemsChanged();
            }
        });
    }
}
