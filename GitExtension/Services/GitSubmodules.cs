// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GitExtension.Models;

namespace GitExtension.Services;

/// <summary>
/// Lists a repository's submodules from its .gitmodules file, without running git.
/// </summary>
internal static class GitSubmodules
{
    // Deeper than real repositories nest, and an end for a link that leads back up
    private const int MaxNesting = 5;

    /// <summary>
    /// The repository's submodules in the order .gitmodules lists them, including those not
    /// checked out. Checked-out ones have their own submodules filled in.
    /// </summary>
    public static List<GitRepoInfo> Read(GitRepoInfo parent) => Read(parent, 1);

    /// <summary>The repositories and every submodule in them, at any level.</summary>
    public static IEnumerable<GitRepoInfo> Flatten(IEnumerable<GitRepoInfo> repos) =>
        repos.SelectMany(r => Flatten(r.Submodules).Prepend(r));

    /// <summary>
    /// Whether two scans found the same. Git activity feeds the ordering and the remote the menu,
    /// so changes to either count.
    /// </summary>
    public static bool SameRepos(IEnumerable<GitRepoInfo> before, IEnumerable<GitRepoInfo> after) =>
        Flatten(before).Select(Shown).SequenceEqual(Flatten(after).Select(Shown));

    private static (string, DateTimeOffset?, RemotePage?, bool) Shown(GitRepoInfo repo) =>
        (repo.FullPath, repo.LastGitActivity, repo.Remote, repo.IsCheckedOut);

    private static List<GitRepoInfo> Read(GitRepoInfo parent, int nesting)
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

        // In parallel, since each takes several reads and a WSL repository's go over a network share
        return GitRemotes.Entries(config, "submodule")
            .GroupBy(e => e.Name)
            .AsParallel()
            .AsOrdered()
            .WithDegreeOfParallelism(8)
            .Select(entry => ReadSubmodule(parent, entry, nesting))
            .OfType<GitRepoInfo>()
            .ToList();
    }

    private static GitRepoInfo? ReadSubmodule(GitRepoInfo parent, IEnumerable<(string Name, string Key, string Value)> entry, int nesting)
    {
        // As in git, the last value wins
        var path = entry.LastOrDefault(e => e.Key == "path").Value?.TrimEnd('/');
        var url = entry.LastOrDefault(e => e.Key == "url").Value;
        if (path is null || !IsInsideRepo(path))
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
            IsCheckedOut = checkedOut,
            LastGitActivity = activity,
            Remote = remote ?? (url is null ? null : GitRemotes.SubmodulePage(url, parent.Remote)),
        };
        if (checkedOut && nesting < MaxNesting)
        {
            submodule.Submodules = Read(submodule, nesting + 1);
        }

        return submodule;
    }

    // .gitmodules comes with the repository, so its paths can't be trusted to stay in it
    private static bool IsInsideRepo(string path) =>
        path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
        path.IndexOfAny([':', '\\']) < 0 &&
        path.Split('/').All(part => part.Length > 0 && part is not ("." or ".."));
}
