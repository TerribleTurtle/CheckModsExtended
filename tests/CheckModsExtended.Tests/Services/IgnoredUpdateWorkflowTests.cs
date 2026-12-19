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
        private readonly Queue<EndOfRunChoice> _choices = new();
        public int ApplicationFooterCallCount { get; private set; }
        public int PromptReportIgnoresCallCount { get; private set; }
        public List<(int OpenableCount, bool CanManageIgnores, int InstallableCount)> PromptEndOfRunCalls { get; } = [];
        public Func<IReadOnlyList<Mod>, ISet<int>, IReadOnlyList<Mod>>? OnSelectUpdatesToIgnore { get; set; }
        public bool PromptReportIgnoresResult { get; set; }

        public TrackingReporter(params EndOfRunChoice[] choices)
        {
            foreach (var choice in choices)
            {
                _choices.Enqueue(choice);
            }
        }

        public bool IsInteractive
        {
            get { return true; }
        }

        public void ApplicationFooter(string version, string hash, string logFilePath)
        {
            ApplicationFooterCallCount++;
        }

        public EndOfRunChoice PromptEndOfRun(
            int openableUpdateCount,
            bool canManageIgnoredUpdates,
            int installableUpdateCount = 0
        )
        {
            PromptEndOfRunCalls.Add((openableUpdateCount, canManageIgnoredUpdates, installableUpdateCount));
            return _choices.Count > 0 ? _choices.Dequeue() : EndOfRunChoice.Exit;
        }

        public bool PromptConfirmInstallUpdates(IReadOnlyList<Mod> targets)
        {
            return false;
        }

        public ModBackupEntry? SelectBackupToRestore(IReadOnlyList<ModBackupEntry> backups)
        {
            return null;
        }

        public bool PromptConfirmRollback(ModBackupEntry backup)
        {
            return false;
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
            if (OnSelectUpdatesToIgnore is not null)
            {
                return OnSelectUpdatesToIgnore(candidates, preIgnoredApiModIds);
            }

            return [];
        }

        public void UpdatePagesOpened(int opened, int total) { }

        public bool PromptReportIgnores()
        {
            PromptReportIgnoresCallCount++;
            return PromptReportIgnoresResult;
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

    [Fact]
    public void Selectreportableentries_excludes_remote_source_entries_even_when_community_list_is_empty()
    {
        var chosen = new List<IgnoredUpdate>
        {
            Entry(1, source: IgnoreSource.Remote),
            Entry(2, source: IgnoreSource.User),
        };

        var reportable = IgnoredUpdateWorkflow.SelectReportableEntries(chosen, []);

        var single = Assert.Single(reportable);
        Assert.Equal(2, single.ApiModId);
    }

    [Fact]
    public async Task ManageIgnoredUpdates_preserves_remote_source_and_dismissed_utc_and_skips_report_prompt()
    {
        var originalDismissed = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var store = new FakeIgnoredUpdateStore
        {
            Store =
            [
                new IgnoredUpdate(
                    ApiModId: 100,
                    LocalVersion: "1.0.0",
                    IgnoredLatestVersion: "2.0.0",
                    Name: "Community Ignored",
                    Source: IgnoreSource.Remote,
                    DismissedUtc: originalDismissed
                ),
            ],
        };

        // Local version 1.0.0.0 matches 1.0.0 via SemVer.AreVersionsEquivalent
        var mod = MatchedMod(100, "community-ignored", "https://sp-mod.com/mod/100/community-ignored") with
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.mod100",
                FilePath = "mods/Mod100.dll",
                IsServerMod = true,
                LocalName = "Mod 100",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0.0",
            },
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/mod100.zip",
                UpdateSuppressed = true,
                UpdateSuppressedSource = IgnoreSource.Remote,
            },
        };

        var reporter = new TrackingReporter(EndOfRunChoice.ManageIgnoredUpdates, EndOfRunChoice.Exit)
        {
            PromptReportIgnoresResult = true,
            OnSelectUpdatesToIgnore = (candidates, preIgnored) =>
            {
                Assert.Contains(100, preIgnored);
                return candidates; // Keep pre-checked community entry selected
            },
        };

        var sut = new IgnoredUpdateWorkflow(
            store,
            reporter,
            new TestBrowserLauncher(),
            new FakeRemoteIgnoreFileClient { IsConfigured = false }
        );

        await sut.RunAsync([mod]);

        var saved = Assert.Single(await store.LoadAsync());
        Assert.Equal(IgnoreSource.Remote, saved.Source);
        Assert.Equal(originalDismissed, saved.DismissedUtc);
        Assert.Equal(0, reporter.PromptReportIgnoresCallCount);
    }

    [Fact]
    public async Task RunAsync_recomputes_openable_and_installable_counts_across_ignore_and_unignore_iterations()
    {
        var store = new FakeIgnoredUpdateStore();

        var updatableWithLink = MatchedMod(1, "mod-one", "https://sp-mod.com/mod/1/mod-one") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/mod1.zip",
            },
        };

        var updatableLinkless = MatchedMod(2, "mod-two", "https://sp-mod.com/mod/2/mod-two") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = null,
            },
        };

        var incompatibleInstallable = MatchedMod(3, "mod-three", "https://sp-mod.com/mod/3/mod-three") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "1.5.0",
                LatestVersion = "3.0.0",
                DownloadLink = "https://example.com/mod3-1.5.0.zip",
            },
        };

        var manageCall = 0;
        var reporter = new TrackingReporter(
            EndOfRunChoice.ManageIgnoredUpdates,
            EndOfRunChoice.ManageIgnoredUpdates,
            EndOfRunChoice.Exit
        )
        {
            OnSelectUpdatesToIgnore = (candidates, preIgnored) =>
            {
                manageCall++;
                if (manageCall == 1)
                {
                    Assert.Empty(preIgnored);
                    // Ignore mod 1 (the updatable mod with link)
                    return [candidates[0]];
                }

                // Iteration 2: mod 1 should now be pre-ignored; uncheck everything!
                Assert.Contains(1, preIgnored);
                return [];
            },
        };

        var sut = new IgnoredUpdateWorkflow(
            store,
            reporter,
            new TestBrowserLauncher(),
            new FakeRemoteIgnoreFileClient()
        );

        await sut.RunAsync([updatableWithLink, updatableLinkless, incompatibleInstallable]);

        Assert.Equal(3, reporter.PromptEndOfRunCalls.Count);
        // Iteration 1: openable = mod 1 + mod 2 (2), installable = mod 1 + mod 3 (2)
        Assert.Equal((2, true, 2), reporter.PromptEndOfRunCalls[0]);
        // Iteration 2 (after ignoring mod 1): openable = mod 2 (1), installable = mod 3 (1)
        Assert.Equal((1, true, 1), reporter.PromptEndOfRunCalls[1]);
        // Iteration 3 (after unchecking mod 1): openable = 2, installable = 2
        Assert.Equal((2, true, 2), reporter.PromptEndOfRunCalls[2]);
    }

    [Fact]
    public void Buildupdatepageurls_rejects_unsafe_detail_urls_and_falls_back_to_encoded_forge_mod_page()
    {
        var uncMod = MatchedMod(10, "safe-mod", @"\\attacker\share\payload.exe");
        var fileMod = MatchedMod(11, "file-mod", "file:///C:/Windows/System32/cmd.exe");
        var cleartextHttpMod = MatchedMod(12, "http-mod", "http://evil.example.com/mod/12");
        var freeTextMod = MatchedMod(13, "a/b?c#d mod", "See Discord");
        var loopbackHttpMod = MatchedMod(14, "loop-mod", "http://127.0.0.1:18080/mod/14/loop-mod");

        var urls = IgnoredUpdateWorkflow.BuildUpdatePageUrls([
            uncMod,
            fileMod,
            cleartextHttpMod,
            freeTextMod,
            loopbackHttpMod,
        ]);

        Assert.Equal(
            [
                "https://sp-mod.com/mod/10/safe-mod",
                "https://sp-mod.com/mod/11/file-mod",
                "https://sp-mod.com/mod/12/http-mod",
                "https://sp-mod.com/mod/13/a%2Fb%3Fc%23d%20mod",
                "http://127.0.0.1:18080/mod/14/loop-mod",
            ],
            urls
        );
        Assert.Equal(
            "https://sp-mod.com/mod/download/13/a%2Fb%3Fc%23d%20mod/1.0.0%2Bb1%2Fx",
            ForgeUrls.Download(13, "a/b?c#d mod", "1.0.0+b1/x")
        );
    }

    [Fact]
    public void Browserlauncher_tryopenurl_enforces_https_loopback_or_qualified_existing_directory()
    {
        var tempRoot = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "cme_launcher_dir_" + System.Guid.NewGuid().ToString("N")
            )
        );
        var exeFile = System.IO.Path.Combine(tempRoot, "SPT.Server.exe");
        System.IO.Directory.CreateDirectory(tempRoot);
        System.IO.File.WriteAllBytes(exeFile, [0x4D, 0x5A]);

        try
        {
            var runner = new RecordingProcessRunner();
            var launcher = new BrowserLauncher(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<BrowserLauncher>.Instance,
                runner
            );

            Assert.True(launcher.TryOpenUrl("http://evil.example.com/mod").IsT1);
            Assert.True(launcher.TryOpenUrl("file:///C:/Windows/System32/cmd.exe").IsT1);
            Assert.True(launcher.TryOpenUrl("javascript:alert(1)").IsT1);
            Assert.True(launcher.TryOpenUrl(@"\\evil-server\share\folder").IsT1);
            Assert.True(launcher.TryOpenUrl("See Discord").IsT1);
            Assert.True(launcher.TryOpenUrl(".").IsT1);
            Assert.True(launcher.TryOpenUrl("cmd").IsT1);
            Assert.True(launcher.TryOpenUrl(exeFile).IsT1);
            Assert.Empty(runner.StartedFileNames);

            Assert.True(launcher.TryOpenUrl("https://sp-mod.com/mod/1/cool-mod").IsT0);
            Assert.True(launcher.TryOpenUrl("http://127.0.0.1:37194/").IsT0);
            Assert.True(launcher.TryOpenUrl(tempRoot).IsT0);
            Assert.Equal(
                ["https://sp-mod.com/mod/1/cool-mod", "http://127.0.0.1:37194/", tempRoot],
                runner.StartedFileNames
            );
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, true);
            }
        }
    }

    [Fact]
    public async Task ManageIgnoredUpdates_preserves_remote_non_candidates_and_other_install_user_triples()
    {
        var store = new FakeIgnoredUpdateStore();
        // Existing ignores:
        // 1) Remote ignore for an UpToDate mod (id=10) - NOT in candidates -> must be preserved
        // 2) User ignore for another SPT install version of mod 20 (0.9.0 -> 1.5.0) -> must be preserved
        // 3) User ignore for current install of mod 20 (1.0.0 -> 2.0.0) - presented and unchecked -> must be removed
        // 4) Remote ignore for current install of mod 30 (1.0.0 -> 2.0.0) - presented and unchecked -> must be removed
        await store.SaveAsync([
            Entry(10, local: "1.0.0", latest: "1.1.0", source: IgnoreSource.Remote),
            Entry(20, local: "0.9.0", latest: "1.5.0", source: IgnoreSource.User),
            Entry(20, local: "1.0.0", latest: "2.0.0", source: IgnoreSource.User),
            Entry(30, local: "1.0.0", latest: "2.0.0", source: IgnoreSource.Remote),
        ]);

        var upToDateMod = MatchedMod(10, "uptodate-mod", null) with
        {
            Local = new LocalModIdentity
            {
                Guid = "com.test.mod10",
                FilePath = "mods/Mod10.dll",
                IsServerMod = true,
                LocalName = "Mod 10",
                LocalAuthor = "Author",
                LocalVersion = "1.1.0",
            },
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "1.1.0" },
        };
        var candidateUserMod = MatchedMod(20, "user-mod", null) with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable, LatestVersion = "2.0.0" },
        };
        var candidateRemoteMod = MatchedMod(30, "remote-mod", null) with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable, LatestVersion = "2.0.0" },
        };

        var reporter = new TrackingReporter(EndOfRunChoice.ManageIgnoredUpdates, EndOfRunChoice.Exit)
        {
            // Uncheck both presented candidates (20 and 30)
            OnSelectUpdatesToIgnore = (_, _) => [],
        };

        var workflow = new IgnoredUpdateWorkflow(
            store,
            reporter,
            new TestBrowserLauncher(),
            new FakeRemoteIgnoreFileClient()
        );

        await workflow.RunAsync([upToDateMod, candidateUserMod, candidateRemoteMod], CancellationToken.None);

        var remaining = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, e => e.ApiModId == 10 && e.Source == IgnoreSource.Remote);
        Assert.Contains(
            remaining,
            e => e.ApiModId == 20 && e.LocalVersion == "0.9.0" && e.IgnoredLatestVersion == "1.5.0"
        );
        Assert.DoesNotContain(remaining, e => e.ApiModId == 20 && e.LocalVersion == "1.0.0");
        Assert.DoesNotContain(remaining, e => e.ApiModId == 30);
    }

    private sealed class RecordingProcessRunner : IProcessRunner
    {
        public List<string> StartedFileNames { get; } = [];

        public System.Diagnostics.Process? Start(System.Diagnostics.ProcessStartInfo startInfo)
        {
            StartedFileNames.Add(startInfo.FileName);
            return null;
        }
    }
}
