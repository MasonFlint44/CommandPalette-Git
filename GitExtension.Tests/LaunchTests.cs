// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using GitExtension.Commands;
using GitExtension.Models;
using GitExtension.Services;
using GitExtension.Settings;

namespace GitExtension.Tests;

/// <summary>
/// Launches the real programs against this machine's Windows Terminal settings, registry and
/// Ubuntu distro, and checks where they opened. They open and close windows, so they only run
/// when GITEXTENSION_LAUNCH_TESTS=1. Each test works in its own scratch folders (one in
/// Ubuntu's /tmp, one in Windows' temp folder) and closes only the windows it opened.
/// </summary>
public sealed class LaunchTests : IDisposable
{
    private const string Skip = "Opens real windows; set GITEXTENSION_LAUNCH_TESTS=1 to run";
    private const string Distro = "Ubuntu";
    private const string TerminalWindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);

    private readonly string _id = Guid.NewGuid().ToString("N")[..8];
    private readonly string _linuxRoot;
    private readonly string _windowsRoot;
    private readonly GitRepoSettingsManager _settings;
    private readonly List<IntPtr> _windowsToClose = [];
    private readonly List<string> _explorerFoldersToClose = [];

    public LaunchTests()
    {
        _linuxRoot = $"/tmp/gitext-test-{_id}";
        _windowsRoot = Path.Combine(Path.GetTempPath(), $"gitext-test-{_id}");
        _settings = new GitRepoSettingsManager(Path.Combine(_windowsRoot, "settings"));
    }

    public static bool Enabled => Environment.GetEnvironmentVariable("GITEXTENSION_LAUNCH_TESTS") == "1";

    // A repo folder with a space, a dot (VS Code can take it for a file) and a unique name, so
    // windows can be found by title
    private string RepoName => $"gitext.test repo {_id}";

    private GitRepoInfo MakeWslRepo(string? name = null)
    {
        name ??= RepoName;
        var linuxPath = $"{_linuxRoot}/{name}";
        Wsl($"mkdir -p \"$1/.git\"", linuxPath);
        return new GitRepoInfo(name, $@"\\wsl.localhost\{Distro}{linuxPath.Replace('/', '\\')}");
    }

    private GitRepoInfo MakeWindowsRepo()
    {
        var path = Path.Combine(_windowsRoot, RepoName);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        return new GitRepoInfo(RepoName, path);
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Registry_gives_the_registered_distro_spelling()
    {
        Assert.Equal(Distro, WslDistros.Canonicalize(Distro.ToLowerInvariant()));
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Scanning_a_WSL_path_finds_its_repos()
    {
        MakeWslRepo();

        var repo = Assert.Single(GitRepoScanner.Scan($@"\\wsl.localhost\{Distro.ToLowerInvariant()}{_linuxRoot.Replace('/', '\\')}", 2));

        Assert.Equal(Distro, repo.Distro);
        Assert.Equal($"{_linuxRoot}/{RepoName}", repo.LinuxPath);
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Ubuntu_repos_default_to_the_Ubuntu_apps_profile()
    {
        var profile = TerminalProfiles.Resolve(MakeWslRepo(), _settings, TerminalProfiles.Load());

        Assert.NotNull(profile);
        Assert.Equal(TerminalProfileKind.StoreApp, profile.Kind);
        Assert.True(profile.IsDistroLauncher);
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Terminal_opens_a_WSL_repo_in_its_folder_with_the_default_profile()
    {
        var repo = MakeWslRepo();

        OpenInTerminal(repo);

        Assert.NotEmpty(WaitForShellsIn(repo.LinuxPath!));
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Terminal_opens_a_WSL_repo_in_its_folder_with_the_generated_profile()
    {
        var repo = MakeWslRepo();
        _settings.SetRepoTerminalProfile(repo.ChoiceKey, TerminalProfiles.GeneratedWslProfileId(Distro));

        OpenInTerminal(repo);

        Assert.NotEmpty(WaitForShellsIn(repo.LinuxPath!));
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Terminal_opens_a_Windows_repo_under_mnt_with_the_generated_WSL_profile()
    {
        var repo = MakeWindowsRepo();
        _settings.SetRepoTerminalProfile(repo.ChoiceKey, TerminalProfiles.GeneratedWslProfileId(Distro));

        OpenInTerminal(repo);

        var drive = char.ToLowerInvariant(repo.FullPath[0]);
        Assert.NotEmpty(WaitForShellsIn($"/mnt/{drive}{repo.FullPath[2..].Replace('\\', '/')}"));
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void VS_Code_opens_a_WSL_repo_through_the_WSL_remote()
    {
        new OpenInVSCodeCommand(MakeWslRepo()).Invoke();

        var title = WaitForWindow(title => title.Contains(RepoName, StringComparison.Ordinal), TimeSpan.FromSeconds(90));

        Assert.Contains($"[WSL: {Distro}]", title, StringComparison.Ordinal);
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void VS_Code_goes_to_the_window_a_WSL_repo_is_already_open_in()
    {
        var repo = MakeWslRepo($"gitext-test-repo-{_id}");
        bool IsRepoWindow(string title) => title.Contains(repo.Name, StringComparison.Ordinal);

        // As VS Code's own command line opens it
        Launcher.Default.Shell("code", $"--remote \"wsl+{Distro}\" \"{repo.LinuxPath}\"");
        WaitForWindow(IsRepoWindow, TimeSpan.FromSeconds(90));

        new OpenInVSCodeCommand(repo).Invoke();

        List<IntPtr> windows = [];
        var openedAnother = WaitUntil(
            () => (windows = [.. TopLevelWindows(null).Where(w => IsRepoWindow(WindowTitle(w)))]).Count > 1,
            TimeSpan.FromSeconds(20));
        _windowsToClose.AddRange(windows);
        Assert.False(openedAnother, "Opened a second window");
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void VS_Code_opens_a_Windows_repo()
    {
        new OpenInVSCodeCommand(MakeWindowsRepo()).Invoke();

        var title = WaitForWindow(title => title.Contains(RepoName, StringComparison.Ordinal), TimeSpan.FromSeconds(60));

        Assert.DoesNotContain("[WSL", title, StringComparison.Ordinal);
    }

    [Theory(Skip = Skip, SkipUnless = nameof(Enabled))]
    [InlineData(true)]
    [InlineData(false)]
    public void Checking_out_a_submodule_opens_it_on_its_branch_and_closes_the_terminal(bool wsl)
    {
        var submodule = MakeMissingSubmodule(wsl);

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenVSCodeAction, _settings, new NewWindowLauncher()).Invoke();

        var title = WaitForWindow(
            title => title.Contains(submodule.Name, StringComparison.Ordinal) && title.Contains("Visual Studio Code", StringComparison.Ordinal),
            TimeSpan.FromSeconds(90));
        Assert.Equal(wsl, title.Contains($"[WSL: {Distro}]", StringComparison.Ordinal));
        Assert.Equal("new", File.ReadAllText(Path.Combine(submodule.FullPath, "readme")).Trim());
        Assert.Equal("trunk", CurrentBranch(submodule));
        AssertTerminalCloses();
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Checking_out_can_stay_on_the_recorded_commit()
    {
        _settings.Settings.Update($$"""{ "gitRepos.submoduleCheckout": "{{GitRepoSettingsManager.StayOnCommit}}" }""");
        var submodule = MakeMissingSubmodule();

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenFolderAction, _settings, new NewWindowLauncher()).Invoke();

        Assert.True(WaitForExplorerAt(submodule.FullPath), $"No Explorer window at {submodule.FullPath}");
        Assert.Equal("old", File.ReadAllText(Path.Combine(submodule.FullPath, "readme")).Trim());
        Assert.Equal(string.Empty, CurrentBranch(submodule));
        AssertTerminalCloses();
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void A_submodule_that_cant_get_the_latest_still_opens_and_the_terminal_says_so()
    {
        var submodule = MakeMissingSubmodule();
        Wsl("rm -rf \"$1/source\"", _linuxRoot);

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenFolderAction, _settings, new NewWindowLauncher()).Invoke();

        Assert.True(WaitForExplorerAt(submodule.FullPath), $"No Explorer window at {submodule.FullPath}");
        Assert.Equal("old", File.ReadAllText(Path.Combine(submodule.FullPath, "readme")).Trim());

        Thread.Sleep(TimeSpan.FromSeconds(5));
        var terminals = TerminalWindows().ToList();
        _windowsToClose.AddRange(terminals);
        Assert.NotEmpty(terminals);
    }

    private static string CurrentBranch(GitRepoInfo repo)
    {
        var dotGit = File.ReadAllText(Path.Combine(repo.FullPath, ".git"))["gitdir: ".Length..].Trim();
        var head = File.ReadAllText(Path.Combine(Path.GetFullPath(dotGit.Replace('/', '\\'), repo.FullPath), "HEAD")).Trim();
        const string prefix = "ref: refs/heads/";
        return head.StartsWith(prefix, StringComparison.Ordinal) ? head[prefix.Length..] : string.Empty;
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Checking_out_a_WSL_submodule_opens_its_folder_and_closes_the_terminal()
    {
        var submodule = MakeMissingSubmodule();

        new CheckOutSubmoduleCommand(submodule, GitRepoSettingsManager.OpenFolderAction, _settings, new NewWindowLauncher()).Invoke();

        Assert.True(WaitForExplorerAt(submodule.FullPath), $"No Explorer window at {submodule.FullPath}");
        Assert.True(File.Exists(Path.Combine(submodule.FullPath, "readme")));
        AssertTerminalCloses();
    }

    private void AssertTerminalCloses()
    {
        List<IntPtr> terminals = [];
        var closed = WaitUntil(() => (terminals = [.. TerminalWindows()]).Count == 0, LaunchTimeout);
        _windowsToClose.AddRange(terminals);
        Assert.True(closed, $"The terminal stayed open: {string.Join(", ", terminals.Select(WindowTitle))}");
    }

    [Theory(Skip = Skip, SkipUnless = nameof(Enabled))]
    [InlineData("not in git")]
    [InlineData("a file")]
    public void The_terminal_stays_open_when_nothing_is_checked_out(string path)
    {
        var submodule = MakeMissingSubmodule();
        var notSubmodule = new GitRepoInfo($"{path} {_id}", Path.Combine(submodule.Parent!.FullPath, path)) { Parent = submodule.Parent, SubmodulePath = path, IsCheckedOut = false };

        new CheckOutSubmoduleCommand(notSubmodule, GitRepoSettingsManager.OpenVSCodeAction, _settings, new NewWindowLauncher()).Invoke();

        List<IntPtr> terminals = [];
        var opened = WaitUntil(() => (terminals = [.. TerminalWindows()]).Count > 0, LaunchTimeout);
        _windowsToClose.AddRange(terminals);
        Assert.True(opened, "No terminal opened");

        Thread.Sleep(TimeSpan.FromSeconds(8));
        Assert.NotEmpty(TerminalWindows());
    }

    /// <summary>
    /// A real repository with a file, "a file", and a submodule that isn't checked out. Its readme
    /// says "old" at the recorded commit and "new" at the latest on its default branch, trunk.
    /// </summary>
    private GitRepoInfo MakeMissingSubmodule(bool wsl = true)
    {
        var name = $"gitext.test sub {_id}";
        var parent = wsl ? MakeWslRepo() : MakeWindowsRepo();

        // Git keeps the submodule's own repository after deinit, so checking it out needs no network
        var script =
            """
            export GIT_AUTHOR_NAME=t GIT_AUTHOR_EMAIL=t@t GIT_COMMITTER_NAME=t GIT_COMMITTER_EMAIL=t@t
            git init -q -b trunk "$1/../source" && cd "$1/../source" && echo old > readme && git add . && git commit -qm x &&
            rm -rf "$1/.git" && git init -q "$1" && cd "$1" && echo hi > "a file" && git add . &&
            git -c protocol.file.allow=always submodule --quiet add "$1/../source" "in a folder/$2" &&
            git commit -qm x && git submodule --quiet deinit -f "in a folder/$2" &&
            cd "$1/../source" && echo new > readme && git commit -qam y
            :
            """.ReplaceLineEndings("\n");
        if (wsl)
        {
            Wsl(script, parent.LinuxPath!, name);
        }
        else
        {
            // Git for Windows runs aliases in its own sh
            Run("git", "-C", _windowsRoot, "-c", $"alias.setup=!{script}", "setup", parent.FullPath.Replace('\\', '/'), name);
        }

        return new GitRepoInfo(name, $@"{parent.FullPath}\in a folder\{name}")
        {
            Parent = parent,
            SubmodulePath = $"in a folder/{name}",
            IsCheckedOut = false,
        };
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Explorer_opens_a_WSL_repo()
    {
        var repo = MakeWslRepo();

        new OpenFolderCommand(repo).Invoke();

        Assert.True(WaitForExplorerAt(repo.FullPath), $"No Explorer window at {repo.FullPath}");
    }

    [Fact(Skip = Skip, SkipUnless = nameof(Enabled))]
    public void Explorer_opens_a_Windows_repo()
    {
        var repo = MakeWindowsRepo();

        new OpenFolderCommand(repo).Invoke();

        Assert.True(WaitForExplorerAt(repo.FullPath), $"No Explorer window at {repo.FullPath}");
    }

    /// <summary>
    /// The Terminal windows this test opened, by the ID in their title. Windows that merely appeared
    /// during the test could be the user's, and closing one ends what's running in it.
    /// </summary>
    private List<IntPtr> TerminalWindows() =>
        [.. TopLevelWindows(TerminalWindowClass).Where(w => WindowTitle(w).Contains(_id, StringComparison.Ordinal))];

    /// <summary>
    /// Runs the command as Command Palette would, but in a new Terminal window, so that closing
    /// it afterwards can't close tabs the user has open.
    /// </summary>
    private void OpenInTerminal(GitRepoInfo repo)
    {
        new OpenInTerminalCommand(repo, _settings, new NewWindowLauncher($"--title=gitext-{_id} --suppressApplicationTitle ")).Invoke();

        List<IntPtr> opened = [];
        var found = WaitUntil(() => (opened = [.. TerminalWindows()]).Count > 0, LaunchTimeout);
        _windowsToClose.AddRange(opened);
        Assert.True(found, "No new Windows Terminal window opened");
    }

    private sealed class NewWindowLauncher(string options = "") : Launcher
    {
        public override void Terminal(string arguments) => base.Terminal($"-w new {options}{arguments}");
    }

    /// <summary>The names of the processes in the distro whose working folder is <paramref name="linuxPath"/>.</summary>
    private static List<string> WaitForShellsIn(string linuxPath)
    {
        List<string> names = [];
        WaitUntil(
            () => (names = [.. Wsl("for p in /proc/[0-9]*; do [ \"$(readlink \"$p/cwd\" 2>/dev/null)\" = \"$1\" ] && cat \"$p/comm\"; done; true", linuxPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]).Count > 0,
            LaunchTimeout);
        return names;
    }

    private string WaitForWindow(Func<string, bool> matches, TimeSpan timeout)
    {
        var window = IntPtr.Zero;
        Assert.True(WaitUntil(() => (window = TopLevelWindows(null).FirstOrDefault(w => matches(WindowTitle(w)))) != IntPtr.Zero, timeout), "No matching window opened");
        _windowsToClose.Add(window);
        return WindowTitle(window);
    }

    private bool WaitForExplorerAt(string path)
    {
        _explorerFoldersToClose.Add(path);
        return WaitUntil(() => ExplorerWindowsAt(path).Count > 0, LaunchTimeout);
    }

    private static List<dynamic> ExplorerWindowsAt(string path)
    {
        var shell = (dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var found = new List<dynamic>();
        foreach (var window in shell.Windows())
        {
            string url = window.LocationURL;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile
                && string.Equals(uri.LocalPath.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                found.Add(window);
            }
        }

        return found;
    }

    private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            Thread.Sleep(250);
        }

        return true;
    }

    /// <summary>Runs a sh script in the distro with the given arguments ($1, ...) and returns its output.</summary>
    private static string Wsl(string script, params string[] arguments) =>
        Run("wsl.exe", ["-d", Distro, "-e", "sh", "-c", script, "sh", .. arguments]);

    private static string Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private static List<IntPtr> TopLevelWindows(string? className)
    {
        var windows = new List<IntPtr>();
        EnumWindows(
            (window, _) =>
            {
                if (IsWindowVisible(window) && (className is null || WindowClass(window) == className))
                {
                    windows.Add(window);
                }

                return true;
            },
            IntPtr.Zero);
        return windows;
    }

    private static string WindowTitle(IntPtr window)
    {
        var buffer = new char[512];
        return new string(buffer, 0, GetWindowTextW(window, buffer, buffer.Length));
    }

    private static string WindowClass(IntPtr window)
    {
        var buffer = new char[256];
        return new string(buffer, 0, GetClassNameW(window, buffer, buffer.Length));
    }

    public void Dispose()
    {
        foreach (var window in _windowsToClose)
        {
            PostMessageW(window, WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        foreach (var path in _explorerFoldersToClose)
        {
            foreach (var window in ExplorerWindowsAt(path))
            {
                window.Quit();
            }
        }

        Wsl("rm -rf \"$1\"", _linuxRoot);
        try
        {
            // Git's objects are read-only, which Windows won't delete
            foreach (var file in new DirectoryInfo(_windowsRoot).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            Directory.Delete(_windowsRoot, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    // DllImport rather than LibraryImport: the generator can't marshal the callback or buffers
    // without unsafe code, and these tests don't need to be trimmed or AOT compiled
#pragma warning disable SYSLIB1054
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr window, [Out] char[] text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, [Out] char[] className, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
#pragma warning restore SYSLIB1054
}
