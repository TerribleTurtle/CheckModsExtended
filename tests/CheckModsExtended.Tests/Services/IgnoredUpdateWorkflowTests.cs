using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

/// <summary>
/// Tests for <see cref="IgnoredUpdateWorkflow"/>: the ignore-set rewrite logic (<see cref="IgnoredUpdateWorkflow.BuildNewSet"/>)
/// and the update-page URL building used by the "open update pages" menu action.
/// </summary>
public sealed class IgnoredUpdateWorkflowTests
{
    private sealed class TrackingReporter : IModCheckReporter
    {
        public int ApplicationFooterCallCount { get; private set; }

        public bool IsInteractive
        {
            get { return true; }
        }

        public void ApplicationFooter(string version, string hash, string logFilePath)
        {
            ApplicationFooterCallCount++;
        }

        public EndOfRunChoice PromptEndOfRun(int openableUpdateCount, bool canManageIgnoredUpdates)
        {
            return EndOfRunChoice.Exit;
        }

        public async Task RunForgeQueryProgressAsync(
            int total,
            Func<Action<int>, Task> work,
            string? phase = null,
            string? label = null,
            CancellationToken cancellationToken = default
        )
        {
            await work(_ => { });
        }

        public async Task<T> RunForgeQueryProgressAsync<T>(
            int total,
            Func<Action<int>, Task<T>> work,
            string? phase = null,
            string? label = null,
            CancellationToken cancellationToken = default
        )
        {
            return await work(_ => { });
        }

        public void Banner() { }

        public void Rule() { }

        public void Blank() { }

        public void Heading(string text, string? phase = null) { }

        public void Status(string text) { }

        public void Success(string text) { }

        public void Warning(string text) { }

        public void Error(string text) { }

        public void Exception(Exception ex) { }

        public void ApiError(ApiError error) { }

        public void CouldNotReadModDll(string fileName, string reason) { }

        public void CouldNotReadSptVersion(string reason) { }

        public void PluginsDirectoryNotFound(string path) { }

        public void UsingPath(string path) { }

        public void DirectoryDoesNotExist(string path) { }

        public void ValidatingSptVersion(string version) { }

        public void SptVersionValidated(string version) { }

        public void SptUpdateAvailable(SptVersionResult latest) { }

        public void CheckModsExtendedUpdate(
            CheckModsExtendedUpdateResult result,
            SemanticVersioning.Version? sptVersion = null
        ) { }

        public void NoModsFound() { }

        public void VersionCompatibilityResults(List<Mod> mods, SemanticVersioning.Version sptVersion) { }

        public void LoadingWarnings(List<Mod> modsWithWarnings) { }

        public void ReconciliationResults(ModReconciliationResult result) { }

        public void MisplacedMods(MisplacedModReport report) { }

        public void UnverifiedMods(List<Mod> mods) { }

        public void DependencyResults(DependencyAnalysisResult result) { }

        public void VersionTable(List<Mod> mods) { }

        public bool PromptFetchRemoteIgnores()
        {
            return false;
        }

        public void RemoteIgnoresMerged(int added) { }

        public void RemoteIgnoresUnavailable() { }

        public IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds)
        {
            return [];
        }

        public void UpdatePagesOpened(int opened, int total) { }

        public bool PromptReportIgnores()
        {
            return false;
        }

        public void IgnoreReportOpened(string url, bool browserOpened, bool prefilled) { }

        public void PendingConfirmationsSummary(IReadOnlyList<PendingConfirmation> pendingConfirmations) { }

        public Task<bool> PromptForConfirmationAsync(
            PendingConfirmation confirmation,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(false);
        }

        public bool PromptLoadFromCache(DateTimeOffset cacheTime)
        {
            return false;
        }

        public void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion) { }

        public void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion) { }

        public void IgnoreRemoveNotFound(int apiModId) { }

        public void IgnoreRemoveSuccess(int removedCount, int apiModId) { }

        public void IgnoredUpdatesList(IReadOnlyList<IgnoredUpdate> ignores, ListFilterOptions? options = null) { }

        public void InstalledModsList(
            IReadOnlyList<Mod> serverMods,
            IReadOnlyList<Mod> clientMods,
            ListFilterOptions? options = null
        ) { }
    }

    [Fact]
    public async Task Runasync_does_not_call_application_footer()
    {
        var store = new FakeIgnoredUpdateStore();
        var reporter = new TrackingReporter();
        var browserLauncher = new TestBrowserLauncher();
        var remoteClient = new FakeRemoteIgnoreFileClient();

        var sut = new IgnoredUpdateWorkflow(store, reporter, browserLauncher, remoteClient);
        var choice = await sut.RunAsync([]);

        Assert.Equal(EndOfRunChoice.Exit, choice);
        Assert.Equal(0, reporter.ApplicationFooterCallCount);
    }

    private static IgnoredUpdate Entry(
        int id,
        string local = "1.0.0",
        string latest = "1.0.1",
        IgnoreSource source = IgnoreSource.User
    )
    {
        return new IgnoredUpdate(id, local, latest, Name: $"Mod {id}", Source: source);
    }

    private static Mod MatchedMod(int id, string slug, string? detailUrl)
    {
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = $"com.author.mod{id}",
                FilePath = $"mods/Mod{id}.dll",
                IsServerMod = true,
                LocalName = $"Mod {id}",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };

        mod = mod.WithApiMatch(
            new ModSearchResult(
                Id: id,
                HubId: null,
                Name: $"Mod {id}",
                Slug: slug,
                Teaser: null,
                Thumbnail: null,
                Downloads: 0,
                SourceCodeLinks: null,
                DetailUrl: detailUrl,
                Owner: null,
                Versions: null
            )
        );

        return mod;
    }

    [Fact]
    public void Buildupdatepageurls_prefers_the_api_detail_url()
    {
        var mod = MatchedMod(2471, "cool-mod", "https://sp-mod.com/mod/2471/cool-mod");

        var urls = IgnoredUpdateWorkflow.BuildUpdatePageUrls([mod]);

        Assert.Equal(new[] { "https://sp-mod.com/mod/2471/cool-mod" }, urls);
    }

    [Fact]
    public void Buildupdatepageurls_falls_back_to_a_mod_page_built_from_id_and_slug()
    {
        // No detail URL from the API, but the Forge id and slug are enough to build the page link.
        var mod = MatchedMod(2471, "cool-mod", detailUrl: null);

        var urls = IgnoredUpdateWorkflow.BuildUpdatePageUrls([mod]);

        Assert.Equal(new[] { ForgeUrls.ModPage(2471, "cool-mod") }, urls);
    }

    [Fact]
    public void Buildupdatepageurls_dedups_components_that_share_a_page()
    {
        // Paired server/client components resolve to the same Forge mod page.
        var server = MatchedMod(2471, "cool-mod", "https://sp-mod.com/mod/2471/cool-mod");
        var client = MatchedMod(2471, "cool-mod", "https://sp-mod.com/mod/2471/cool-mod");

        var urls = IgnoredUpdateWorkflow.BuildUpdatePageUrls([server, client]);

        Assert.Single(urls);
    }

    [Fact]
    public void Buildnewset_preserves_entries_for_mods_not_evaluated_this_run()
    {
        var existing = new List<IgnoredUpdate> { Entry(1), Entry(2) };
        var evaluated = new HashSet<int> { 1 }; // only mod 1 was installed/evaluated this run

        var result = IgnoredUpdateWorkflow.BuildNewSet(existing, evaluated, []);

        Assert.Single(result);
        Assert.Equal(2, result[0].ApiModId);
    }

    [Fact]
    public void Buildnewset_drops_evaluated_but_unselected_entries()
    {
        var existing = new List<IgnoredUpdate> { Entry(1) };
        var evaluated = new HashSet<int> { 1 };

        // Mod 1 was evaluated but not re-selected.
        var result = IgnoredUpdateWorkflow.BuildNewSet(existing, evaluated, []);

        Assert.Empty(result);
    }

    [Fact]
    public void Buildnewset_adds_selected_entries()
    {
        var result = IgnoredUpdateWorkflow.BuildNewSet([], new HashSet<int> { 5 }, [Entry(5, latest: "2.0.0")]);

        Assert.Single(result);
        Assert.Equal(5, result[0].ApiModId);
        Assert.Equal("2.0.0", result[0].IgnoredLatestVersion);
    }

    [Fact]
    public void Buildnewset_keeps_reselected_entry_without_duplicating()
    {
        var existing = new List<IgnoredUpdate> { Entry(1) };
        var evaluated = new HashSet<int> { 1 };

        // Mod 1 re-selected: arrives in both existing and selected.
        var result = IgnoredUpdateWorkflow.BuildNewSet(existing, evaluated, [Entry(1)]);

        Assert.Single(result);
        Assert.Equal(1, result[0].ApiModId);
    }

    [Fact]
    public void Selectreportableentries_returns_all_chosen_when_community_is_empty()
    {
        // No community list configured.
        var chosen = new List<IgnoredUpdate> { Entry(1), Entry(2) };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, []);

        Assert.Equal(2, reportable.Count);
    }

    [Fact]
    public void Selectreportableentries_drops_entries_already_in_the_community_list()
    {
        var chosen = new List<IgnoredUpdate> { Entry(1), Entry(2) };
        // The community already has mod 1's exact (id, local, latest) triple.
        var community = new List<IgnoredUpdate> { Entry(1, source: IgnoreSource.Remote) };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, community);

        Assert.Single(reportable);
        Assert.Equal(2, reportable[0].ApiModId);
    }

    [Fact]
    public void Selectreportableentries_returns_empty_when_community_already_has_all_chosen()
    {
        var chosen = new List<IgnoredUpdate> { Entry(1), Entry(2) };
        var community = new List<IgnoredUpdate> { Entry(1), Entry(2) };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, community);

        Assert.Empty(reportable);
    }

    [Fact]
    public void Selectreportableentries_matches_on_the_full_triple_not_just_id()
    {
        // Same mod id but a different latest version.
        var chosen = new List<IgnoredUpdate> { Entry(1, latest: "2.0.0") };
        var community = new List<IgnoredUpdate> { Entry(1, latest: "1.0.1") };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, community);

        Assert.Single(reportable);
        Assert.Equal("2.0.0", reportable[0].IgnoredLatestVersion);
    }

    [Fact]
    public void Selectreportableentries_compares_keys_case_insensitively()
    {
        var chosen = new List<IgnoredUpdate> { Entry(1, local: "1.0.0-RC1", latest: "1.0.1-RC2") };
        var community = new List<IgnoredUpdate> { Entry(1, local: "1.0.0-rc1", latest: "1.0.1-rc2") };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, community);

        Assert.Empty(reportable);
    }

    [Fact]
    public void Selectreportableentries_excludes_entries_matching_community_list_semantically()
    {
        var chosen = new List<IgnoredUpdate> { Entry(1, local: "1.0.0.0", latest: "v1.0.1") };
        var community = new List<IgnoredUpdate> { Entry(1, local: "1.0.0", latest: "1.0.1") };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, community);

        Assert.Empty(reportable);
    }
}
