/**
 * State Store module.
 * Provides default initial state for the modManager Alpine component.
 */

/**
 * @typedef {Object} ModManagerState
 * @property {import('../types.js').ModDto[]} mods - All mods from the latest scan or cache.
 * @property {Array<{foundPath: string, openFolderPath: string, isDirectory: boolean, reason: string, suggestedPath: string, modsLabel: string}>} misplacedMods - Normalized misplaced/cross-installed mod entries.
 * @property {{search: string, status: string, type: string}} filters - Active table search, status, and type filters.
 * @property {{column: string, direction: string}} sort - Active table sort column and direction.
 * @property {Object} ui - Transient UI flags, modals, toasts, and telemetry fields.
 * @property {{sptVersion: string|null, sptPath: string|null, appVersion: string|null, appUpdateAvailable: boolean, lastScan: number|null, theme: string}} meta - Application and SPT installation metadata.
 * @property {string[]} selectedModIds - Keys of mods selected for batch operations.
 * @property {{planning: boolean, installing: boolean, planResults: import('../types.js').ModInstallResult[], installResults: import('../types.js').ModInstallResult[], componentFilter: string, keepExtraFiles: boolean, createBackup: boolean}} updater - Mod updater workflow state.
 * @property {{loading: boolean, modalLoading: boolean, inspectorLoading: boolean, restoring: boolean, creating: boolean, modalItems: import('../types.js').ModBackupEntry[], inspectorItems: import('../types.js').ModBackupEntry[]}} backups - Scoped backup inventory and operation state for the global modal and docked inspector.
 * @property {Array<import('../types.js').IgnoredUpdate & {id: number, sourceLabel: string}>} ignores - Loaded ignore entries normalized for the modal.
 * @property {import('../types.js').ConfirmedMatchDto[]} confirmedMatches - Persisted user-confirmed mod matches.
 * @property {Record<string, any>|null} settings - Normalized persisted settings JSON.
 * @property {import('../types.js').ModDto|null} selectedMod - Mod currently displayed in the docked inspector.
 * @property {number} loaderProgress - Current progress bar percentage (0–100).
 * @property {number} loaderPhase - Numeric progress phase bucket (0–3).
 * @property {number} loaderRunId - Monotonic run identifier from SSE `ScanProgress.runId`.
 * @property {string} loaderText - Current progress status line.
 * @property {EventSource|null} loaderEventSource - Active SSE connection for `/api/scan/progress`.
 * @property {import('../types.js').ModDto[]} filteredMods - Filtered and sorted subset of `mods` rendered in the table.
 */

/**
 * Resolves the initial UI theme from `localStorage`, falling back to OS `prefers-color-scheme`.
 * @returns {'dark'|'light'}
 */
function getInitialTheme() {
    const saved = typeof localStorage !== 'undefined' ? localStorage.getItem('cme-theme') : null;
    if (saved === 'light' || saved === 'dark') {
        return saved;
    }
    if (typeof window !== 'undefined' && typeof window.matchMedia === 'function') {
        return window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
    }
    return 'dark';
}

/**
 * Creates a fresh initial state object for `modManager`.
 * @returns {ModManagerState}
 */
export function createInitialState() {
    return {
        mods: [],
        misplacedMods: [],
        filters: {
            search: '',
            status: 'all',
            type: 'all'
        },
        sort: {
            column: 'status',
            direction: 'asc'
        },
        ui: {
            scanning: false,
            switchingPath: false,
            cleaning: false,
            savingSettings: false,
            ignoringMod: false,
            bulkIgnoring: false,
            initialLoading: true,
            pendingInitialScan: false,
            driftDetected: false,
            driftTimerId: null,
            showMisplacedDetails: false,
            keyboardFocusedKey: null,
            lastSelectedKey: null,
            localScanController: null,
            lastFocus: null,
            showIgnoreModal: false,
            showSettingsModal: false,
            showCommunityListModal: false,
            showShortcutsModal: false,
            confirmDialog: {
                open: false,
                title: '',
                message: '',
                detail: '',
                confirmLabel: 'Confirm',
                confirmVariant: 'primary',
                onConfirm: null,
                lastFocus: null
            },
            isConfirming: false,
            confirmingAction: null,
            isUnlinking: false,
            loadingIgnores: false,
            loadingSettings: false,
            toasts: [],
            toastIdCounter: 0,
            currentTime: Date.now(),
            // Telemetry & new Phase 1/2 UI fields
            scanPhase: null,
            scanCurrent: null,
            scanTotal: null,
            scanActiveItem: null,
            isRateLimited: false,
            rateLimitRetrySeconds: null,
            inspectorTab: 'overview',
            pathInput: '',
            pickingFolder: false,
            savedSptPaths: [],
            backupsModalOpen: false,
            updateModalOpen: false,
            showPathSwitcher: false,
            showToolsMenu: false,
            discordReportMarkdown: '',
            showDiscordModal: false,
            showDiagnosticsModal: false,
            diagOutputPath: '',
            diagExporting: false,
            lastDiagArchivePath: '',
            ignoreSourceFilter: 'all',
            ignoreSearch: '',
            backupSearch: ''
        },
        meta: {
            sptVersion: null,
            sptPath: null,
            appVersion: null,
            appUpdateAvailable: false,
            lastScan: null,
            theme: getInitialTheme()
        },
        selectedModIds: [],
        updater: {
            planning: false,
            installing: false,
            planResults: [],
            installResults: [],
            componentFilter: 'all',
            keepExtraFiles: false,
            createBackup: true
        },
        backups: {
            loading: false,
            modalLoading: false,
            inspectorLoading: false,
            restoring: false,
            creating: false,
            modalItems: [],
            inspectorItems: []
        },
        ignores: [],
        confirmedMatches: [],
        settings: null,
        selectedMod: null,
        loaderProgress: 0,
        loaderPhase: 0,
        loaderRunId: 0,
        loaderText: '> Initiating workspace scan…',
        loaderEventSource: null,
        filteredMods: []
    };
}
