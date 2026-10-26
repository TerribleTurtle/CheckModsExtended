/**
 * State Store module.
 * Provides default initial state for the modManager Alpine component.
 */

/**
 * Creates a fresh initial state object for modManager.
 * @returns {Object}
 */
export function createInitialState() {
    return {
        mods: [],
        misplacedMods: [],
        filters: {
            search: '',
            status: 'all',
            type: 'all',
            scope: 'all'
        },
        sort: {
            column: 'status',
            direction: 'asc'
        },
        ui: {
            scanning: false,
            initialLoading: true,
            driftDetected: false,
            showMisplacedDetails: false,
            keyboardFocusedGuid: null,
            localScanController: null,
            selectedIds: new Set(),
            lastFocus: null,
            showIgnoreModal: false,
            showSettingsModal: false,
            showCommunityListModal: false,
            showConfirmModal: false,
            isConfirming: false,
            confirmingAction: null,
            isUnlinking: false,
            loadingIgnores: false,
            loadingSettings: false,
            isScrolledToBottom: false,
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
            discordReportMarkdown: '',
            showDiscordModal: false,
            showDiagnosticsModal: false,
            diagOutputPath: '',
            diagExporting: false,
            lastDiagArchivePath: '',
            ignoreSourceFilter: 'all',
            ignoreSearch: ''
        },
        meta: {
            sptVersion: null,
            sptPath: null,
            appVersion: null,
            appUpdateAvailable: false,
            lastScan: null,
            theme: (typeof localStorage !== 'undefined' ? localStorage.getItem('cme-theme') : null) || 'dark'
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
            restoring: false,
            creating: false,
            items: []
        },
        ignores: [],
        confirmedMatches: [],
        settings: null,
        selectedMod: null,
        confirmTarget: null,
        loaderProgress: 0,
        loaderText: '> Initiating workspace scan…',
        loaderEventSource: null,
        filteredMods: []
    };
}
