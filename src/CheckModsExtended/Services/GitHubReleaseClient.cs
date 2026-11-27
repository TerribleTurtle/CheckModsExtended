using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Polly.Timeout;

namespace CheckModsExtended.Services;

/// <summary>
/// HTTP client for querying release metadata and archive assets from the GitHub Releases API.
/// </summary>
public sealed class GitHubReleaseClient(HttpClient httpClient, ILogger<GitHubReleaseClient> logger)
    : IGitHubReleaseClient
{
    internal sealed record GitHubReleaseResponse(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("assets")] GitHubAsset[]? Assets
    );

    internal sealed record GitHubAsset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl
    );

    /// <inheritdoc />
    public Task<string?> TryGetLatestReleaseAssetUrlAsync(
        string sourceCodeUrl,
        CancellationToken cancellationToken = default
    )
    {
        return TryGetLatestReleaseAssetUrlAsync(sourceCodeUrl, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> TryGetLatestReleaseAssetUrlAsync(
        string sourceCodeUrl,
        string? expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(sourceCodeUrl))
        {
            return null;
        }

        if (
            !Uri.TryCreate(sourceCodeUrl, UriKind.Absolute, out var uri)
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        )
        {
            return null;
        }

        var segments = uri.Segments;
        if (segments.Length < 3)
        {
            return null;
        }

        var owner = Uri.UnescapeDataString(segments[1].Trim('/'));
        var repo = Uri.UnescapeDataString(segments[2].Trim('/'));

        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repo = repo.Substring(0, repo.Length - 4);
        }

        var apiUrl =
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";

        try
        {
            logger.LogDebug("Querying GitHub API for latest release of {Owner}/{Repo}", owner, repo);

            using var response = await httpClient.GetAsync(apiUrl, cancellationToken);

            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                logger.LogWarning("GitHub API rate limit hit when querying {Repo}. Falling back gracefully.", repo);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogDebug("GitHub API returned {StatusCode} for {Repo}", response.StatusCode, repo);
                return null;
            }

            var release = await response.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.GitHubReleaseResponse,
                cancellationToken: cancellationToken
            );
            if (release?.Assets == null)
            {
                return null;
            }

            if (
                !string.IsNullOrWhiteSpace(expectedVersion)
                && !SemVer.AreVersionsEquivalent(release.TagName, expectedVersion)
            )
            {
                logger.LogDebug(
                    "Latest GitHub release tag {TagName} does not match expected version {ExpectedVersion} for {Repo}",
                    release.TagName,
                    expectedVersion,
                    repo
                );
                return null;
            }

            // Find an asset that looks like an archive
            var asset = release.Assets.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name)
                && (
                    a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    || a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                    || a.Name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)
                )
            );

            return asset?.BrowserDownloadUrl;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutRejectedException)
        {
            logger.LogDebug(ex, "Request timed out fetching GitHub release asset for {Repo}", repo);
            return null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogDebug(ex, "Network error fetching GitHub release asset for {Repo}", repo);
            return null;
        }
        catch (System.Text.Json.JsonException ex)
        {
            logger.LogDebug(ex, "Malformed JSON fetching GitHub release asset for {Repo}", repo);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<(string? Version, string? Url)> GetLatestReleaseVersionAsync(
        string owner,
        string repo,
        CancellationToken cancellationToken = default
    )
    {
        var apiUrl =
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";

        try
        {
            logger.LogDebug("Querying GitHub API for latest release of {Owner}/{Repo}", owner, repo);

            using var response = await httpClient.GetAsync(apiUrl, cancellationToken);

            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                logger.LogWarning("GitHub API rate limit hit when querying {Repo}. Falling back gracefully.", repo);
                return (null, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogDebug("GitHub API returned {StatusCode} for {Repo}", response.StatusCode, repo);
                return (null, null);
            }

            var release = await response.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.GitHubReleaseResponse,
                cancellationToken: cancellationToken
            );

            if (release == null)
            {
                return (null, null);
            }

            var version = release.TagName?.TrimStart('v', 'V');
            return (version, release.HtmlUrl);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutRejectedException)
        {
            logger.LogDebug(ex, "Request timed out fetching GitHub release version for {Repo}", repo);
            return (null, null);
        }
        catch (HttpRequestException ex)
        {
            logger.LogDebug(ex, "Network error fetching GitHub release version for {Repo}", repo);
            return (null, null);
        }
        catch (System.Text.Json.JsonException ex)
        {
            logger.LogDebug(ex, "Malformed JSON fetching GitHub release version for {Repo}", repo);
            return (null, null);
        }
    }
}
