using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using OneOf;
using OneOf.Types;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Xunit;

namespace CheckModsExtended.Tests.E2E;

[Collection("Sequential")]
public sealed class GuiFrontendEndToEndTests
{
    private sealed class E2EFakeModInstallerService : IModInstallerService
    {
        public Task<ModInstallResult> InstallModUpdateAsync(
            Mod mod,
            string sptPath,
            ModInstallOptions options,
            CancellationToken cancellationToken = default
        )
        {
            var plannedActions = new List<PlannedFileAction>
            {
                new(
                    "user/mods/FakeMod/package.json",
                    Path.Combine(sptPath, "user", "mods", "FakeMod", "package.json"),
                    IsServerComponent: true,
                    IsConfigFile: false,
                    WillWriteDotNew: false
                ),
                new(
                    "user/mods/FakeMod/config.json",
                    Path.Combine(sptPath, "user", "mods", "FakeMod", "config.json"),
                    IsServerComponent: true,
                    IsConfigFile: true,
                    WillWriteDotNew: true
                ),
            };

            var configNotices = new List<ConfigDiffNotice>
            {
                new(
                    "user/mods/FakeMod/config.json",
                    Path.Combine(sptPath, "user", "mods", "FakeMod", "config.json.new"),
                    new List<string> { "enableNewLootTable" }
                ),
            };

            var result = new ModInstallResult(
                mod.DisplayName,
                mod.Api.ApiModId ?? 1,
                mod.Local.LocalVersion,
                mod.Update.LatestVersion ?? "1.0.1",
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: null,
                BackupPath: options.DryRun ? null : Path.Combine(sptPath, "backups", "FakeMod-1.0.0.zip"),
                ConfigNotices: configNotices,
                PlannedActions: plannedActions,
                TargetDirectoriesToClean: new List<string> { Path.Combine(sptPath, "user", "mods", "FakeMod") }
            );

            return Task.FromResult(result);
        }
    }

    private sealed class E2EFakeModBackupService : IModBackupService
    {
        private readonly List<ModBackupEntry> _backups =
        [
            new ModBackupEntry(
                @"C:\Backups\FakeMod-1.0.0.zip",
                1,
                "FakeMod",
                "1.0.0",
                DateTimeOffset.UtcNow.AddMinutes(-10),
                new List<string> { "user/mods/FakeMod/package.json", "user/mods/FakeMod/config.json" }
            ),
        ];

        public Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePaths,
            CancellationToken cancellationToken = default
        )
        {
            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmssfff");
            var entry = new ModBackupEntry(
                $@"C:\Backups\{timestamp}-{mod.DisplayName}-{mod.Local.LocalVersion}.zip",
                mod.Api.ApiModId,
                mod.DisplayName,
                mod.Local.LocalVersion,
                DateTimeOffset.UtcNow,
                relativePaths
            );
            _backups.Add(entry);
            return Task.FromResult<OneOf<ModBackupEntry, BackupRestoreError>>(entry);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName = null,
            CancellationToken cancellationToken = default
        )
        {
            return GetBackupsAsync(modIdOrName, null, cancellationToken);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName,
            string? sptPath,
            CancellationToken cancellationToken = default
        )
        {
            IEnumerable<ModBackupEntry> query = _backups;
            if (!string.IsNullOrWhiteSpace(sptPath))
            {
                query = query.Where(b =>
                    string.IsNullOrWhiteSpace(b.SptPath)
                    || CheckModsExtended.Services.Utils.ModPathUtils.ArePathsEquivalent(b.SptPath, sptPath)
                );
            }

            if (string.IsNullOrWhiteSpace(modIdOrName))
            {
                return Task.FromResult<IReadOnlyList<ModBackupEntry>>(query.ToList());
            }

            var filtered = query
                .Where(b =>
                    string.Equals(b.ModName, modIdOrName, StringComparison.OrdinalIgnoreCase)
                    || (b.ApiModId.HasValue && b.ApiModId.Value.ToString() == modIdOrName)
                )
                .ToList();
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>(filtered);
        }

        public Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<OneOf<Success, BackupRestoreError>>(new Success());
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return CheckModsExtended.Services.ModBackupService.CollectModRelativePathsCore(
                mod,
                sptPath,
                new CheckModsExtended.Utils.FileSystem()
            );
        }
    }

    private sealed class E2EFakeDiagnosticService : IDiagnosticService
    {
        public Task<string?> ExportLogsAsync(
            string? destinationPath = null,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<string?>(@"C:\Temp\CheckMods-Diagnostics.zip");
        }
    }

    private sealed class E2EFakeMaintenanceService : IMaintenanceService
    {
        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }
    }

    private static async Task ClickToolsMenuItemAsync(IPage page, string label)
    {
        var toolsBtn = page.Locator(".tools-menu-btn");
        await toolsBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await toolsBtn.ClickAsync();
        var menu = page.Locator("#tools-menu-dropdown");
        await menu.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        var item = menu.Locator("button[role='menuitem']", new LocatorLocatorOptions { HasText = label });
        await item.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await item.ClickAsync();
    }

    [Fact]
    public async Task WebManager_frontend_displays_mods_and_executes_inspector_updater_backup_and_export_workflows()
    {
        // Skip in CI since Playwright is causing flaky timeouts on shared runners
        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            return;
        }

        // Playwright requires browsers to be installed. We will skip the test if they aren't,
        // or just let it fail so CI catches it if they are missing.
        // Usually `playwright install` must be run.

        // Arrange
        var server = WireMockServer.Start(
            new WireMock.Settings.WireMockServerSettings { Urls = new[] { "http://127.0.0.1:0" } }
        );
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var sptRoot = Path.Combine(tempDir, "SPT");

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");
            Directory.CreateDirectory(tempDir);

            Directory.CreateDirectory(sptRoot);
            // 1. Mock the Scanner Directory
            var fakeModDir = Path.Combine(sptRoot, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);

            var packageJsonPath = Path.Combine(fakeModDir, "package.json");
            File.WriteAllText(
                packageJsonPath,
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );

            // Mock the SPT core DLL so the file exists
            var coreDllPath = Path.Combine(sptRoot, "SPTarkov.Server.Core.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(coreDllPath)!);
            File.WriteAllText(coreDllPath, "dummy");

            // Mock the SPT version using the test override file
            var testVersionFile = Path.Combine(sptRoot, ".spt_version_test");
            File.WriteAllText(testVersionFile, "3.8.0");

            // 2. Mock Forge API Endpoints
            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            $$"""
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "3.8.0",
                                  "version_major": 3,
                                  "version_minor": 8,
                                  "version_patch": 0,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "name": "FakeMod",
                                  "slug": "fakemod",
                                  "downloads": 0,
                                  "owner": {
                                    "id": 1,
                                    "name": "FakeAuthor"
                                  },
                                  "versions": [
                                    {
                                      "id": 1,
                                      "mod_id": 1,
                                      "version": "1.0.0",
                                      "spt_versions": ["3.8.0"]
                                    }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": {
                                "updates": [
                                  {
                                    "current_version": {
                                      "mod_id": 1,
                                      "version": "1.0.0"
                                    },
                                    "recommended_version": {
                                      "mod_id": 1,
                                      "version": "1.0.1",
                                      "link": "https://sp-mod.com/mod/download/1/fakemod/1.0.1"
                                    }
                                  }
                                ]
                              }
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": []
                            }
                            """
                        )
                );

            // 3. Start Web Manager
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var webArgs = new[] { sptRoot };

            var fakeCacheService = new FakeScanCacheService();
            await fakeCacheService.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    null,
                    new ScanResponse(
                        new List<ModDto>
                        {
                            new ModDto(
                                1,
                                "FakeMod",
                                "FakeMod",
                                "FakeAuthor",
                                "1.0.0",
                                "1.0.0",
                                "ok",
                                false,
                                null,
                                null
                            ),
                        },
                        null,
                        "3.8.0"
                    )
                )
            );

            var runTask = WebManagerHost.RunAsync(
                webArgs,
                cts.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcher);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(fakeCacheService);
                    services.AddSingleton<IModInstallerService>(new E2EFakeModInstallerService());
                    services.AddSingleton<IModBackupService>(new E2EFakeModBackupService());
                    services.AddSingleton<IDiagnosticService>(new E2EFakeDiagnosticService());
                    services.AddSingleton<IMaintenanceService>(new E2EFakeMaintenanceService());
                }
            );

            // 4. Wait for the URL
            var urlTask = launcher.WaitForUrlAsync();
            if (await Task.WhenAny(runTask, urlTask) == runTask)
            {
                await runTask; // Throw underlying exception if it crashed
                throw new Exception("WebManagerHost exited prematurely before URL was broadcast.");
            }
            var url = await urlTask;

            try
            {
                // 5. Run Playwright
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );

                var page = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );
                var externalRequests = new List<string>();
                var pageErrors = new List<string>();
                page.Request += (_, req) =>
                {
                    if (
                        Uri.TryCreate(req.Url, UriKind.Absolute, out var reqUri)
                        && (reqUri.Scheme == "http" || reqUri.Scheme == "https")
                        && !reqUri.IsLoopback
                    )
                    {
                        externalRequests.Add(req.Url);
                    }
                };
                page.PageError += (_, err) => pageErrors.Add(err);
                page.Console += (_, msg) =>
                {
                    Console.WriteLine($"BROWSER: {msg.Text}");
                    if (msg.Type == "error")
                    {
                        pageErrors.Add(msg.Text);
                    }
                };
                await page.GotoAsync(url);

                // Verify zero external CDN/Font requests (100% offline asset bundle)
                Assert.Empty(externalRequests);

                // Assert title
                var title = await page.TitleAsync();
                Assert.Contains("CheckModsExtended // MANAGER", title);

                // Wait for the CACHED badge
                var cacheIndicator = page.Locator("#cache-indicator");
                await cacheIndicator.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var cacheText = await cacheIndicator.InnerTextAsync();
                Assert.Contains("UPDATED", cacheText);

                // Dismiss the community list setup modal if it appears
                var skipButton = page.Locator("button", new PageLocatorOptions { HasText = "No, skip" });
                try
                {
                    await skipButton.WaitForAsync(
                        new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 2000 }
                    );
                    await skipButton.ClickAsync();
                }
                catch (TimeoutException) { }

                // Verify decluttered 3-action command bar + Tools menu trigger are visible with valid dimensions
                foreach (var headerLabel in new[] { "Rescan", "Preview Safe Updates", "Tools" })
                {
                    var hdrBtn = page.Locator(
                        ".header-controls > button, .header-controls > .tools-menu-container > button",
                        new PageLocatorOptions { HasText = headerLabel }
                    );
                    await hdrBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                    var box = await hdrBtn.BoundingBoxAsync();
                    Assert.NotNull(box);
                    Assert.True(
                        box.Width > 20 && box.Height > 16,
                        $"Header button '{headerLabel}' has invalid dimensions."
                    );
                }

                // Verify Tools menu opens and exposes all secondary utilities with valid dimensions, then closes on Escape
                var toolsMenuBtn = page.Locator(".tools-menu-btn");
                await toolsMenuBtn.ClickAsync();
                var toolsDropdown = page.Locator("#tools-menu-dropdown");
                await toolsDropdown.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                foreach (
                    var toolLabel in new[]
                    {
                        "Local Scan",
                        "Backups",
                        "Ignored",
                        "Discord Summary",
                        "Diagnostics",
                        "Settings & Shortcuts",
                    }
                )
                {
                    var menuItem = toolsDropdown.Locator(
                        "button[role='menuitem']",
                        new LocatorLocatorOptions { HasText = toolLabel }
                    );
                    await menuItem.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                    var box = await menuItem.BoundingBoxAsync();
                    Assert.NotNull(box);
                    Assert.True(
                        box.Width > 20 && box.Height > 16,
                        $"Tools menu item '{toolLabel}' has invalid dimensions."
                    );
                }
                await page.Keyboard.PressAsync("Escape");
                await toolsDropdown.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });

                // Verify SPT Path Switcher popover opens, renders Browse button and saved folders list, and closes cleanly
                var pathSwitcherBtn = page.Locator(".path-switcher-btn");
                await pathSwitcherBtn.ClickAsync();
                var pathPopover = page.Locator(".path-switcher-popover");
                await pathPopover.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var browseFolderBtn = pathPopover.Locator("button", new LocatorLocatorOptions { HasText = "Browse" });
                await browseFolderBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var savedPathsList = pathPopover.Locator(".saved-paths-list");
                await savedPathsList.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var activeSavedRow = pathPopover.Locator(
                    ".saved-path-item.active[role='option']",
                    new LocatorLocatorOptions { HasText = "SPT" }
                );
                await activeSavedRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.Equal(0, await pathPopover.Locator(".folder-browser-panel").CountAsync());

                await pathSwitcherBtn.ClickAsync();
                await pathPopover.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });

                // Verify Theme Toggle switches data-theme cleanly from OS prefers-color-scheme fallback
                var themeToggle = page.Locator(".theme-toggle");
                var initialTheme = await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme");
                Assert.True(
                    initialTheme == "dark" || initialTheme == "light",
                    $"Expected initial data-theme to be 'dark' or 'light', got '{initialTheme}'."
                );
                var toggledTheme = initialTheme == "dark" ? "light" : "dark";
                await themeToggle.ClickAsync();
                Assert.Equal(
                    toggledTheme,
                    await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme")
                );
                await themeToggle.ClickAsync();
                Assert.Equal(
                    initialTheme,
                    await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme")
                );

                // Verify Offline Local Scan (list command parity via Tools menu)
                await ClickToolsMenuItemAsync(page, "Local Scan");
                var toastContainer = page.Locator("#toast-container");
                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Local offline scan complete." })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Now click the full Forge scan button
                var scanButton = page.Locator(
                    ".header-controls > button",
                    new PageLocatorOptions { HasText = "Rescan" }
                );
                await scanButton.ClickAsync();

                // Wait for the toast to indicate the manual scan finished
                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Scan complete." })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify proportional Loadout Health Strip is visible once mods are loaded
                var healthStrip = page.Locator("section.health-strip");
                await healthStrip.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Wait for the table to populate with the FakeMod
                var modRow = page.Locator("tr", new PageLocatorOptions { HasText = "FakeMod" }).First;
                await modRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Wait for version 1.0.1 (from the mocked API) and PATCH SemVer diff badge to appear
                var versionCell = page.Locator("text='v1.0.1'").First;
                await versionCell.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var patchBadge = modRow.Locator(".semver-badge", new LocatorLocatorOptions { HasText = "PATCH" });
                await patchBadge.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify Update Action button (⚡) is not clipped inside td.col-actions
                var actionsCellBox = await modRow.Locator("td.col-actions").BoundingBoxAsync();
                var updateActionBtnBox = await modRow.Locator("button.btn-action-update").BoundingBoxAsync();
                Assert.NotNull(actionsCellBox);
                Assert.NotNull(updateActionBtnBox);
                Assert.True(
                    updateActionBtnBox.X >= actionsCellBox.X,
                    "Update this mod button must not be clipped on the left edge of the actions column."
                );

                // Verify clicking Local Scan after a Forge scan reconciles disk mods WITHOUT wiping cached Forge status/version
                await ClickToolsMenuItemAsync(page, "Local Scan");
                await versionCell.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await patchBadge.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify Faceted Filter Bar chips (all 8 chips visible and usable)
                foreach (
                    var chipText in new[]
                    {
                        "All",
                        "Updates Ready",
                        "Blocked",
                        "Incompatible",
                        "Needs Confirmation",
                        "Up to Date",
                        "Unknown",
                        "Ignored",
                    }
                )
                {
                    var chip = page.Locator(".filter-chips .chip", new PageLocatorOptions { HasText = chipText }).First;
                    await chip.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                }

                // Filter to Blocked -> empty state appears -> Clear Filters restores FakeMod
                await page.Locator(".filter-chips .chip", new PageLocatorOptions { HasText = "Blocked" }).ClickAsync();
                var clearFiltersBtn = page.Locator("button", new PageLocatorOptions { HasText = "Clear Filters" });
                await clearFiltersBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await clearFiltersBtn.ClickAsync();
                await modRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Scope toggles: Client hides Server mod FakeMod; Server shows FakeMod; All shows FakeMod
                await page.Locator(".mod-filter-bar .btn-scope-toggle", new PageLocatorOptions { HasText = "Client" })
                    .ClickAsync();
                await clearFiltersBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await page.Locator(".mod-filter-bar .btn-scope-toggle", new PageLocatorOptions { HasText = "Server" })
                    .ClickAsync();
                await modRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await page.Locator(".mod-filter-bar .btn-scope-toggle", new PageLocatorOptions { HasText = "All" })
                    .ClickAsync();

                // '/' keyboard shortcut focuses search input
                await page.Keyboard.PressAsync("/");
                var searchFocused = await page.EvaluateAsync<bool>(
                    "() => document.activeElement && document.activeElement.classList.contains('search-input')"
                );
                Assert.True(searchFocused);
                await page.Locator(".search-input").BlurAsync();

                // Batch selection checkbox & Contextual Batch Action Bar
                var rowCheckbox = modRow.Locator("input.action-select");
                await rowCheckbox.ClickAsync();
                var batchBar = page.Locator(".batch-action-bar");
                await batchBar.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var deselectBtn = batchBar.Locator("button", new LocatorLocatorOptions { HasText = "Deselect All" });
                await deselectBtn.ClickAsync();
                await batchBar.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });

                // 6. Click row to open Split-View Docked Inspector Pane and verify non-overlapping layout
                await modRow.ClickAsync();
                var inspectorDock = page.Locator("aside.inspector-dock");
                await inspectorDock.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var mainBox = await page.Locator(".workspace-main").BoundingBoxAsync();
                var dockBox = await inspectorDock.BoundingBoxAsync();
                Assert.NotNull(mainBox);
                Assert.NotNull(dockBox);
                Assert.True(mainBox.Width > 500, "Main table pane should retain wide usable area.");
                Assert.True(dockBox.Width >= 350, "Inspector dock should have usable width.");
                Assert.True(
                    mainBox.X + mainBox.Width <= dockBox.X + 2,
                    "Split-view table and inspector must sit side-by-side without overlapping."
                );

                // Verify Forge ID and GUID metadata rows in Overview Tab
                await inspectorDock
                    .Locator("text='Forge ID'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await inspectorDock
                    .Locator("text='#1'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await inspectorDock
                    .Locator("text='GUID'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify Dependencies Tab renders cleanly
                var depsTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Dependencies" }
                );
                await depsTab.ClickAsync();
                await inspectorDock
                    .Locator("text='New Update Dependencies'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Switch back to Overview Tab
                var overviewTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Overview" }
                );
                await overviewTab.ClickAsync();

                // 7. Dry-Run Update Preview in Inspector Updater Tab
                var dryRunButton = inspectorDock
                    .Locator("button:visible", new LocatorLocatorOptions { HasText = "Dry Run Preview" })
                    .First;
                await dryRunButton.ClickAsync();

                var plannedActionsTable = inspectorDock.Locator(".planned-actions-table");
                await plannedActionsTable.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                var configNoticeCard = inspectorDock
                    .Locator(".config-diff-card")
                    .Filter(new LocatorFilterOptions { HasText = "enableNewLootTable" });
                await configNoticeCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // 8. Execute Update Installation from Inspector
                var installButton = inspectorDock
                    .Locator("button:visible", new LocatorLocatorOptions { HasText = "Install Update" })
                    .First;
                await installButton.ClickAsync();

                var installSuccessBanner = inspectorDock.Locator("text='✓ Installation Succeeded'");
                await installSuccessBanner.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );

                // 9. Switch to Backups Tab, Create Manual Backup, and Execute Rollback
                var backupsTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Backups" }
                );
                await backupsTab.ClickAsync();

                var createBackupButton = inspectorDock
                    .Locator("button", new LocatorLocatorOptions { HasText = "Create Backup" })
                    .First;
                await createBackupButton.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                await createBackupButton.ClickAsync();

                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Backup created for FakeMod" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var rollbackButton = inspectorDock
                    .Locator("button", new LocatorLocatorOptions { HasText = "Rollback" })
                    .First;
                await rollbackButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await rollbackButton.ClickAsync();

                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Restored FakeMod" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // 10. Global Preview Safe Updates Modal
                var updateSafeBtn = page.Locator(
                    ".header-controls > button",
                    new PageLocatorOptions { HasText = "Preview Safe Updates" }
                );
                await updateSafeBtn.ClickAsync();
                var updateModalHeading = page.Locator("h2", new PageLocatorOptions { HasText = "Planned Mod Updates" });
                await updateModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                await page.Locator(".modal-overlay:not(.hidden) .planned-actions-table")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await page.Keyboard.PressAsync("Escape");
                await updateModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }
                );

                // 11. Global Backups Modal (via Tools menu)
                await ClickToolsMenuItemAsync(page, "Backups");
                var backupsModalHeading = page.Locator(
                    "h2",
                    new PageLocatorOptions { HasText = "Mod Backups Archive" }
                );
                await backupsModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );

                var backupAllBtn = page.Locator(
                    ".modal-overlay:not(.hidden) button",
                    new PageLocatorOptions { HasText = "Backup All Mods" }
                ).First;
                await backupAllBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await backupAllBtn.ClickAsync();

                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Created backups for" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                await page.Keyboard.PressAsync("Escape");
                await backupsModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }
                );

                // 12. Ignore Mod -> Global Ignored Modal (via Tools menu) -> Filter by Source -> Unignore Mod
                await overviewTab.ClickAsync();
                var ignoreBtn = inspectorDock.Locator(
                    "button:visible",
                    new LocatorLocatorOptions { HasText = "Ignore" }
                );
                await ignoreBtn.ClickAsync();
                await ClickToolsMenuItemAsync(page, "Ignored");
                var ignoreModalHeading = page.Locator(
                    "h2",
                    new PageLocatorOptions { HasText = "Manage Ignored Updates" }
                );
                await ignoreModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                var userSourceBtn = page.Locator(
                    "[aria-label='Filter Ignored Updates by Source'] button",
                    new PageLocatorOptions { HasText = "User" }
                );
                await userSourceBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await userSourceBtn.ClickAsync();
                var removeIgnoreBtn = page.Locator(
                    "button:visible",
                    new PageLocatorOptions { HasText = "Remove" }
                ).First;
                await removeIgnoreBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await removeIgnoreBtn.ClickAsync();
                await page.Keyboard.PressAsync("Escape");
                await ignoreModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }
                );

                // 13. Verify Discord Support & Export Modal (C3: renders markdown only without auto-copying)
                await ClickToolsMenuItemAsync(page, "Discord Summary");

                var discordTextarea = page.Locator("textarea[readonly]");
                await discordTextarea.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var markdownValue = await discordTextarea.InputValueAsync();
                Assert.Contains("CheckModsExtended Support Summary", markdownValue);
                Assert.Contains("FakeMod", markdownValue);
                Assert.Equal(
                    0,
                    await toastContainer
                        .Locator(".toast", new LocatorLocatorOptions { HasText = "Discord support summary copied" })
                        .CountAsync()
                );

                foreach (
                    var exportBtnLabel in new[]
                    {
                        "Copy Mod List",
                        "Copy Markdown Table",
                        "Copy JSON",
                        "Copy to Clipboard",
                    }
                )
                {
                    var expBtn = page.Locator("button:visible", new PageLocatorOptions { HasText = exportBtnLabel });
                    await expBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                }
                await page.Keyboard.PressAsync("Escape");

                // 14. Verify Diagnostics confirmation modal (C3: output path empty by default, never pre-filled with sptPath)
                await ClickToolsMenuItemAsync(page, "Diagnostics");
                var diagModalHeading = page.Locator(
                    "h2",
                    new PageLocatorOptions { HasText = "Export Diagnostics Bundle" }
                );
                await diagModalHeading.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var diagPathInput = page.Locator("#diag-output-path");
                await diagPathInput.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.Equal(string.Empty, await diagPathInput.InputValueAsync());
                var exportToFolderBtn = page.Locator(
                    "button:visible",
                    new PageLocatorOptions { HasText = "Export to Folder" }
                );
                await exportToFolderBtn.ClickAsync();
                await page.Locator("text='✓ Diagnostic Bundle Saved'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "CheckMods-Diagnostics.zip" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await page.Keyboard.PressAsync("Escape");
                await diagModalHeading.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });

                // 15. Verify Settings & Shortcuts Modal & Clear Cache / Reset State button
                await ClickToolsMenuItemAsync(page, "Settings & Shortcuts");
                var settingsHeading = page.Locator("h2", new PageLocatorOptions { HasText = "Application Settings" });
                await settingsHeading.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var clearCacheBtn = page.Locator(
                    "button:visible",
                    new PageLocatorOptions { HasText = "Clear Cache & Reset State" }
                );
                await clearCacheBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await clearCacheBtn.ClickAsync();
                await toastContainer
                    .Filter(new LocatorFilterOptions { HasText = "Application cache and state cleared." })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await page.Keyboard.PressAsync("Escape");

                // Assert zero uncaught JS/console errors across the entire UI walkthrough
                Assert.Empty(pageErrors);

                // Cleanup
                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                // Browser not installed. Skip test (e.g. on ARM64 CI).
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }

            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (TaskCanceledException) { }
            catch (OperationCanceledException) { }
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);

            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    [Fact]
    public async Task WebManager_hardcore_ui_regressions_path_switch_inspector_filter_title_and_keyboard()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_ui_hardcore_" + Guid.NewGuid().ToString("N"));
        var sptRootA = Path.Combine(tempDir, "SPT_Alpha");
        var sptRootB = Path.Combine(tempDir, "SPT_Beta");

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);
        Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");

        try
        {
            // Setup SPT_Alpha with AlphaMod + a misplaced server mod in BepInEx/plugins
            var alphaModDir = Path.Combine(sptRootA, "user", "mods", "AlphaMod");
            Directory.CreateDirectory(alphaModDir);
            await File.WriteAllTextAsync(
                Path.Combine(alphaModDir, "package.json"),
                """
                {
                  "name": "AlphaMod",
                  "version": "1.0.0",
                  "author": "AlphaAuthor"
                }
                """
            );
            await File.WriteAllTextAsync(Path.Combine(sptRootA, "SPT.Server.exe"), "dummy");
            await File.WriteAllTextAsync(Path.Combine(sptRootA, ".spt_version_test"), "3.8.0");

            // Setup SPT_Beta with BetaMod
            var betaModDir = Path.Combine(sptRootB, "user", "mods", "BetaMod");
            Directory.CreateDirectory(betaModDir);
            await File.WriteAllTextAsync(
                Path.Combine(betaModDir, "package.json"),
                """
                {
                  "name": "BetaMod",
                  "version": "2.0.0",
                  "author": "BetaAuthor"
                }
                """
            );
            await File.WriteAllTextAsync(Path.Combine(sptRootB, "SPT.Server.exe"), "dummy");
            await File.WriteAllTextAsync(Path.Combine(sptRootB, ".spt_version_test"), "3.8.0");

            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "3.8.0",
                                  "version_major": 3,
                                  "version_minor": 8,
                                  "version_patch": 0,
                                  "version_labels": "",
                                  "mod_count": 2
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 10,
                                  "name": "AlphaMod",
                                  "slug": "alphamod",
                                  "downloads": 50,
                                  "owner": { "id": 1, "name": "AlphaAuthor" },
                                  "versions": [
                                    { "id": 100, "mod_id": 10, "version": "1.0.0", "spt_versions": ["3.8.0"] },
                                    { "id": 101, "mod_id": 10, "version": "1.1.0", "spt_versions": ["3.8.0"], "link": "https://forge.sp-tarkov.com/dl/alpha.zip" }
                                  ]
                                },
                                {
                                  "id": 20,
                                  "name": "BetaMod",
                                  "slug": "betamod",
                                  "downloads": 50,
                                  "owner": { "id": 2, "name": "BetaAuthor" },
                                  "versions": [
                                    { "id": 200, "mod_id": 20, "version": "2.0.0", "spt_versions": ["3.8.0"] }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": {
                                "updates": [
                                  {
                                    "current_version": { "mod_id": 10, "version": "1.0.0" },
                                    "recommended_version": { "mod_id": 10, "version": "1.1.0", "link": "https://forge.sp-tarkov.com/dl/alpha.zip" }
                                  }
                                ]
                              }
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": []}"""));

            var fakeInstaller = new E2EFakeModInstallerService();
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [sptRootA],
                cts.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcher);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IModInstallerService>(fakeInstaller);
                }
            );

            var url = await launcher.WaitForUrlAsync();

            try
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );
                var page = await browser.NewPageAsync();
                await page.SetViewportSizeAsync(1280, 900);

                var pageErrors = new List<string>();
                page.PageError += (_, msg) => pageErrors.Add(msg);

                await page.GotoAsync(url);

                // 1. Wait for AlphaMod and verify reactive document.title updates with outdated count
                var alphaRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "AlphaMod" }
                );
                await alphaRow.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 }
                );
                var docTitle = await page.TitleAsync();
                Assert.Equal("(1 outdated) CheckModsExtended", docTitle);

                // 2. Non-destructive invalid path switch + Escape closes popover
                var pathSwitcherBtn = page.Locator(".path-switcher-btn");
                await pathSwitcherBtn.ClickAsync();
                var popover = page.Locator(".path-switcher-popover");
                await popover.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var pathInput = popover.Locator("input[aria-label='SPT installation folder path']");
                await pathInput.FillAsync(Path.Combine(tempDir, "DoesNotExist"));
                await popover.Locator("button", new LocatorLocatorOptions { HasText = "Add" }).ClickAsync();

                await page.Locator("#toast-container .toast")
                    .Filter(new LocatorFilterOptions { HasText = "Failed to switch SPT path" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                // AlphaMod must remain intact on screen (not wiped!)
                Assert.True(await alphaRow.IsVisibleAsync());
                // Escape closes path switcher popover
                await page.Keyboard.PressAsync("Escape");
                await popover.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });

                // 3. Inspector component filter stays inline and does NOT open global update modal
                var inspectorDock = page.Locator("aside.inspector-dock");
                await inspectorDock.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await inspectorDock
                    .Locator(".inspector-overview")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                await page.Keyboard.PressAsync("j");
                await inspectorDock
                    .Locator(".inspector-header")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify Mod Name column does not collapse when docked inspector is open at 1280px
                var modNameBox = await page.Locator("th.col-name").BoundingBoxAsync();
                Assert.NotNull(modNameBox);
                Assert.True(
                    modNameBox.Width >= 150,
                    $"Expected Mod Name column width >= 150px with docked inspector open, got {modNameBox.Width}px"
                );

                await inspectorDock
                    .Locator("button:visible", new LocatorLocatorOptions { HasText = "Dry Run Preview" })
                    .First.ClickAsync();
                await inspectorDock
                    .Locator(".planned-actions-table")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var planResponse = await page.RunAndWaitForResponseAsync(
                    async () =>
                    {
                        await inspectorDock.Locator("#inspector-component-filter").SelectOptionAsync("server");
                    },
                    res =>
                        res.Url.Contains("/api/updates/plan", StringComparison.OrdinalIgnoreCase) && res.Status == 200
                );
                Assert.Contains(
                    "\"componentFilter\":\"server\"",
                    planResponse.Request.PostData ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase
                );
                var globalUpdateModalHeading = page.Locator(
                    "h2",
                    new PageLocatorOptions { HasText = "Planned Mod Updates" }
                );
                Assert.False(await globalUpdateModalHeading.IsVisibleAsync());

                // 4. Scope header 3rd sort ('paired') uses aria-sort="other"
                var scopeHeader = page.Locator("th.col-scope");
                await scopeHeader.ClickAsync(); // asc
                Assert.Equal("ascending", await scopeHeader.GetAttributeAsync("aria-sort"));
                await scopeHeader.ClickAsync(); // desc
                Assert.Equal("descending", await scopeHeader.GetAttributeAsync("aria-sort"));
                await scopeHeader.ClickAsync(); // paired
                Assert.Equal("other", await scopeHeader.GetAttributeAsync("aria-sort"));

                // 5. Switch to valid second SPT installation (SPT_Beta) and verify table switches cleanly
                await pathSwitcherBtn.ClickAsync();
                await pathInput.FillAsync(sptRootB);
                await popover.Locator("button", new LocatorLocatorOptions { HasText = "Add" }).ClickAsync();

                var betaRow = page.Locator("table.mod-table tbody tr", new PageLocatorOptions { HasText = "BetaMod" });
                await betaRow.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15000 }
                );
                Assert.False(await alphaRow.IsVisibleAsync());
                // At 1280px desktop, inspector dock stays persistently mounted showing Installation Overview while selectedMod is cleared
                Assert.True(await inspectorDock.IsVisibleAsync());
                Assert.True(await inspectorDock.Locator(".inspector-overview").IsVisibleAsync());
                Assert.False(await inspectorDock.Locator(".inspector-header").IsVisibleAsync());

                // 6. Responsive <1200px viewport check (drawer hides when unselected; zero errors & readable Mod Name column)
                await page.SetViewportSizeAsync(800, 700);
                Assert.False(await inspectorDock.IsVisibleAsync());
                var narrowNameBox = await page.Locator("th.col-name").BoundingBoxAsync();
                Assert.NotNull(narrowNameBox);
                Assert.True(
                    narrowNameBox.Width >= 150,
                    $"Expected Mod Name column width >= 150px at 800px viewport, got {narrowNameBox.Width}px"
                );
                await betaRow.ClickAsync();
                await inspectorDock.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await inspectorDock
                    .Locator(".inspector-header")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                Assert.Empty(pageErrors);
                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }
            finally
            {
                cts.Cancel();
                try
                {
                    await runTask;
                }
                catch (TaskCanceledException) { }
                catch (OperationCanceledException) { }
            }
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    [Fact]
    public async Task WebManager_wave3_ui_gating_sse_run_id_settings_casing_and_rollback_sync()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "cme_ui_wave3_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        Directory.CreateDirectory(sptRoot);
        await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPT.Server.exe"), "dummy");
        await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "4.0.0");

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
            fakeFs.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
                """{"ignoredUpdateOptions":{"useCommunityList":true,"filePath":"custom-ignores.json","remoteUrl":"https://example.invalid/ignores.json"}}"""
            );
            var settingsService = new CheckModsExtended.Services.SettingsService(fakeFs);

            var fakeCache = new FakeScanCacheService();
            await fakeCache.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    sptRoot,
                    new ScanResponse(
                        [
                            new ModDto(
                                Id: 101,
                                Name: "SafeMod",
                                LocalName: "SafeMod",
                                Author: "AuthorA",
                                LocalVersion: "1.0.0",
                                LatestVersion: "1.2.0",
                                Status: "UpdateAvailable",
                                IsServerMod: true,
                                ModUrl: "https://forge.sp-tarkov.com/mod/101",
                                DownloadUrl: "https://forge.sp-tarkov.com/dl/101.zip",
                                AddedDependencies:
                                [
                                    new DependencyChangeDto(
                                        901,
                                        "stale-dep",
                                        "StaleDep",
                                        "1.0.0",
                                        null,
                                        "NotInstalled",
                                        false,
                                        null
                                    ),
                                ],
                                LocalGuid: "com.test.safemod"
                            ),
                            new ModDto(
                                Id: 102,
                                Name: "WarnMod",
                                LocalName: "WarnMod",
                                Author: "AuthorB",
                                LocalVersion: "1.0.0",
                                LatestVersion: "1.1.0",
                                Status: "UpdateAvailable",
                                IsServerMod: true,
                                ModUrl: "https://forge.sp-tarkov.com/mod/102",
                                DownloadUrl: "https://forge.sp-tarkov.com/dl/102.zip",
                                HasWarnings: true,
                                LoadWarnings: ["Manifest warning"],
                                LocalGuid: "com.test.warnmod"
                            ),
                            new ModDto(
                                Id: 103,
                                Name: "LinklessMod",
                                LocalName: "LinklessMod",
                                Author: "AuthorC",
                                LocalVersion: "1.0.0",
                                LatestVersion: "2.0.0",
                                Status: "UpdateAvailable",
                                IsServerMod: true,
                                ModUrl: "https://forge.sp-tarkov.com/mod/103",
                                DownloadUrl: null,
                                LocalGuid: "com.test.linklessmod"
                            ),
                        ],
                        null,
                        "4.0.0"
                    )
                )
            );

            var backupService = new Wave3FakeBackupService(sptRoot);
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [sptRoot],
                cts.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcher);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(fakeCache);
                    services.AddSingleton<ISettingsService>(settingsService);
                    services.AddSingleton<IModBackupService>(backupService);
                    services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                    services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                    services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                    services.AddSingleton<ISptInstallationService>(
                        new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) }
                    );
                }
            );

            var url = await launcher.WaitForUrlAsync();

            try
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );
                var page = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );

                var externalRequests = new List<string>();
                var pageErrors = new List<string>();
                page.Request += (_, req) =>
                {
                    if (
                        Uri.TryCreate(req.Url, UriKind.Absolute, out var reqUri)
                        && (reqUri.Scheme == "http" || reqUri.Scheme == "https")
                        && !reqUri.IsLoopback
                    )
                    {
                        externalRequests.Add(req.Url);
                    }
                };
                page.PageError += (_, err) => pageErrors.Add(err);
                page.Console += (_, msg) =>
                {
                    if (msg.Type == "error")
                    {
                        pageErrors.Add(msg.Text);
                    }
                };

                await page.GotoAsync(url);

                var safeRow = page.Locator("table.mod-table tbody tr", new PageLocatorOptions { HasText = "SafeMod" });
                var linklessRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "LinklessMod" }
                );
                await safeRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await linklessRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // 1. Preview Safe Updates badge shows 1 (SafeMod only; excludes WarnMod and LinklessMod)
                var safeUpdatesBtn = page.Locator(
                    ".header-controls > button",
                    new PageLocatorOptions { HasText = "Preview Safe Updates" }
                );
                var safeBadgeText = await safeUpdatesBtn.Locator(".tab-badge").InnerTextAsync();
                Assert.Equal("1", safeBadgeText.Trim());

                // Updates Ready chip shows 2 (SafeMod + WarnMod; excludes LinklessMod without downloadUrl)
                var updatesReadyChip = page.Locator(
                    ".filter-chips .chip",
                    new PageLocatorOptions { HasText = "Updates Ready" }
                );
                var updatesReadyCount = await updatesReadyChip.Locator(".chip-count").InnerTextAsync();
                Assert.Equal("2", updatesReadyCount.Trim());

                // 2. Inspector Updater tab enabled on SafeMod -> disabled & resets to Overview on LinklessMod
                await safeRow.ClickAsync();
                var inspectorDock = page.Locator("aside.inspector-dock");
                await inspectorDock.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var updaterTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Updater" }
                );
                var overviewTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Overview" }
                );
                Assert.False(await updaterTab.IsDisabledAsync());
                await updaterTab.ClickAsync();
                Assert.Contains("active", await updaterTab.GetAttributeAsync("class") ?? string.Empty);

                await linklessRow.ClickAsync();
                Assert.True(await updaterTab.IsDisabledAsync());
                Assert.Contains("active", await overviewTab.GetAttributeAsync("class") ?? string.Empty);

                // Keyboard navigation (j/k) onto non-updatable LinklessMod also resets Updater tab to Overview
                await safeRow.ClickAsync();
                await updaterTab.ClickAsync();
                Assert.Contains("active", await updaterTab.GetAttributeAsync("class") ?? string.Empty);
                // Table default sort (status asc, name asc): LinklessMod, SafeMod, WarnMod -> press 'k' to move from SafeMod to LinklessMod
                await page.Keyboard.PressAsync("k");
                Assert.True(await updaterTab.IsDisabledAsync());
                Assert.Contains("active", await overviewTab.GetAttributeAsync("class") ?? string.Empty);

                // 3. Legacy camelCase ignoredUpdateOptions normalized into checked UseCommunityList checkbox and preserves FilePath on save
                await ClickToolsMenuItemAsync(page, "Settings & Shortcuts");
                var communityCheckbox = page.Locator("#setting-communitylist");
                await communityCheckbox.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                Assert.True(await communityCheckbox.IsCheckedAsync());
                await page.Locator("button:visible", new PageLocatorOptions { HasText = "Save Settings" }).ClickAsync();
                await page.Locator("#toast-container")
                    .Filter(new LocatorFilterOptions { HasText = "Settings saved!" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var savedSettingsJson = System.Text.Encoding.UTF8.GetString(fakeFs.Files["appsettings.json"]);
                using (var savedDoc = System.Text.Json.JsonDocument.Parse(savedSettingsJson))
                {
                    var savedIgnored = savedDoc.RootElement.GetProperty("IgnoredUpdateOptions");
                    Assert.Equal("custom-ignores.json", savedIgnored.GetProperty("FilePath").GetString());
                    Assert.True(savedIgnored.GetProperty("UseCommunityList").GetBoolean());
                }

                // 4. SSE runId reset & structured phase ('updating') + idle runId===0 and completed-run replay ignore
                var sseCheck = await page.EvaluateAsync<string>(
                    """
                    async () => {
                        const { mapScanProgress } = await import('./js/services/sse.js');
                        const comp = { loaderProgress: 2, loaderPhase: 0, loaderRunId: 0, loaderText: '', ui: {} };
                        mapScanProgress(comp, { runId: 0, phase: 'dependencies', progress: 100, text: 'Idle' });
                        const afterIdle = `${comp.loaderRunId}:${comp.loaderProgress}`;
                        mapScanProgress(comp, { runId: 1, phase: 'dependencies', progress: 100, text: 'Run 1 done' });
                        const afterRun1 = `${comp.loaderRunId}:${comp.loaderProgress}`;
                        mapScanProgress(comp, { runId: 2, phase: 'updating', progress: 10, text: 'Updating...' });
                        const afterRun2 = `${comp.loaderRunId}:${comp.loaderProgress}:${comp.ui.scanPhase}`;
                        mapScanProgress(comp, { runId: 1, phase: 'dependencies', progress: 100, text: 'Stale replay' });
                        const afterStale = `${comp.loaderRunId}:${comp.loaderProgress}`;
                        const reloaded = { loaderProgress: 2, loaderPhase: 0, loaderRunId: 0, loaderText: '', ui: {} };
                        mapScanProgress(reloaded, { runId: 2, phase: 'dependencies', progress: 100, isCompleted: true, text: 'Completed prior run' });
                        const afterReloadCompleted = `${reloaded.loaderRunId}:${reloaded.loaderProgress}`;
                        mapScanProgress(reloaded, { runId: 3, phase: 'validating', progress: 0, isCompleted: false, text: 'Validating...' });
                        const afterReloadNextRun = `${reloaded.loaderRunId}:${reloaded.loaderProgress}`;
                        return [afterIdle, afterRun1, afterRun2, afterStale, afterReloadCompleted, afterReloadNextRun].join('|');
                    }
                    """
                );
                Assert.Equal("0:2|1:99|2:10:updating|2:10|2:2|3:5", sseCheck);

                // 5. Rollback syncs from RestoreBackupResponse.updatedMod (clears StaleDep and updates version/status)
                await safeRow.ClickAsync();
                var depsTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Dependencies" }
                );
                Assert.Equal("1", (await depsTab.Locator(".tab-badge").InnerTextAsync()).Trim());

                var backupsTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Backups" }
                );
                await backupsTab.ClickAsync();
                var rollbackBtn = inspectorDock
                    .Locator("button", new LocatorLocatorOptions { HasText = "Rollback" })
                    .First;
                await rollbackBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await rollbackBtn.ClickAsync();

                await page.Locator("#toast-container")
                    .Filter(new LocatorFilterOptions { HasText = "Restored SafeMod to v1.2.0." })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                await depsTab.ClickAsync();
                await inspectorDock
                    .Locator("text='No new dependencies introduced by pending updates.'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.True(await updaterTab.IsDisabledAsync());

                Assert.Empty(externalRequests);
                Assert.Empty(pageErrors);
                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }
            finally
            {
                cts.Cancel();
                try
                {
                    await runTask;
                }
                catch (TaskCanceledException) { }
                catch (OperationCanceledException) { }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    [Fact]
    public async Task WebManager_local_scan_clears_incompatible_and_stale_compatible_version()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "cme_ui_3d_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        Directory.CreateDirectory(sptRoot);
        await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPT.Server.exe"), "dummy");
        await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "4.0.0");

        var modsRoot = Path.Combine(sptRoot, "user", "mods");
        var diskManifests = new (string Name, string Version, string Author)[]
        {
            ("UnmatchedMod", "1.0.0", "AuthorU"),
            ("UnknownLatestMod", "2.0.0", "AuthorK"),
            ("StaleCompatMod", "2.1.0", "AuthorS"),
            ("ConfirmMod", "1.0.0", "AuthorC"),
        };

        foreach (var (name, version, author) in diskManifests)
        {
            var modDir = Path.Combine(modsRoot, name);
            Directory.CreateDirectory(modDir);
            await File.WriteAllTextAsync(
                Path.Combine(modDir, "package.json"),
                $$"""
                {
                  "name": "{{name}}",
                  "version": "{{version}}",
                  "author": "{{author}}"
                }
                """
            );
        }

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
            fakeFs.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
                """{"IgnoredUpdateOptions":{"UseCommunityList":false}}"""
            );
            var settingsService = new CheckModsExtended.Services.SettingsService(fakeFs);

            var fakeCache = new FakeScanCacheService();
            await fakeCache.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    sptRoot,
                    new ScanResponse(
                        [
                            new ModDto(
                                Id: null,
                                Name: "UnmatchedMod",
                                LocalName: "UnmatchedMod",
                                Author: "AuthorU",
                                LocalVersion: "1.0.0",
                                LatestVersion: "Unknown",
                                Status: "Incompatible",
                                IsServerMod: true,
                                ModUrl: null,
                                DownloadUrl: null,
                                IncompatibilityReason: "Requires SPT ~3.9.0",
                                LocalSptVersion: "~3.9.0"
                            ),
                            new ModDto(
                                Id: 201,
                                Name: "UnknownLatestMod",
                                LocalName: "UnknownLatestMod",
                                Author: "AuthorK",
                                LocalVersion: "1.0.0",
                                LatestVersion: "Unknown",
                                Status: "Incompatible",
                                IsServerMod: true,
                                ModUrl: "https://forge.sp-tarkov.com/mod/201",
                                DownloadUrl: null,
                                IncompatibilityReason: "Requires SPT ~3.9.0",
                                CompatibleVersion: "1.5.0",
                                LocalSptVersion: "~3.9.0"
                            ),
                            new ModDto(
                                Id: 202,
                                Name: "StaleCompatMod",
                                LocalName: "StaleCompatMod",
                                Author: "AuthorS",
                                LocalVersion: "1.0.0",
                                LatestVersion: "2.1.0",
                                Status: "Incompatible",
                                IsServerMod: true,
                                ModUrl: "https://forge.sp-tarkov.com/mod/202",
                                DownloadUrl: "https://forge.sp-tarkov.com/dl/202.zip",
                                IncompatibilityReason: "Requires SPT ~3.9.0",
                                CompatibleVersion: "1.9.0",
                                LocalSptVersion: "~3.9.0"
                            ),
                            new ModDto(
                                Id: null,
                                Name: "ConfirmMod",
                                LocalName: "ConfirmMod",
                                Author: "AuthorC",
                                LocalVersion: "1.0.0",
                                LatestVersion: "Unknown",
                                Status: "Incompatible",
                                IsServerMod: true,
                                ModUrl: null,
                                DownloadUrl: null,
                                IncompatibilityReason: "Requires SPT ~3.9.0",
                                CompatibleVersion: "1.2.0",
                                LocalSptVersion: "~3.9.0",
                                NeedsConfirmation: true,
                                ConfidenceScore: 80,
                                CandidateApiModId: 203,
                                CandidateApiName: "ConfirmMod Forge",
                                CandidateApiAuthor: "AuthorC"
                            ),
                        ],
                        null,
                        "4.0.0"
                    )
                )
            );

            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [sptRoot],
                cts.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcher);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(fakeCache);
                    services.AddSingleton<ISettingsService>(settingsService);
                    services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                    services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                    services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                    services.AddSingleton<ISptInstallationService>(
                        new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) }
                    );
                }
            );

            var url = await launcher.WaitForUrlAsync();

            try
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );
                var page = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );

                var externalRequests = new List<string>();
                var pageErrors = new List<string>();
                page.Request += (_, req) =>
                {
                    if (
                        Uri.TryCreate(req.Url, UriKind.Absolute, out var reqUri)
                        && (reqUri.Scheme == "http" || reqUri.Scheme == "https")
                        && !reqUri.IsLoopback
                    )
                    {
                        externalRequests.Add(req.Url);
                    }
                };
                page.PageError += (_, err) => pageErrors.Add(err);
                page.Console += (_, msg) =>
                {
                    if (msg.Type == "error")
                    {
                        pageErrors.Add(msg.Text);
                    }
                };

                await page.GotoAsync(url);

                var unmatchedRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "UnmatchedMod" }
                );
                var unknownLatestRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "UnknownLatestMod" }
                );
                var staleCompatRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "StaleCompatMod" }
                );
                var confirmRow = page.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "ConfirmMod" }
                );
                await unmatchedRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await unknownLatestRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await staleCompatRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await confirmRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Verify initial cached incompatible state before LOCAL SCAN
                Assert.Equal("INCOMPATIBLE", (await unmatchedRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal("INCOMPATIBLE", (await unknownLatestRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal(
                    "v1.5.0",
                    (await unknownLatestRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim()
                );
                Assert.Equal("SPT UPDATE", (await staleCompatRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal(
                    "v1.9.0",
                    (await staleCompatRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim()
                );
                Assert.Equal("CONFIRM?", (await confirmRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal(
                    "v1.2.0",
                    (await confirmRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim()
                );

                var incompatibleChip = page.Locator(
                    ".filter-chips .chip",
                    new PageLocatorOptions { HasText = "Incompatible" }
                );
                var updatesReadyChip = page.Locator(
                    ".filter-chips .chip",
                    new PageLocatorOptions { HasText = "Updates Ready" }
                );
                var upToDateChip = page.Locator(
                    ".filter-chips .chip",
                    new PageLocatorOptions { HasText = "Up to Date" }
                );
                var unknownChip = page.Locator(".filter-chips .chip", new PageLocatorOptions { HasText = "Unknown" });
                var confirmChip = page.Locator(
                    ".filter-chips .chip",
                    new PageLocatorOptions { HasText = "Needs Confirmation" }
                );
                Assert.Equal("3", (await incompatibleChip.Locator(".chip-count").InnerTextAsync()).Trim());
                Assert.Equal("1", (await updatesReadyChip.Locator(".chip-count").InnerTextAsync()).Trim());

                // Execute Local Scan against the updated on-disk manifests via Tools menu
                await ClickToolsMenuItemAsync(page, "Local Scan");
                await page.Locator("#toast-container")
                    .Filter(new LocatorFilterOptions { HasText = "Local offline scan complete." })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Filter chip counts reflect cleared incompatibility across all 4 mods
                Assert.Equal("0", (await incompatibleChip.Locator(".chip-count").InnerTextAsync()).Trim());
                Assert.Equal("0", (await updatesReadyChip.Locator(".chip-count").InnerTextAsync()).Trim());
                Assert.Equal("1", (await upToDateChip.Locator(".chip-count").InnerTextAsync()).Trim());
                Assert.Equal("2", (await unknownChip.Locator(".chip-count").InnerTextAsync()).Trim());
                Assert.Equal("1", (await confirmChip.Locator(".chip-count").InnerTextAsync()).Trim());

                var inspectorDock = page.Locator("aside.inspector-dock");

                // 1. Unmatched (!id, !needsConfirmation) mod returns diskMod directly -> Unknown & null localSptVersion
                Assert.Equal("UNKNOWN", (await unmatchedRow.Locator(".status-pill").InnerTextAsync()).Trim());
                await unmatchedRow.ClickAsync();
                await inspectorDock.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.Equal(0, await inspectorDock.Locator(".alert-box.alert-error").CountAsync());
                Assert.DoesNotContain("~3.9.0", await inspectorDock.InnerTextAsync());

                // 2. Matched mod with latestVersion === 'Unknown' + versionChanged -> Unknown, cleared compatibleVersion & null localSptVersion
                Assert.Equal("UNKNOWN", (await unknownLatestRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal(
                    "v2.0.0",
                    (await unknownLatestRow.Locator("td.col-installed .col-version").InnerTextAsync()).Trim()
                );
                Assert.Equal(
                    "—",
                    (await unknownLatestRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim()
                );
                await unknownLatestRow.ClickAsync();
                Assert.Equal(0, await inspectorDock.Locator(".alert-box.alert-error").CountAsync());
                Assert.DoesNotContain("~3.9.0", await inspectorDock.InnerTextAsync());

                // 3. Matched incompatible mod upgraded to latestVersion -> UpToDate, stale compatibleVersion cleared (shows v2.1.0, not v1.9.0)
                Assert.Equal("UP TO DATE", (await staleCompatRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal(
                    "v2.1.0",
                    (await staleCompatRow.Locator("td.col-installed .col-version").InnerTextAsync()).Trim()
                );
                Assert.Equal(
                    "v2.1.0",
                    (await staleCompatRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim()
                );
                await staleCompatRow.ClickAsync();
                Assert.Equal(0, await inspectorDock.Locator(".alert-box.alert-error").CountAsync());
                Assert.DoesNotContain("SPT Version Update Available", await inspectorDock.InnerTextAsync());
                Assert.DoesNotContain("~3.9.0", await inspectorDock.InnerTextAsync());
                var updaterTab = inspectorDock.Locator(
                    "button[role='tab']",
                    new LocatorLocatorOptions { HasText = "Updater" }
                );
                Assert.True(await updaterTab.IsDisabledAsync());

                // 4. needsConfirmation mod with cleared local incompatibility -> preserves CONFIRM?, clears status/incompatibilityReason/compatibleVersion & null localSptVersion
                Assert.Equal("CONFIRM?", (await confirmRow.Locator(".status-pill").InnerTextAsync()).Trim());
                Assert.Equal("—", (await confirmRow.Locator("td.col-latest .col-version").InnerTextAsync()).Trim());
                await confirmRow.ClickAsync();
                await inspectorDock
                    .Locator("text='Match Confirmation Required'")
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.Equal(0, await inspectorDock.Locator(".alert-box.alert-error").CountAsync());
                Assert.DoesNotContain("~3.9.0", await inspectorDock.InnerTextAsync());

                Assert.Empty(externalRequests);
                Assert.Empty(pageErrors);
                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }
            finally
            {
                cts.Cancel();
                try
                {
                    await runTask;
                }
                catch (TaskCanceledException) { }
                catch (OperationCanceledException) { }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    [Fact]
    public async Task WebManager_wave2_query_type_tools_keyboard_cold_start_and_community_modal_deferral()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "cme_ui_wave2_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        var emptyDir = Path.Combine(tempDir, "NotAnSptFolder");
        Directory.CreateDirectory(sptRoot);
        Directory.CreateDirectory(emptyDir);
        await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPT.Server.exe"), "dummy");
        await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "4.0.0");

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            // Part A: ?cli=1&type=server startup filter + Tools Escape/j/k guard + Path Switcher role="option"
            var fakeCache = new FakeScanCacheService();
            await fakeCache.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    sptRoot,
                    new ScanResponse(
                        [
                            new ModDto(
                                Id: 301,
                                Name: "ServerOnlyMod",
                                LocalName: "ServerOnlyMod",
                                Author: "AuthorS",
                                LocalVersion: "1.0.0",
                                LatestVersion: "1.0.0",
                                Status: "UpToDate",
                                IsServerMod: true,
                                ModUrl: null,
                                DownloadUrl: null,
                                LocalGuid: "com.test.server"
                            ),
                            new ModDto(
                                Id: 302,
                                Name: "ClientOnlyMod",
                                LocalName: "ClientOnlyMod",
                                Author: "AuthorC",
                                LocalVersion: "1.0.0",
                                LatestVersion: "1.0.0",
                                Status: "UpToDate",
                                IsServerMod: false,
                                ModUrl: null,
                                DownloadUrl: null,
                                LocalGuid: "com.test.client"
                            ),
                        ],
                        null,
                        "4.0.0"
                    )
                )
            );

            var fakeFsA = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
            fakeFsA.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
                """{"IgnoredUpdateOptions":{"UseCommunityList":false}}"""
            );
            var settingsServiceA = new CheckModsExtended.Services.SettingsService(fakeFsA);

            var launcherA = new TestBrowserLauncher();
            using var ctsA = new CancellationTokenSource();
            var runTaskA = WebManagerHost.RunAsync(
                [sptRoot, "--from-cli", "--type", "server"],
                ctsA.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcherA);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(fakeCache);
                    services.AddSingleton<ISettingsService>(settingsServiceA);
                    services.AddSingleton<ISptInstallationService>(
                        new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) }
                    );
                }
            );

            var urlA = await launcherA.WaitForUrlAsync();
            Assert.Contains("?cli=1&type=server", urlA);

            // Part B: Cold-start without valid SPT -> folder-picker empty state + hidden inspector dock
            var fakeFsB = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
            fakeFsB.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
                """{"IgnoredUpdateOptions":{"UseCommunityList":false}}"""
            );
            var settingsServiceB = new CheckModsExtended.Services.SettingsService(fakeFsB);

            var launcherB = new TestBrowserLauncher();
            using var ctsB = new CancellationTokenSource();
            var runTaskB = WebManagerHost.RunAsync(
                [emptyDir],
                ctsB.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcherB);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                    services.AddSingleton<ISettingsService>(settingsServiceB);
                    services.AddSingleton<ISptInstallationService>(
                        new FakeSptInstallationService { ValidatedVersion = null }
                    );
                }
            );
            var urlB = await launcherB.WaitForUrlAsync();

            // Part C: Community list modal defers cold-start scan and Escape persists UseCommunityList = false
            var fakeFsC = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
            fakeFsC.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
                """{"IgnoredUpdateOptions":{"UseCommunityList":null,"RemoteUrl":"https://example.invalid/ignores.json"}}"""
            );
            var settingsServiceC = new CheckModsExtended.Services.SettingsService(fakeFsC);

            var launcherC = new TestBrowserLauncher();
            using var ctsC = new CancellationTokenSource();
            var runTaskC = WebManagerHost.RunAsync(
                [sptRoot],
                ctsC.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcherC);
                    services.AddSingleton<IUpdateCheckService>(new FakeUpdateCheckService());
                    services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                    services.AddSingleton<ISettingsService>(settingsServiceC);
                    services.AddSingleton<ISptInstallationService>(
                        new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) }
                    );
                    services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                    services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                    services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                }
            );
            var urlC = await launcherC.WaitForUrlAsync();

            try
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );

                // --- Verify Part A ---
                var pageA = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );
                var pageErrors = new List<string>();
                pageA.PageError += (_, err) => pageErrors.Add(err);
                pageA.Console += (_, msg) =>
                {
                    if (msg.Type == "error")
                    {
                        pageErrors.Add(msg.Text);
                    }
                };

                await pageA.GotoAsync(urlA);
                var serverRow = pageA.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "ServerOnlyMod" }
                );
                await serverRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // ?cli=1&type=server normalized onto filters.type and stripped from URL
                Assert.Equal(string.Empty, await pageA.EvaluateAsync<string>("() => window.location.search"));
                Assert.Equal(
                    0,
                    await pageA
                        .Locator("table.mod-table tbody tr", new PageLocatorOptions { HasText = "ClientOnlyMod" })
                        .CountAsync()
                );

                // Switch scope to All so we have 2 rows to test Tools Escape + j/k blocking
                await pageA
                    .Locator(".mod-filter-bar .btn-scope-toggle", new PageLocatorOptions { HasText = "All" })
                    .ClickAsync();
                var clientRow = pageA.Locator(
                    "table.mod-table tbody tr",
                    new PageLocatorOptions { HasText = "ClientOnlyMod" }
                );
                await clientRow.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // Select first row, open Tools menu, press j/k (must NOT move selection), press Escape (must close menu WITHOUT clearing selectedMod)
                await clientRow.ClickAsync();
                var inspectorHeader = pageA.Locator("aside.inspector-dock .inspector-header");
                await inspectorHeader.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                var selectedHeading = await inspectorHeader.Locator("h2").InnerTextAsync();
                Assert.Equal("ClientOnlyMod", selectedHeading.Trim());

                await pageA.Locator(".tools-menu-btn").ClickAsync();
                var toolsMenu = pageA.Locator("#tools-menu-dropdown");
                await toolsMenu.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await pageA.Keyboard.PressAsync("j");
                Assert.Equal("ClientOnlyMod", (await inspectorHeader.Locator("h2").InnerTextAsync()).Trim());

                await pageA.Keyboard.PressAsync("Escape");
                await toolsMenu.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });
                Assert.True(await inspectorHeader.IsVisibleAsync());
                Assert.Equal("ClientOnlyMod", (await inspectorHeader.Locator("h2").InnerTextAsync()).Trim());

                // --- Verify Part B (Cold-start !meta.sptVersion empty state & hidden dock) ---
                var pageB = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );
                pageB.PageError += (_, err) => pageErrors.Add(err);
                await pageB.GotoAsync(urlB);
                await pageB
                    .Locator("h2", new PageLocatorOptions { HasText = "Select Your SPT Installation" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                Assert.False(await pageB.Locator("aside.inspector-dock").IsVisibleAsync());
                Assert.True(
                    await pageB
                        .Locator(".header-controls > button", new PageLocatorOptions { HasText = "Rescan" })
                        .IsDisabledAsync()
                );

                // --- Verify Part C (Community modal defers cold-start scan & Escape persists UseCommunityList = false) ---
                var pageC = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );
                pageC.PageError += (_, err) => pageErrors.Add(err);
                var scanRequests = 0;
                pageC.Request += (_, req) =>
                {
                    if (req.Url.Contains("/api/scan", StringComparison.OrdinalIgnoreCase) && req.Method == "POST")
                    {
                        Interlocked.Increment(ref scanRequests);
                    }
                };

                await pageC.GotoAsync(urlC);
                var communityModalHeading = pageC.Locator(
                    "h2",
                    new PageLocatorOptions { HasText = "Community Ignore List Setup" }
                );
                await communityModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Visible }
                );
                // Cold-start scan MUST NOT have fired while modal is open
                Assert.Equal(0, Volatile.Read(ref scanRequests));

                // Dismiss with Escape -> persists UseCommunityList = false and runs deferred cold-start scan
                var saveResponseTask = pageC.WaitForResponseAsync(res =>
                    res.Url.Contains("/api/settings", StringComparison.OrdinalIgnoreCase)
                    && res.Request.Method == "POST"
                    && res.Status == 200
                );
                var deferredScanTask = pageC.WaitForResponseAsync(res =>
                    res.Url.Contains("/api/scan", StringComparison.OrdinalIgnoreCase) && res.Request.Method == "POST"
                );
                await pageC.Keyboard.PressAsync("Escape");
                await communityModalHeading.WaitForAsync(
                    new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }
                );
                await saveResponseTask;
                await deferredScanTask;

                var persistedJson = System.Text.Encoding.UTF8.GetString(fakeFsC.Files["appsettings.json"]);
                using (var doc = System.Text.Json.JsonDocument.Parse(persistedJson))
                {
                    Assert.False(
                        doc.RootElement.GetProperty("IgnoredUpdateOptions").GetProperty("UseCommunityList").GetBoolean()
                    );
                }
                Assert.Equal(1, Volatile.Read(ref scanRequests));

                // 0-mod empty state appears after deferred cold-start scan finds 0 mods in valid SPT
                await pageC
                    .Locator("h2", new PageLocatorOptions { HasText = "No Mods Found" })
                    .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                Assert.Empty(pageErrors);
                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }
            finally
            {
                ctsA.Cancel();
                ctsB.Cancel();
                ctsC.Cancel();
                foreach (var task in new[] { runTaskA, runTaskB, runTaskC })
                {
                    try
                    {
                        await task;
                    }
                    catch (TaskCanceledException) { }
                    catch (OperationCanceledException) { }
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private sealed class Wave3FakeBackupService(string sptRoot) : IModBackupService
    {
        private readonly List<ModBackupEntry> _entries =
        [
            new ModBackupEntry(
                Path.Combine(sptRoot, "backups", "SafeMod-1.2.0.zip"),
                101,
                "SafeMod",
                "1.2.0",
                DateTimeOffset.UtcNow,
                ["user/mods/SafeMod/package.json"],
                SptPath: sptRoot
            ),
        ];

        public Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePaths,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<OneOf<ModBackupEntry, BackupRestoreError>>(_entries[0]);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName = null,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>(_entries);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName,
            string? sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>(_entries);
        }

        public Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<OneOf<Success, BackupRestoreError>>(new Success());
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return ["user/mods/SafeMod/package.json"];
        }
    }

    [Fact]
    public async Task Exporter_and_dependency_link_redact_host_paths_escape_markdown_mentions_and_route_via_system_open()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "cme_e2e_l1_l2_" + Guid.NewGuid().ToString("N"));
        var sptPath = Path.Combine(tempDir, "Users", "SecretAlice", "Games", "SPT");
        Directory.CreateDirectory(sptPath);
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", Path.Combine(tempDir, "AppData"));

        try
        {
            var cacheService = new FakeScanCacheService();
            var maliciousMod = new ModDto(
                Id: 777,
                Name: "Pipe|Mod ``` [Click](https://evil.test) @everyone @here",
                LocalName: "PipeMod",
                Author: "Auth|or @here",
                LocalVersion: "1.0.0",
                LatestVersion: "2.0.0",
                Status: "UpdateAvailable",
                IsServerMod: true,
                ModUrl: "https://sp-mod.com/mod/777/pipemod",
                DownloadUrl: "https://sp-mod.com/mod/download/777/pipemod/2.0.0",
                LocalGuid: "com.test.pipemod",
                AddedDependencies:
                [
                    new DependencyChangeDto(
                        ModId: 888,
                        Slug: "dep-mod",
                        Name: "DepMod",
                        RecommendedVersion: "1.0.0",
                        InstalledVersion: null,
                        InstallState: "NotInstalled",
                        Conflict: false,
                        DownloadLink: "javascript:window.__xssFired=true"
                    ),
                ]
            );
            var misplacedReport = new MisplacedModReportDto(
                WrongFolder:
                [
                    new MisplacedModDto(
                        Name: "",
                        Version: "1.0.0",
                        FilePath: Path.Combine(sptPath, "BepInEx", "user", "mods", "WrongFolder.dll"),
                        IsServerMod: true
                    ),
                ],
                CrossInstalled: []
            );
            await cacheService.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    sptPath,
                    new ScanResponse([maliciousMod], misplacedReport, "4.0.0")
                )
            );

            var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
            var sptInstall = new FakeSptInstallationService
            {
                ValidatedVersion = new SemanticVersioning.Version(4, 0, 0),
            };
            var updateCheck = new FakeUpdateCheckService();
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [sptPath, "--port", "0"],
                cts.Token,
                services =>
                {
                    services.AddSingleton<IScanCacheService>(cacheService);
                    services.AddSingleton<IInitializationService>(initService);
                    services.AddSingleton<ISptInstallationService>(sptInstall);
                    services.AddSingleton<IUpdateCheckService>(updateCheck);
                    services.AddSingleton<IBrowserLauncher>(launcher);
                }
            );

            try
            {
                var url = await launcher.WaitForUrlAsync();
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(
                    new BrowserTypeLaunchOptions { Headless = true }
                );
                var page = await browser.NewPageAsync(
                    new BrowserNewPageOptions
                    {
                        ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
                    }
                );

                var systemOpenTargets = new List<string>();
                page.Request += (_, req) =>
                {
                    if (req.Url.EndsWith("/api/system/open", StringComparison.OrdinalIgnoreCase))
                    {
                        systemOpenTargets.Add(req.PostData ?? string.Empty);
                    }
                };

                await page.GotoAsync(url);
                await page.Locator("tr.mod-row")
                    .First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                // L1: Click dependency View button and confirm it routes through POST /api/system/open (rejecting javascript:)
                await page.Locator("tr.mod-row").First.ClickAsync();
                var depsTabBtn = page.Locator(
                    "aside.inspector-dock button",
                    new PageLocatorOptions { HasText = "Deps" }
                );
                await depsTabBtn.ClickAsync();
                var depViewBtn = page.Locator(
                    "aside.inspector-dock button:visible",
                    new PageLocatorOptions { HasText = "View" }
                );
                await depViewBtn.ClickAsync();
                await page.Locator("#toast-container .toast")
                    .First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                var xssFired = await page.EvaluateAsync<bool>("() => Boolean(window.__xssFired)");
                Assert.False(xssFired);
                Assert.Contains(systemOpenTargets, body => body.Contains("javascript:window.__xssFired=true"));

                // L2: Verify exporter.js redacts sptPath/foundPath and escapes |, ```, masked links, and @everyone/@here
                var exports = await page.EvaluateAsync<string[]>(
                    """
                    async () => {
                        const { exporterMethods } = await import('./js/components/exporter.js');
                        const ctx = {
                            meta: {
                                appVersion: '2.0.0',
                                sptVersion: '4.0.0',
                                sptPath: 'C:\\Users\\SecretAlice\\Games\\SPT'
                            },
                            mods: [{
                                name: 'Pipe|Mod ``` [Click](https://evil.test) @everyone @here',
                                localName: 'PipeMod',
                                author: 'Auth|or @here',
                                localVersion: '1.0.0',
                                latestVersion: '2.0.0',
                                status: 'UpdateAvailable',
                                isServerMod: true,
                                isPaired: false
                            }],
                            updatesAvailable: [{
                                name: 'Pipe|Mod ``` [Click](https://evil.test) @everyone @here',
                                localVersion: '1.0.0',
                                latestVersion: '2.0.0'
                            }],
                            updatesBlocked: [],
                            incompatibleMods: [],
                            misplacedMods: [{
                                foundPath: 'C:\\Users\\SecretAlice\\Games\\SPT\\BepInEx\\user\\mods\\WrongFolder',
                                reason: 'Found under C:\\Users\\SecretAlice\\Games\\SPT @everyone',
                                modsLabel: null
                            }],
                            needsConfirmationMods: [],
                            ignoredMods: [],
                            showToast() {}
                        };
                        return [
                            exporterMethods.exportJson.call(ctx),
                            exporterMethods.exportMarkdown.call(ctx),
                            exporterMethods.buildDiscordSummary.call(ctx)
                        ];
                    }
                    """
                );

                var jsonOut = exports[0];
                var mdOut = exports[1];
                var discordOut = exports[2];

                Assert.DoesNotContain("SecretAlice", jsonOut, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"<SPT_ROOT>\"", jsonOut);

                Assert.DoesNotContain("SecretAlice", mdOut, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(@"Pipe\|Mod", mdOut);
                Assert.Contains(@"Auth\|or", mdOut);
                Assert.Contains(@"\[Click\]", mdOut);
                Assert.DoesNotContain("@everyone", mdOut);
                Assert.DoesNotContain("@here", mdOut);

                Assert.DoesNotContain("SecretAlice", discordOut, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("<SPT_ROOT>/BepInEx/user/mods/WrongFolder", discordOut);
                Assert.Contains(@"\`\`\`", discordOut);
                Assert.Contains(@"\[Click\]", discordOut);
                Assert.DoesNotContain("@everyone", discordOut);
                Assert.DoesNotContain("@here", discordOut);

                await browser.CloseAsync();
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist"))
            {
                Console.WriteLine("Skipping Playwright test because browser executable was not found.");
                return;
            }
            finally
            {
                cts.Cancel();
                try
                {
                    await runTask;
                }
                catch (OperationCanceledException) { }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
