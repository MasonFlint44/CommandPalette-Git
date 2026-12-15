// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using GitExtension.Models;

namespace GitExtension.Services;

/// <summary>
/// Lists a repository's submodules from its .gitmodules file, without running git.
/// </summary>
internal static class GitSubmodules
{
    // More than real repositories have. A repository listing itself over and over could
    // otherwise keep the scan busy forever.
    private const int MaxNesting = 5;
    private const int MaxSubmodules = 5000;

    /// <summary>
    /// The repository's submodules in the order .gitmodules lists them, including those not
    /// checked out. Checked-out ones have their own submodules filled in.
    /// </summary>
    public static List<GitRepoInfo> Read(GitRepoInfo parent) => Read(parent, 1, new StrongBox<int>(MaxSubmodules));

    /// <summary>The repositories and every submodule in them, at any level.</summary>
    public static IEnumerable<GitRepoInfo> Flatten(IEnumerable<GitRepoInfo> repos) =>
        repos.SelectMany(r => Flatten(r.Submodules).Prepend(r));

    /// <summary>
    /// Whether two scans found the same. Git activity feeds the ordering and the remote the menu,
    /// so changes to either count.
    /// </summary>
    public static bool SameRepos(IEnumerable<GitRepoInfo> before, IEnumerable<GitRepoInfo> after) =>
        Flatten(before).Select(Shown).SequenceEqual(Flatten(after).Select(Shown));

    private static (string, DateTimeOffset?, RemotePage?, bool, string?) Shown(GitRepoInfo repo) =>
        (repo.FullPath, repo.LastGitActivity, repo.Remote, repo.IsCheckedOut, repo.SubmoduleBranch);

    private static List<GitRepoInfo> Read(GitRepoInfo parent, int nesting, StrongBox<int> remaining)
    {
        string config;
        try
        {
            var file = Path.Combine(parent.FullPath, ".gitmodules");
            if (!File.Exists(file))
            {
                return [];
            }

            config = File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        // As in git, the last value wins
        var entries = GitRemotes.Entries(config, "submodule")
            .GroupBy(e => e.Name)
            .Select(g => (
                Path: g.LastOrDefault(e => e.Key == "path").Value?.TrimEnd('/'),
                Url: g.LastOrDefault(e => e.Key == "url").Value,
                Branch: g.LastOrDefault(e => e.Key == "branch").Value))
            .Where(e => e.Path is not null && IsInsideRepo(e.Path))
            .DistinctBy(e => e.Path);

        // In parallel, since each takes several reads and a WSL repository's go over a network
        // share. Only at the top: levels waiting on each other's threads can stall.
        var submodules = nesting == 1
            ? entries.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Select(e => ReadSubmodule(parent, e.Path!, e.Url, e.Branch, nesting, remaining))
            : entries.Select(e => ReadSubmodule(parent, e.Path!, e.Url, e.Branch, nesting, remaining));
        return [.. submodules.OfType<GitRepoInfo>()];
    }

    private static GitRepoInfo? ReadSubmodule(GitRepoInfo parent, string path, string? url, string? branch, int nesting, StrongBox<int> remaining)
    {
        if (Interlocked.Decrement(ref remaining.Value) < 0)
        {
            return null;
        }

        var fullPath = Path.Combine(parent.FullPath, path.Replace('/', '\\'));
        var dotGit = Path.Combine(fullPath, ".git");
        var checkedOut = Directory.Exists(dotGit) || File.Exists(dotGit);
        var (activity, remote) = checkedOut ? GitRepoScanner.ReadGitFolder(dotGit) : (null, null);

        var submodule = new GitRepoInfo(path[(path.LastIndexOf('/') + 1)..], fullPath)
        {
            Parent = parent,
            SubmodulePath = path,
            SubmoduleBranch = branch,
            IsCheckedOut = checkedOut,
            LastGitActivity = activity,
            Remote = remote ?? (url is null ? null : GitRemotes.SubmodulePage(url, parent.Remote)),
        };
        // Git never makes a submodule a link, and one could lead back up
        if (checkedOut && nesting < MaxNesting && new DirectoryInfo(fullPath).LinkTarget is null)
        {
            submodule.Submodules = Read(submodule, nesting + 1, remaining);
        }

        return submodule;
    }

    // .gitmodules comes with the repository, so its paths can't be trusted to stay in it. Windows
    // ignores dots and spaces at the end of a name, so one of only those is no name at all.
    private static bool IsInsideRepo(string path) =>
        path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
        path.IndexOfAny([':', '\\']) < 0 &&
        path.Split('/').All(part => part.TrimEnd('.', ' ').Length > 0);
}
