/**
 * Main Application Orchestrator for CheckModsExtended Web UI.
 * Composes store, services, and modular components into the Alpine.js modManager component.
 */
import { createInitialState } from './state/store.js';
import { ApiService } from './services/api.js';
import { subscribeScanProgress, stopScanProgress } from './services/sse.js';
import { compareSemVer } from './utils.js';
import { filterMethods } from './components/filters.js';
import { inspectorMethods } from './components/inspector.js';
import { updaterMethods } from './components/updater.js';
import { backupsMethods } from './components/backups.js';
import { exporterMethods } from './components/exporter.js';

const VALID_STATUS_FILTERS = new Set(['all', 'updates', 'blocked', 'incompatible', 'confirm', 'ok', 'unknown', 'ignored']);
const STATUS_FILTER_ALIASES = {
    update: 'updates',
    'needs-confirmation': 'confirm'
};
const VALID_SORT_COLUMNS = new Set(['status', 'name', 'author', 'version', 'type']);
const VALID_SORT_DIRECTIONS = new Set(['asc', 'desc']);

/**
 * Extracts the parent directory from a file path while preserving Windows drive roots.
 * @param {string|null|undefined} rawPath - File or directory path.
 * @returns {string}
 */
function getParentDirectory(rawPath) {
    if (!rawPath || typeof rawPath !== 'string') return '';
    const trimmed = rawPath.trim().replace(/[\\/]+$/, '');
    if (!trimmed) return '';
    const lastSep = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
    if (lastSep <= 0) return '';
    if (lastSep === 2 && trimmed[1] === ':') return trimmed.slice(0, 3);
    return trimmed.slice(0, lastSep);
}

/**
 * Normalizes and validates a status filter key against the active UI filter allowlist.
 * @param {string|null|undefined} raw - Raw persisted or requested filter key.
 * @returns {string}
 */
function normalizePersistedStatusFilter(raw) {
    if (!raw || typeof raw !== 'string') return 'all';
    const lowered = raw.trim().toLowerCase();
    const mapped = STATUS_FILTER_ALIASES[lowered] || lowered;
    return VALID_STATUS_FILTERS.has(mapped) ? mapped : 'all';
}

/**
 * Normalizes persisted settings JSON, unifying PascalCase and legacy camelCase IgnoredUpdateOptions keys.
 * @param {Object|null|undefined} loadedSettings
 * @returns {Object}
 */
function normalizeSettings(loadedSettings) {
    const settings = loadedSettings && typeof loadedSettings === 'object' ? { ...loadedSettings } : {};
    if (!settings.AppPaths) settings.AppPaths = { AppDataDirectory: '' };
    if (!settings.LoggingOptions) {
        settings.LoggingOptions = {
            EnableFileLogging: true,
            MinimumLogLevel: 'Information',
            LogFilePath: 'checkmod.log',
            MaxFileSizeBytes: 10485760
        };
    }

    const legacySectionKeys = Object.keys(settings).filter(
        k => k.toLowerCase() === 'ignoredupdateoptions' && k !== 'IgnoredUpdateOptions'
    );
    const mergedLegacy = {};
    for (const key of legacySectionKeys) {
        if (settings[key] && typeof settings[key] === 'object') {
            Object.assign(mergedLegacy, settings[key]);
        }
        delete settings[key];
    }

    const canonicalRaw = settings.IgnoredUpdateOptions && typeof settings.IgnoredUpdateOptions === 'object'
        ? settings.IgnoredUpdateOptions
        : {};

    const canonicalKeyMap = {
        usecommunitylist: 'UseCommunityList',
        remoteurl: 'RemoteUrl',
        remotetimeoutseconds: 'RemoteTimeoutSeconds',
        filepath: 'FilePath'
    };

    const mergeOptionsCaseInsensitive = (target, source) => {
        if (!source || typeof source !== 'object') return;
        const keys = Object.keys(source);
        // Apply non-canonical casings first, then exact canonical PascalCase keys so PascalCase wins on duplicates
        for (const key of keys) {
            const mapped = canonicalKeyMap[key.toLowerCase()];
            if (mapped && key !== mapped) {
                target[mapped] = source[key];
            } else if (!mapped) {
                target[key] = source[key];
            }
        }
        for (const key of keys) {
            const mapped = canonicalKeyMap[key.toLowerCase()];
            if (mapped && key === mapped) {
                target[mapped] = source[key];
            }
        }
    };

    const normalizedIgnored = { UseCommunityList: null };
    mergeOptionsCaseInsensitive(normalizedIgnored, mergedLegacy);
    mergeOptionsCaseInsensitive(normalizedIgnored, canonicalRaw);

    settings.IgnoredUpdateOptions = normalizedIgnored;
    return settings;
}

/**
 * Factory function creating the composed modManager Alpine component.
 * @returns {Object} Fully composed Alpine data object.
 */
export function createModManager() {
    const state = createInitialState();

    const coreMethods = {
        /**
         * Initializes Alpine watchers, restores persisted UI preferences, fetches status/settings/cache,
         * and triggers drift checks or an initial scan as needed.
         * @returns {void}
         */
        init() {
            this.$watch('mods', () => {
                this.updateFilteredMods();
                this.updateDocumentTitle();
            });
            this.$watch('filters.search', () => this.updateFilteredMods());
            this.$watch('filters.status', () => this.updateFilteredMods());
            this.$watch('filters.type', () => this.updateFilteredMods());
            this.$watch('sort.column', () => this.updateFilteredMods());
            this.$watch('sort.direction', () => this.updateFilteredMods());
            this.updateDocumentTitle();

            document.documentElement.dataset.theme = this.meta.theme;
            const savedFilter = localStorage.getItem('cme-filter-status');
            if (savedFilter !== null) {
                const normalizedFilter = normalizePersistedStatusFilter(savedFilter);
                this.filters.status = normalizedFilter;
                if (normalizedFilter !== savedFilter) {
                    localStorage.setItem('cme-filter-status', normalizedFilter);
                }
            }
            const savedSortCol = localStorage.getItem('cme-sort-column');
            if (savedSortCol !== null) {
                const normalizedCol = VALID_SORT_COLUMNS.has(savedSortCol) ? savedSortCol : 'status';
                this.sort.column = normalizedCol;
                if (normalizedCol !== savedSortCol) {
                    localStorage.setItem('cme-sort-column', normalizedCol);
                }
            }
            const savedSortDir = localStorage.getItem('cme-sort-direction');
            if (savedSortDir !== null) {
                const isValidDir = VALID_SORT_DIRECTIONS.has(savedSortDir) || (savedSortDir === 'paired' && this.sort.column === 'type');
                const normalizedDir = isValidDir ? savedSortDir : 'asc';
                this.sort.direction = normalizedDir;
                if (normalizedDir !== savedSortDir) {
                    localStorage.setItem('cme-sort-direction', normalizedDir);
                }
            }

            const startupParams = typeof window !== 'undefined' ? new URLSearchParams(window.location.search) : new URLSearchParams();
            const fromCli = startupParams.has('cli');
            const rawTypeParam = (startupParams.get('type') || '').trim().toLowerCase();
            if (['all', 'server', 'client', 'paired'].includes(rawTypeParam)) {
                this.filters.type = rawTypeParam;
            }
            if ((fromCli || startupParams.has('type')) && typeof window !== 'undefined' && window.history?.replaceState) {
                const cleanParams = new URLSearchParams(startupParams);
                cleanParams.delete('cli');
                cleanParams.delete('type');
                const nextSearch = cleanParams.toString();
                const nextUrl = nextSearch
                    ? `${window.location.pathname}?${nextSearch}${window.location.hash}`
                    : `${window.location.pathname}${window.location.hash}`;
                window.history.replaceState({}, document.title, nextUrl);
            }

            if (typeof this.loadSavedSptPaths === 'function') {
                this.loadSavedSptPaths();
            }

            ApiService.fetchStatus().then(data => {
                if (data && data.version) this.meta.appVersion = data.version;
                if (data && data.sptVersion) this.meta.sptVersion = data.sptVersion;
                if (data && (data.sptPath || data.SptPath)) this.meta.sptPath = data.sptPath || data.SptPath;
                if (data && data.appUpdateAvailable !== undefined) this.meta.appUpdateAvailable = data.appUpdateAvailable;
                if (this.meta.sptPath && this.meta.sptVersion && typeof this.rememberSptPath === 'function') {
                    this.rememberSptPath(this.meta.sptPath, this.meta.sptVersion);
                }
            }).finally(async () => {
                try {
                    const loadedSettings = await ApiService.fetchSettings();
                    this.settings = normalizeSettings(loadedSettings);
                    if (this.settings.IgnoredUpdateOptions.RemoteUrl && this.settings.IgnoredUpdateOptions.UseCommunityList == null) {
                        this.ui.showCommunityListModal = true;
                        if (typeof this.focusActiveModal === 'function') {
                            this.focusActiveModal();
                        }
                    }
                } catch (e) {
                    console.error("Failed to fetch settings on init:", e);
                }

                await this.loadConfirmedMatches();

                const cacheData = await ApiService.fetchCache();
                const responseData = cacheData?.response || cacheData?.Response;
                const cachedAt = cacheData?.cachedAtUtc || cacheData?.CachedAtUtc;
                if (responseData && !responseData.sptVersion && responseData.SptVersion) {
                    responseData.sptVersion = responseData.SptVersion;
                }
                if (cacheData && responseData && (!this.meta.sptVersion || !responseData.sptVersion || responseData.sptVersion === this.meta.sptVersion)) {
                    this.mods = responseData.mods || responseData.Mods || [];
                    const cachedMisplaced = responseData.misplacedMods || responseData.MisplacedMods || cacheData?.lastScanResult?.misplacedMods || cacheData?.misplacedMods;
                    this.misplacedMods = this.normalizeMisplacedMods(cachedMisplaced);
                    this.meta.lastScan = new Date(cachedAt).getTime();

                    if (!fromCli) {
                        // Check if cache is older than 24 hours (86,400,000 ms)
                        const cacheAge = Date.now() - this.meta.lastScan;
                        if (cacheAge > 86400000) {
                            this.showToast("Your scan data is older than 24 hours. A fresh scan is recommended.", "warning");
                        }

                        // Run lightweight drift detection
                        this.scheduleDriftCheck(1000);
                    }
                } else if (this.meta.sptVersion) {
                    if (this.ui.showCommunityListModal) {
                        this.ui.pendingInitialScan = true;
                    } else {
                        this.handleScan();
                    }
                }
                this.ui.initialLoading = false;
            });

            setInterval(() => {
                this.ui.currentTime = Date.now();
            }, 10000);
        },

        /**
         * Toggles between `'dark'` and `'light'` UI themes and persists the choice in `localStorage`.
         * @returns {void}
         */
        toggleTheme() {
            this.meta.theme = this.meta.theme === 'dark' ? 'light' : 'dark';
            document.documentElement.dataset.theme = this.meta.theme;
            localStorage.setItem('cme-theme', this.meta.theme);
        },

        /**
         * Returns whether any mutually exclusive workspace operation is currently in progress.
         * @returns {boolean}
         */
        get isWorkspaceBusy() {
            return Boolean(
                this.ui.scanning ||
                this.updater.installing ||
                this.updater.planning ||
                this.backups.restoring ||
                this.backups.creating ||
                this.ui.switchingPath ||
                this.ui.cleaning ||
                this.ui.isConfirming ||
                this.ui.isUnlinking
            );
        },

        /**
         * Cancels any pending scheduled drift-detection timer.
         * @returns {void}
         */
        clearDriftTimer() {
            if (this.ui.driftTimerId !== null && this.ui.driftTimerId !== undefined) {
                clearTimeout(this.ui.driftTimerId);
                this.ui.driftTimerId = null;
            }
        },

        /**
         * Schedules a single debounced drift check, clearing any previously pending timer.
         * @param {number} [delayMs=1000] - Delay in milliseconds before running `checkDrift()`.
         * @returns {void}
         */
        scheduleDriftCheck(delayMs = 1000) {
            this.clearDriftTimer();
            this.ui.driftTimerId = setTimeout(() => {
                this.ui.driftTimerId = null;
                this.checkDrift();
            }, delayMs);
        },

        /**
         * Runs an offline local scan in the background and flags `ui.driftDetected` if installed mods differ from cached state.
         * @returns {Promise<void>}
         */
        async checkDrift() {
            if (this.isWorkspaceBusy || !this.meta.sptVersion) return;

            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }

            const controller = new AbortController();
            const activePath = this.meta.sptPath;
            this.ui.localScanController = controller;
            try {
                const localData = await ApiService.fetchLocalScan(controller.signal);
                if (!localData || !localData.mods) return;
                if (this.meta.sptPath !== activePath || this.isWorkspaceBusy) return;

                const getModHash = (m) => {
                    return (m.localName || m.name || '') + (m.localVersion || '');
                };

                const localHash = localData.mods.map(getModHash).sort().join();
                const cachedHash = this.mods.map(getModHash).sort().join();

                if (localHash !== cachedHash) {
                    this.ui.driftDetected = true;
                }
            } catch (err) {
                if (err.name !== 'AbortError') {
                    console.error("Drift check failed:", err);
                }
            } finally {
                if (this.ui.localScanController === controller) {
                    this.ui.localScanController = null;
                }
            }
        },

        /**
         * Triggers a full Forge API scan via `/api/scan`, streaming SSE progress and updating `mods` and `misplacedMods`.
         * @returns {Promise<void>}
         */
        async handleScan() {
            if (this.isWorkspaceBusy || !this.meta.sptVersion) return;
            this.ui.scanning = true;
            this.ui.driftDetected = false;
            this.clearDriftTimer();

            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }

            this.selectedMod = null;
            this.selectedModIds = [];
            this.ui.lastSelectedKey = null;
            this.backups.inspectorItems = [];
            this.updater.planResults = [];
            this.updater.installResults = [];
            this.showToast('Scan started...', 'info');
            this.startLoader();
            try {
                const results = await ApiService.fetchScan();
                this.mods = results.mods || [];
                this.misplacedMods = this.normalizeMisplacedMods(results.misplacedMods || results.MisplacedMods);
                this.meta.lastScan = Date.now();
                this.showToast(`Scan complete. ${this.mods.length} entities analyzed.`, 'success');
            } catch (error) {
                this.showToast(`Scan failed: ${error.message}`, 'error');
            } finally {
                if (!this.updater.installing && !this.updater.planning) {
                    this.stopLoader();
                }
                this.ui.scanning = false;
            }
        },

        /**
         * Runs an offline local scan via `/api/local` and merges on-disk mod changes with cached Forge API metadata.
         * @returns {Promise<void>}
         */
        async handleLocalScan() {
            if (this.isWorkspaceBusy || !this.meta.sptVersion) return;
            this.ui.scanning = true;
            this.ui.driftDetected = false;
            this.clearDriftTimer();
            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }
            this.updater.planResults = [];
            this.updater.installResults = [];
            try {
                const localData = await ApiService.fetchLocalScan();
                const diskMods = (localData && (localData.mods || localData.Mods)) || [];
                const existingByFilePath = new Map();
                const existingByGuid = new Map();
                const existingByName = new Map();
                for (const m of (this.mods || [])) {
                    if (m.filePath) existingByFilePath.set(m.filePath.toLowerCase(), m);
                    if (m.localGuid && !existingByGuid.has(m.localGuid.toLowerCase())) {
                        existingByGuid.set(m.localGuid.toLowerCase(), m);
                    }
                    const keyName = (m.localName || m.name || '').toLowerCase();
                    if (keyName && !existingByName.has(keyName)) {
                        existingByName.set(keyName, m);
                    }
                }

                const oldKeyToNewKey = new Map();
                this.mods = diskMods.map(diskMod => {
                    const filePathKey = (diskMod.filePath || '').toLowerCase();
                    const guidKey = (diskMod.localGuid || '').toLowerCase();
                    const nameKey = (diskMod.localName || diskMod.name || '').toLowerCase();
                    const prev = (filePathKey && existingByFilePath.get(filePathKey))
                        || (guidKey && existingByGuid.get(guidKey))
                        || (nameKey && existingByName.get(nameKey));
                    if (!prev || (!prev.id && !prev.needsConfirmation)) {
                        if (prev) {
                            const prevKey = this.getModKey(prev);
                            const nextKey = this.getModKey(diskMod);
                            if (prevKey && nextKey) oldKeyToNewKey.set(prevKey, nextKey);
                        }
                        return diskMod;
                    }
                    const localVersion = diskMod.localVersion || prev.localVersion;
                    const versionChanged = Boolean(
                        diskMod.localVersion &&
                        prev.localVersion &&
                        compareSemVer(diskMod.localVersion, prev.localVersion) !== 0
                    );
                    let nextStatus = prev.status;
                    if (diskMod.status === 'Incompatible') {
                        nextStatus = 'Incompatible';
                    } else if (prev.needsConfirmation) {
                        nextStatus = diskMod.status || 'Unknown';
                    } else if (versionChanged) {
                        if (prev.latestVersion && prev.latestVersion !== 'Unknown') {
                            const cmp = compareSemVer(localVersion, prev.latestVersion);
                            if (cmp === 0) {
                                nextStatus = 'UpToDate';
                            } else if (cmp > 0) {
                                nextStatus = 'NewerInstalled';
                            } else {
                                nextStatus = (prev.blockReason || (prev.blockingMods && prev.blockingMods.length > 0))
                                    ? 'UpdateBlocked'
                                    : 'UpdateAvailable';
                            }
                        } else {
                            nextStatus = 'Unknown';
                        }
                    }
                    const clearCompatibleVersion = diskMod.status !== 'Incompatible' && (
                        prev.needsConfirmation ||
                        (versionChanged && ['UpToDate', 'NewerInstalled', 'Unknown'].includes(nextStatus))
                    );
                    const merged = {
                        ...prev,
                        localName: diskMod.localName || prev.localName,
                        localVersion,
                        localGuid: diskMod.localGuid || prev.localGuid,
                        filePath: diskMod.filePath !== undefined ? diskMod.filePath : prev.filePath,
                        pairedComponentPath: diskMod.pairedComponentPath !== undefined ? diskMod.pairedComponentPath : prev.pairedComponentPath,
                        alternateGuids: diskMod.alternateGuids !== undefined ? diskMod.alternateGuids : prev.alternateGuids,
                        localDirectory: diskMod.localDirectory !== undefined ? diskMod.localDirectory : prev.localDirectory,
                        localSptVersion: diskMod.localSptVersion !== undefined ? diskMod.localSptVersion : prev.localSptVersion,
                        author: diskMod.author || prev.author,
                        isServerMod: diskMod.isServerMod,
                        isPaired: diskMod.isPaired,
                        hasWarnings: diskMod.hasWarnings,
                        loadWarnings: diskMod.loadWarnings,
                        isDuplicate: diskMod.isDuplicate,
                        sourceCodeUrl: diskMod.sourceCodeUrl || prev.sourceCodeUrl,
                        status: nextStatus,
                        isIgnored: versionChanged ? false : prev.isIgnored,
                        ignoreSource: versionChanged ? null : prev.ignoreSource,
                        addedDependencies: versionChanged ? null : prev.addedDependencies,
                        removedDependencies: versionChanged ? null : prev.removedDependencies,
                        incompatibilityReason: diskMod.status === 'Incompatible'
                            ? (diskMod.incompatibilityReason || prev.incompatibilityReason)
                            : ((prev.needsConfirmation || versionChanged) ? null : prev.incompatibilityReason),
                        compatibleVersion: diskMod.status === 'Incompatible'
                            ? (diskMod.compatibleVersion || prev.compatibleVersion)
                            : (clearCompatibleVersion ? null : prev.compatibleVersion)
                    };
                    const prevKey = this.getModKey(prev);
                    const nextKey = this.getModKey(merged);
                    if (prevKey && nextKey) {
                        oldKeyToNewKey.set(prevKey, nextKey);
                    }
                    return merged;
                });

                const validKeys = new Set(this.mods.map(m => this.getModKey(m)).filter(Boolean));
                if (Array.isArray(this.selectedModIds) && this.selectedModIds.length > 0) {
                    const nextSelected = new Set();
                    for (const key of this.selectedModIds) {
                        const remapped = oldKeyToNewKey.get(key) || key;
                        if (validKeys.has(remapped)) {
                            nextSelected.add(remapped);
                        }
                    }
                    this.selectedModIds = Array.from(nextSelected);
                }

                this.misplacedMods = this.normalizeMisplacedMods(localData.misplacedMods || localData.MisplacedMods);
                if (this.selectedMod) {
                    const selKey = this.getModKey(this.selectedMod);
                    const remappedSelKey = oldKeyToNewKey.get(selKey) || selKey;
                    const selGuid = (this.selectedMod.localGuid || '').toLowerCase();
                    const selName = (this.selectedMod.localName || this.selectedMod.name || '').toLowerCase();
                    this.selectedMod = this.mods.find(m => remappedSelKey && this.getModKey(m) === remappedSelKey)
                        || this.mods.find(m => selKey && this.getModKey(m) === selKey)
                        || this.mods.find(m =>
                            (selGuid && (m.localGuid || '').toLowerCase() === selGuid) ||
                            (selName && ((m.localName || m.name || '').toLowerCase() === selName))
                        )
                        || null;
                    if (!this.selectedMod) {
                        this.backups.inspectorItems = [];
                    }
                    if (typeof this.ensureValidInspectorTab === 'function') {
                        this.ensureValidInspectorTab();
                    }
                    if (this.selectedMod && this.ui.inspectorTab === 'backups' && typeof this.loadInspectorBackups === 'function') {
                        this.loadInspectorBackups(this.selectedMod);
                    }
                }
                this.meta.lastScan = Date.now();
                this.showToast(`Local offline scan complete. ${this.mods.length} mods reconciled on disk.`, 'success');
            } catch (error) {
                this.showToast(`Local scan failed: ${error.message}`, 'error');
            } finally {
                this.ui.scanning = false;
            }
        },

        /**
         * Opens the `/api/scan/progress` SSE progress stream for the active operation.
         * @returns {void}
         */
        startLoader() {
            subscribeScanProgress(this);
        },

        /**
         * Closes the active SSE progress stream and marks progress complete.
         * @returns {void}
         */
        stopLoader() {
            stopScanProgress(this);
        },

        /**
         * Formats the elapsed time since the last completed scan.
         * @returns {string}
         */
        formatTimeAgo() {
            if (!this.meta.lastScan) return 'Never';
            const seconds = Math.floor((this.ui.currentTime - this.meta.lastScan) / 1000);
            if (seconds > 59) return `${Math.floor(seconds / 60)}m ago`;
            if (seconds > 10) return `${seconds}s ago`;
            return 'Just now';
        },

        /**
         * Queues a toast notification with optional auto-dismiss duration and action callback.
         * @param {string} message - Toast text to display.
         * @param {'info'|'success'|'warning'|'error'} [type='info'] - Visual severity style.
         * @param {{duration?: number, actionLabel?: string|null, onAction?: (() => void)|null}} [options={}] - Optional timing and action button config.
         * @returns {void}
         */
        showToast(message, type = 'info', options = {}) {
            this.ui.toastIdCounter++;
            const id = this.ui.toastIdCounter;
            const duration = options.duration || (options.actionLabel ? 6000 : 3000);
            this.ui.toasts.push({
                id,
                message,
                type,
                show: true,
                duration,
                actionLabel: options.actionLabel || null,
                onAction: options.onAction || null
            });
        },

        /**
         * Dismisses a toast and invokes its attached action callback, if present.
         * @param {{id: number, show: boolean, onAction?: (() => void)|null}|null} toast - Toast item whose action was clicked.
         * @returns {void}
         */
        handleToastAction(toast) {
            if (!toast) return;
            const fn = toast.onAction;
            toast.show = false;
            this.ui.toasts = this.ui.toasts.filter(t => t.id !== toast.id);
            if (typeof fn === 'function') {
                fn();
            }
        },

        /**
         * Normalizes a backend `MisplacedModReportDto` or legacy array into flat UI display items,
         * preserving directory vs. file semantics via precomputed `openFolderPath` (`M19B`).
         * @param {import('./types.js').MisplacedModReportDto|Array<Object>|null|undefined} raw - Raw misplaced-mod payload.
         * @returns {Array<{foundPath: string, openFolderPath: string, isDirectory: boolean, reason: string, suggestedPath: string, modsLabel: string}>}
         */
        normalizeMisplacedMods(raw) {
            if (!raw) return [];
            if (Array.isArray(raw)) {
                return raw.map(item => {
                    const isDirectory = Boolean(item.isDirectory || item.directory);
                    const foundPath = item.directory || item.foundPath || item.filePath || '';
                    const openFolderPath = item.openFolderPath || (isDirectory ? foundPath : getParentDirectory(foundPath));
                    return {
                        foundPath,
                        openFolderPath,
                        isDirectory,
                        reason: item.reason || (item.isServerMod !== undefined ? (item.isServerMod ? 'Server mod found in client folder (BepInEx/plugins)' : 'Client mod found in server folder (SPT/user/mods)') : 'Misplaced mod file'),
                        suggestedPath: item.suggestedPath || (item.isServerMod !== undefined ? (item.isServerMod ? 'SPT/user/mods' : 'BepInEx/plugins') : ''),
                        modsLabel: item.modsLabel || (item.name ? (item.version ? `${item.name} (v${item.version})` : item.name) : '')
                    };
                });
            }
            const items = [];
            if (Array.isArray(raw.wrongFolder)) {
                for (const m of raw.wrongFolder) {
                    const foundPath = m.filePath || m.foundPath || '';
                    items.push({
                        foundPath,
                        openFolderPath: m.openFolderPath || getParentDirectory(foundPath),
                        isDirectory: false,
                        reason: m.reason || (m.isServerMod ? 'Server mod found in client folder (BepInEx/plugins)' : 'Client mod found in server folder (SPT/user/mods)'),
                        suggestedPath: m.suggestedPath || (m.isServerMod ? 'SPT/user/mods' : 'BepInEx/plugins'),
                        modsLabel: m.name ? (m.version ? `${m.name} (v${m.version})` : m.name) : ''
                    });
                }
            }
            if (Array.isArray(raw.crossInstalled)) {
                for (const d of raw.crossInstalled) {
                    const foundPath = d.directory || d.foundPath || '';
                    items.push({
                        foundPath,
                        openFolderPath: d.openFolderPath || foundPath,
                        isDirectory: true,
                        reason: d.reason || (d.ambiguous ? 'Unrelated mods share one folder' : 'Mods nested inside another mod folder'),
                        suggestedPath: d.suggestedPath || (d.ambiguous ? 'Separate into dedicated folders' : 'Move into its own folder under BepInEx/plugins'),
                        modsLabel: Array.isArray(d.mods) && d.mods.length > 0 ? d.mods.map(m => m.name ? (m.version ? `${m.name} (v${m.version})` : m.name) : (m.filePath || '')).filter(Boolean).join(', ') : ''
                    });
                }
            }
            return items;
        },

        /**
         * Opens the settings modal and loads normalized settings and confirmed matches from the backend.
         * @returns {Promise<void>}
         */
        async showSettingsDashboard() {
            this.ui.lastFocus = typeof this.captureModalReturnFocus === 'function'
                ? this.captureModalReturnFocus()
                : document.activeElement;
            this.ui.showSettingsModal = true;
            this.ui.loadingSettings = true;
            if (typeof this.focusActiveModal === 'function') {
                this.focusActiveModal();
            }
            try {
                this.settings = normalizeSettings(await ApiService.fetchSettings());
                await this.loadConfirmedMatches();
            } catch (e) {
                this.showToast(`Error loading settings: ${e.message}`, 'error');
                this.settings = null;
            } finally {
                this.ui.loadingSettings = false;
            }
        },

        /**
         * Saves the current `settings` object to `/api/settings` and closes modals on success.
         * @param {Event} [btnEvent] - Optional button click event for loading indicator styling.
         * @returns {Promise<void>}
         */
        async saveSettings(btnEvent) {
            if (this.ui.savingSettings) return;
            const btnEl = btnEvent?.currentTarget || btnEvent?.target?.closest?.('button') || btnEvent?.target || null;
            this.ui.savingSettings = true;
            if (btnEl?.classList) btnEl.classList.add('is-loading');
            try {
                await ApiService.saveSettings(this.settings);
                this.closeModals();
                this.showToast('Settings saved! A restart may be required.', 'success');
            } catch (e) {
                this.showToast(`Error saving settings: ${e.message}`, 'error');
            } finally {
                this.ui.savingSettings = false;
                if (btnEl?.classList) btnEl.classList.remove('is-loading');
            }
        },

        /**
         * Persists the user's community ignore-list opt-in choice and triggers a rescan when enabled or deferred.
         * @param {boolean} useCommunityList - Whether to enable the community ignore list.
         * @param {Event} [btnEvent] - Optional button click event for loading indicator styling.
         * @returns {Promise<void>}
         */
        async setupCommunityList(useCommunityList, btnEvent) {
            const btnEl = btnEvent?.currentTarget || btnEvent?.target;
            if (btnEl) btnEl.classList.add('is-loading');
            try {
                if (!this.settings) this.settings = normalizeSettings(await ApiService.fetchSettings());
                if (!this.settings.IgnoredUpdateOptions) this.settings.IgnoredUpdateOptions = {};
                this.settings.IgnoredUpdateOptions.UseCommunityList = useCommunityList;
                await ApiService.saveSettings(this.settings);
                const shouldScan = Boolean(useCommunityList || this.ui.pendingInitialScan);
                this.ui.pendingInitialScan = false;
                this.ui.showCommunityListModal = false;
                if (this.ui.lastFocus) {
                    this.ui.lastFocus.focus();
                    this.ui.lastFocus = null;
                }
                this.showToast('Community list preference saved.', 'success');
                if (shouldScan && this.meta.sptVersion) {
                    this.handleScan();
                }
            } catch (e) {
                this.showToast(`Error saving settings: ${e.message}`, 'error');
            } finally {
                if (btnEl) btnEl.classList.remove('is-loading');
            }
        },

        /**
         * Persists `UseCommunityList = false` when the first-run modal is dismissed via backdrop, Escape, or close button,
         * and triggers any deferred cold-start scan.
         * @param {boolean} [hadPendingScan=false] - Whether an initial cold-start scan was deferred for the modal.
         * @returns {Promise<void>}
         */
        async dismissCommunityListModal(hadPendingScan = false) {
            try {
                if (!this.settings) this.settings = normalizeSettings(await ApiService.fetchSettings());
                if (!this.settings.IgnoredUpdateOptions) this.settings.IgnoredUpdateOptions = {};
                if (this.settings.IgnoredUpdateOptions.UseCommunityList == null) {
                    this.settings.IgnoredUpdateOptions.UseCommunityList = false;
                    await ApiService.saveSettings(this.settings);
                }
            } catch (e) {
                console.error('Failed to persist dismissed community list preference:', e);
            } finally {
                if (hadPendingScan && this.meta.sptVersion && !this.ui.scanning) {
                    this.handleScan();
                }
            }
        }
    };

    const target = { ...state };

    const sources = [
        coreMethods,
        filterMethods,
        inspectorMethods,
        updaterMethods,
        backupsMethods,
        exporterMethods
    ];

    for (const source of sources) {
        Object.defineProperties(target, Object.getOwnPropertyDescriptors(source));
    }

    return target;
}

// Register modManager with Alpine.js
function registerAlpineComponent() {
    if (typeof window !== 'undefined' && window.Alpine) {
        window.Alpine.data('modManager', () => createModManager());
    }
}

if (typeof document !== 'undefined') {
    document.addEventListener('alpine:init', () => {
        if (typeof Alpine !== 'undefined') {
            Alpine.data('modManager', () => createModManager());
        } else if (typeof window !== 'undefined' && window.Alpine) {
            window.Alpine.data('modManager', () => createModManager());
        }
    });
}

registerAlpineComponent();
