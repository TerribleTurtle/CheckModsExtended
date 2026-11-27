using System;

namespace CheckModsExtended.Models;

/// <summary>
/// Represents a cached mod scan result for fast cold starts.
/// </summary>
public sealed record ScanCacheRecord(DateTimeOffset CachedAtUtc, string? SptPath, ScanResponse Response);
