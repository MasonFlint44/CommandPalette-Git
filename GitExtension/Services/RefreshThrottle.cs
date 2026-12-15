// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;

namespace GitExtension.Services;

/// <summary>
/// Decides whether a page rereads its repositories when Command Palette asks for its items. It
/// asks when the page opens and after every key typed; the latter only rereads after a while.
/// </summary>
internal sealed class RefreshThrottle(TimeProvider? time = null)
{
    private static readonly TimeSpan WhileSearching = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _lastRefresh;
    private int _searchChanged;

    /// <summary>Call when the search text changes: the next request for items is only for that.</summary>
    public void SearchChanged() => Interlocked.Exchange(ref _searchChanged, 1);

    public bool ShouldRefresh()
    {
        if (Interlocked.Exchange(ref _searchChanged, 0) == 1 &&
            _lastRefresh is { } last && _time.GetElapsedTime(last) < WhileSearching)
        {
            return false;
        }

        _lastRefresh = _time.GetTimestamp();
        return true;
    }
}
