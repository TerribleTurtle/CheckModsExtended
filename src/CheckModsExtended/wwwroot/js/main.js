import { fetchStatus, fetchScan, fetchCache, fetchLocalScan, ignoreMod, unignoreMod, systemOpen, fetchIgnores, fetchSettings, saveSettings, confirmModMatch } from './api.js';


document.addEventListener('alpine:init', () => {
    /**
     * @typedef {Object} ModManagerData
     */
    Alpine.data('modManager', () => ({
        mods: [],
        misplacedMods: [],
        filters: { search: '', status: 'all' },
        sort: { column: 'status', direction: 'asc' },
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
            loadingIgnores: false,
            loadingSettings: false,
            isScrolledToBottom: false,
            toasts: [],
            toastIdCounter: 0,
            currentTime: Date.now()
        },
        meta: {
            sptVersion: null,
            appVersion: null,
            appUpdateAvailable: false,
            lastScan: null,
            theme: localStorage.getItem('cme-theme') || 'dark'
        },
        ignores: [],
        settings: null,
        selectedMod: null,
        confirmTarget: null,
        loaderProgress: 0,
        loaderText: '> Initiating workspace scan…',
        loaderEventSource: null,
        filteredMods: [],

        updateFilteredMods() {
            // Why: We filter and sort the full mods array locally
            if (this.filters.status === 'unknown' && this.mods.length > 0 && this.unknownMods.length === 0) {
                this.filters.status = 'all';
                localStorage.setItem('cme-filter-status', 'all');
            }
            let res = this.mods.filter(mod => {
                if (this.filters.search) {
                    const query = this.filters.search.toLowerCase();
                    const matchName = mod.name && mod.name.toLowerCase().includes(query);
                    const matchAuthor = mod.author && mod.author.toLowerCase().includes(query);
                    let matchCandidateName = false;
                    let matchCandidateAuthor = false;
                    if (mod.needsConfirmation) {
                        matchCandidateName = mod.candidateApiName && mod.candidateApiName.toLowerCase().includes(query);
                        matchCandidateAuthor = mod.candidateApiAuthor && mod.candidateApiAuthor.toLowerCase().includes(query);
                    }
                    if (!matchName && !matchAuthor && !matchCandidateName && !matchCandidateAuthor) return false;
                }
                if (this.filters.status !== 'all') {
                    if (this.filters.status === 'ignored') return mod.isIgnored === true;
                    if (mod.isIgnored) return false;
                    if (this.filters.status === 'ok') return mod.status === 'UpToDate' || mod.status === 'NewerInstalled';
                    if (this.filters.status === 'attention') return mod.needsConfirmation || ['UpdateAvailable', 'UpdateBlocked', 'Incompatible'].includes(mod.status);
                    if (this.filters.status === 'unknown') return !mod.needsConfirmation && ['Unknown', 'NoVersionsFound', 'Error'].includes(mod.status);
                }
                return true;
            });
            
            res.sort((a, b) => {
                let valA, valB;
                if (this.sort.column === 'name') {
                    valA = (a.name || '').toLowerCase();
                    valB = (b.name || '').toLowerCase();
                } else if (this.sort.column === 'status') {
                    if (a.isIgnored && !b.isIgnored) return this.sort.direction === 'asc' ? 1 : -1;
                    if (!a.isIgnored && b.isIgnored) return this.sort.direction === 'asc' ? -1 : 1;
                    const order = { 'UpdateAvailable': 0, 'NeedsConfirmation': 1, 'UpdateBlocked': 2, 'Incompatible': 3, 'Error': 4, 'NoVersionsFound': 5, 'NewerInstalled': 6, 'UpToDate': 7, 'Unknown': 8 };
                    const getOrder = (m) => m.needsConfirmation ? order['NeedsConfirmation'] : (order[m.status] !== undefined ? order[m.status] : 9);
                    valA = getOrder(a);
                    valB = getOrder(b);
                } else if (this.sort.column === 'version') {
                    const parseVer = v => (v || '').split('-')[0].split('.').map(n => parseInt(n) || 0);
                    const pA = parseVer(a.localVersion);
                    const pB = parseVer(b.localVersion);
                    const len = Math.max(pA.length, pB.length);
                    let cmp = 0;
                    for (let i = 0; i < len; i++) {
                        const nA = pA[i] || 0;
                        const nB = pB[i] || 0;
                        if (nA > nB) { cmp = 1; break; }
                        if (nA < nB) { cmp = -1; break; }
                    }
                    return this.sort.direction === 'asc' ? cmp : -cmp;
                } else if (this.sort.column === 'type') {
                    if (this.sort.direction === 'asc' || this.sort.direction === 'paired') {
                        valA = a.isPaired ? 2 : (a.isServerMod ? 1 : 0);
                        valB = b.isPaired ? 2 : (b.isServerMod ? 1 : 0);
                    } else {
                        valA = a.isPaired ? 0 : (a.isServerMod ? 2 : 1);
                        valB = b.isPaired ? 0 : (b.isServerMod ? 2 : 1);
                    }
                } else {
                    valA = ''; valB = '';
                }
                
                if (valA < valB) return this.sort.direction === 'asc' ? -1 : 1;
                if (valA > valB) return this.sort.direction === 'asc' ? 1 : -1;
                
                const nameA = (a.name || '').toLowerCase();
                const nameB = (b.name || '').toLowerCase();
                if (nameA < nameB) return -1;
                if (nameA > nameB) return 1;
                return 0;
            });
            this.filteredMods = res;
        },

        normalizeMisplacedMods(raw) {
            if (!raw) return [];
            if (Array.isArray(raw)) {
                return raw.map(item => ({
                    foundPath: item.foundPath || item.filePath || '',
                    reason: item.reason || (item.isServerMod !== undefined ? (item.isServerMod ? 'Server mod found in client folder (BepInEx/plugins)' : 'Client mod found in server folder (SPT/user/mods)') : 'Misplaced mod file'),
                    suggestedPath: item.suggestedPath || (item.isServerMod !== undefined ? (item.isServerMod ? 'SPT/user/mods' : 'BepInEx/plugins') : ''),
                    modsLabel: item.modsLabel || (item.name ? (item.version ? `${item.name} (v${item.version})` : item.name) : '')
                }));
            }
            const items = [];
            if (Array.isArray(raw.wrongFolder)) {
                for (const m of raw.wrongFolder) {
                    items.push({
                        foundPath: m.filePath || m.foundPath || '',
                        reason: m.reason || (m.isServerMod ? 'Server mod found in client folder (BepInEx/plugins)' : 'Client mod found in server folder (SPT/user/mods)'),
                        suggestedPath: m.suggestedPath || (m.isServerMod ? 'SPT/user/mods' : 'BepInEx/plugins'),
                        modsLabel: m.name ? (m.version ? `${m.name} (v${m.version})` : m.name) : ''
                    });
                }
            }
            if (Array.isArray(raw.crossInstalled)) {
                for (const d of raw.crossInstalled) {
                    items.push({
                        foundPath: d.directory || d.foundPath || '',
                        reason: d.reason || (d.ambiguous ? 'Unrelated mods share one folder' : 'Mods nested inside another mod folder'),
                        suggestedPath: d.suggestedPath || (d.ambiguous ? 'Separate into dedicated folders' : 'Move into its own folder under BepInEx/plugins'),
                        modsLabel: Array.isArray(d.mods) && d.mods.length > 0 ? d.mods.map(m => m.name ? (m.version ? `${m.name} (v${m.version})` : m.name) : (m.filePath || '')).filter(Boolean).join(', ') : ''
                    });
                }
            }
            return items;
        },
        get activeMods() { return this.mods.filter(m => !m.isIgnored); },
        get ignoredMods() { return this.mods.filter(m => m.isIgnored); },
        get updatesAvailable() { return this.activeMods.filter(m => m.status === 'UpdateAvailable'); },
        get updatesBlocked() { return this.activeMods.filter(m => m.status === 'UpdateBlocked'); },
        get incompatibleMods() { return this.activeMods.filter(m => m.status === 'Incompatible'); },
        get needsConfirmationMods() { return this.activeMods.filter(m => m.needsConfirmation); },
        get unknownMods() { return this.activeMods.filter(m => !m.needsConfirmation && ['Unknown', 'NoVersionsFound', 'Error'].includes(m.status)); },
        get attentionMods() { return this.activeMods.filter(m => m.needsConfirmation || ['UpdateAvailable', 'UpdateBlocked', 'Incompatible'].includes(m.status)); },
        get upToDateMods() { return this.activeMods.filter(m => ['UpToDate', 'NewerInstalled'].includes(m.status)); },
        get downloadableUpdates() { return this.updatesAvailable.filter(m => m.downloadUrl); },
        get pageUpdates() { return this.updatesAvailable.filter(m => m.modUrl); },
        get selectedMods() { return this.mods.filter(m => this.isSelected(m)); },
        get isAllSelected() { return this.filteredMods.length > 0 && this.filteredMods.every(m => this.isSelected(m)); },
        get isIndeterminate() { return this.filteredMods.some(m => this.isSelected(m)) && !this.isAllSelected; },
        get documentTitle() {
            const outdatedCount = this.updatesAvailable.length + this.updatesBlocked.length;
            return outdatedCount > 0 ? `(${outdatedCount} outdated) Check Mods Extended` : "CheckModsExtended // MANAGER";
        },

        init() {
            this.$watch('mods', () => this.updateFilteredMods());
            this.$watch('filters.search', () => this.updateFilteredMods());
            this.$watch('filters.status', () => this.updateFilteredMods());
            this.$watch('sort.column', () => this.updateFilteredMods());
            this.$watch('sort.direction', () => this.updateFilteredMods());

            document.documentElement.dataset.theme = this.meta.theme;
            const savedFilter = localStorage.getItem('cme-filter-status');
            if (savedFilter) this.filters.status = savedFilter;
            const savedSortCol = localStorage.getItem('cme-sort-column');
            const savedSortDir = localStorage.getItem('cme-sort-direction');
            if (savedSortCol) this.sort.column = savedSortCol;
            if (savedSortDir) this.sort.direction = savedSortDir;

            fetchStatus().then(data => {
                if (data && data.version) this.meta.appVersion = data.version;
                if (data && data.sptVersion) this.meta.sptVersion = data.sptVersion;
                if (data && data.appUpdateAvailable !== undefined) this.meta.appUpdateAvailable = data.appUpdateAvailable;
            }).finally(async () => {
                try {
                    this.settings = await fetchSettings();
                    if (!this.settings.IgnoredUpdateOptions) this.settings.IgnoredUpdateOptions = {};
                    if (this.settings.IgnoredUpdateOptions.RemoteUrl && this.settings.IgnoredUpdateOptions.UseCommunityList == null) {
                        this.ui.showCommunityListModal = true;
                    }
                } catch (e) {
                    console.error("Failed to fetch settings on init:", e);
                }

                const cacheData = await fetchCache();
                const responseData = cacheData?.response || cacheData?.Response;
                const cachedAt = cacheData?.cachedAtUtc || cacheData?.CachedAtUtc;
                if (cacheData && responseData) {
                    this.mods = responseData.mods || responseData.Mods || [];
                    const cachedMisplaced = responseData.misplacedMods || responseData.MisplacedMods || cacheData?.lastScanResult?.misplacedMods || cacheData?.misplacedMods;
                    this.misplacedMods = this.normalizeMisplacedMods(cachedMisplaced);
                    this.meta.lastScan = new Date(cachedAt).getTime();
                    
                    const urlParams = new URLSearchParams(window.location.search);
                    if (urlParams.has('cli')) {
                        window.history.replaceState({}, document.title, window.location.pathname);
                    } else {
                        // Check if cache is older than 24 hours (86,400,000 ms)
                        const cacheAge = Date.now() - this.meta.lastScan;
                        if (cacheAge > 86400000) {
                            this.showToast("Your scan data is older than 24 hours. A fresh scan is recommended.", "warning");
                        }
                        
                        // Run lightweight drift detection
                        setTimeout(() => this.checkDrift(), 1000);
                    }
                } else {
                    this.handleScan();
                }
                this.ui.initialLoading = false;
            });

            setInterval(() => {
                this.ui.currentTime = Date.now();
            }, 10000);
        },

        toggleTheme() {
            this.meta.theme = this.meta.theme === 'dark' ? 'light' : 'dark';
            document.documentElement.dataset.theme = this.meta.theme;
            localStorage.setItem('cme-theme', this.meta.theme);
        },

        setFilter(status) {
            this.filters.status = status;
            localStorage.setItem('cme-filter-status', status);
            this.ui.selectedIds.clear();
        },

        clearFilters() {
            this.filters.search = '';
            this.setFilter('all');
        },

        setSort(column) {
            if (this.sort.column === column) {
                if (this.sort.direction === 'asc') this.sort.direction = 'desc';
                else if (this.sort.direction === 'desc' && column === 'type') this.sort.direction = 'paired';
                else {
                    this.sort.column = column === 'status' ? 'name' : 'status';
                    this.sort.direction = 'asc';
                }
            } else {
                this.sort.column = column;
                this.sort.direction = 'asc';
            }
            localStorage.setItem('cme-sort-column', this.sort.column);
            localStorage.setItem('cme-sort-direction', this.sort.direction);
        },

        getModKey(mod) {
            if (!mod) return '';
            return mod.localGuid || String(mod.id);
        },

        isSelected(mod) {
            if (!mod) return false;
            return this.ui.selectedIds.has(this.getModKey(mod));
        },

        toggleSelect(modOrId, event) {
            let key;
            if (typeof modOrId === 'object' && modOrId !== null) {
                key = this.getModKey(modOrId);
            } else {
                const found = this.mods.find(m => String(m.id) === String(modOrId) || m.localGuid === modOrId);
                key = found ? this.getModKey(found) : String(modOrId);
            }
            if (this.ui.selectedIds.has(key)) this.ui.selectedIds.delete(key);
            else this.ui.selectedIds.add(key);
        },

        toggleSelectAll() {
            if (this.isAllSelected) {
                this.filteredMods.forEach(m => this.ui.selectedIds.delete(this.getModKey(m)));
            } else {
                this.filteredMods.forEach(m => this.ui.selectedIds.add(this.getModKey(m)));
            }
        },

        selectMod(mod) {
            this.selectedMod = mod;
            this.ui.keyboardFocusedGuid = null;
        },


        async checkDrift() {
            // Why: Runs a lightweight hash check to see if local mods changed
            if (this.ui.scanning) return;
            
            this.ui.localScanController = new AbortController();
            try {
                const localData = await fetchLocalScan(this.ui.localScanController.signal);
                if (!localData || !localData.mods) return;
                
                // Diff by ID/Name + Version
                const getModHash = (m) => {
                    return m.localName + m.localVersion;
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
                this.ui.localScanController = null;
            }
        },

        async handleScan() {
            if (this.ui.scanning) return;
            this.ui.scanning = true;
            this.ui.driftDetected = false;
            
            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }
            
            this.selectedMod = null;
            this.showToast('Scan started...', 'info');
            this.startLoader();
            try {
                const results = await fetchScan();
                this.mods = results.mods || [];
                this.misplacedMods = this.normalizeMisplacedMods(results.misplacedMods || results.MisplacedMods);
                this.meta.lastScan = Date.now();
                this.showToast(`Scan complete. ${this.mods.length} entities analyzed.`, 'success');
            } catch (error) {
                this.showToast(`Scan failed: ${error.message}`, 'error');
            } finally {
                this.stopLoader();
                this.ui.scanning = false;
            }
        },

        startLoader() {
            this.loaderProgress = 2;
            this.loaderPhase = 0;
            this._lastRawProgress = 0;
            this.loaderText = '> Initiating workspace scan…';
            this.loaderEventSource = new EventSource('/api/scan/progress');
            this.loaderEventSource.onmessage = (event) => {
                try {
                    const data = JSON.parse(event.data);
                    const text = data.text !== undefined ? data.text : data.Text;
                    const rawProgress = data.progress !== undefined ? data.progress : data.Progress;
                    let targetProgress = this.loaderProgress;
                    
                    if (text !== undefined && text !== '') {
                        this.loaderText = text;
                        const lowerText = text.toLowerCase();
                        if (lowerText.includes('rate limit')) {
                            // Keep current phase & progress steady while showing rate-limit cooldown status
                        } else if (lowerText.includes('validating spt') || lowerText.includes('checking for spt')) {
                            this.loaderPhase = 0;
                            targetProgress = Math.max(targetProgress, 5);
                        } else if (lowerText.includes('loading mods') || lowerText.includes('scanning') || lowerText.includes('reconciling')) {
                            this.loaderPhase = 0;
                            targetProgress = Math.max(targetProgress, 12);
                        } else if (lowerText.includes('verifying forge')) {
                            this.loaderPhase = 1;
                            targetProgress = Math.max(targetProgress, 15);
                        } else if (lowerText.includes('enriching') || lowerText.includes('compatibility')) {
                            this.loaderPhase = 2;
                            targetProgress = Math.max(targetProgress, 60);
                        } else if (lowerText.includes('dependencies') || lowerText.includes('resolving')) {
                            this.loaderPhase = 3;
                            targetProgress = Math.max(targetProgress, 65);
                        }
                    }
                    
                    if (rawProgress !== undefined && rawProgress !== null && rawProgress >= 0) {
                        const clampedRaw = Math.min(100, Math.max(0, rawProgress));
                        if (this.loaderPhase === 1) {
                            targetProgress = Math.max(targetProgress, 15 + (clampedRaw * 0.42));
                        } else if (this.loaderPhase === 2) {
                            targetProgress = Math.max(targetProgress, 60 + (clampedRaw * 0.05));
                        } else if (this.loaderPhase === 3) {
                            targetProgress = Math.max(targetProgress, 65 + (clampedRaw * 0.34));
                        }
                        this._lastRawProgress = clampedRaw;
                    }

                    this.loaderProgress = Math.min(99, Math.max(this.loaderProgress, targetProgress));
                } catch (e) {
                    console.error('Error parsing progress data', e);
                }
            };
        },

        stopLoader() {
            if (this.loaderEventSource) {
                this.loaderEventSource.close();
                this.loaderEventSource = null;
            }
            this.loaderProgress = 100;
            this.loaderText = '> SCAN COMPLETE';
        },

        systemOpen(target) {
            systemOpen(target).catch(e => this.showToast(`Error opening target: ${e.message}`, 'error'));
        },

        async ignoreMod(id, localVer, latestVer, btnEvent) {
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                await ignoreMod(id, localVer, latestVer);
                this.showToast(`Successfully ignored ${id}.`, 'success');
                this.selectedMod = null;
                this.handleScan();
            } catch (err) {
                this.showToast(`Error ignoring mod: ${err.message}`, 'error');
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
        },

        async unignoreMod(id, btnEvent, fromModal = false) {
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                await unignoreMod(id);
                this.showToast(`Successfully un-ignored ${id}.`, 'success');
                if (fromModal) {
                    await this.loadIgnores();
                } else {
                    this.selectedMod = null;
                }
                this.handleScan();
            } catch (err) {
                this.showToast(`Error un-ignoring mod: ${err.message}`, 'error');
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
        },

        async bulkUpdate(btnEvent) {
            const selectedMods = this.selectedMods;
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                for (const m of selectedMods) {
                    const url = m.downloadUrl || m.modUrl;
                    if (url) {
                        try {
                            await systemOpen(url);
                        } catch (e) {
                            this.showToast(`Error opening URL for ${m.name}: ${e}`, 'error');
                        }
                    }
                }
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
        },

        async bulkIgnore(btnEvent) {
            const selectedMods = this.selectedMods.filter(mod => mod && mod.id > 0);
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                for (const mod of selectedMods) {
                    try {
                        await ignoreMod(mod.id, mod.localVersion, mod.latestVersion);
                        this.showToast(`Successfully ignored ${mod.id}.`, 'success');
                    } catch(err) {
                        this.showToast(`Error ignoring mod ${mod.id}: ${err.message}`, 'error');
                    }
                }
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
            this.ui.selectedIds.clear();
            this.handleScan();
        },

        async bulkDownloadUpdates() {
            for (const m of this.downloadableUpdates) {
                this.systemOpen(m.downloadUrl);
            }
        },

        async bulkOpenPages() {
            for (const m of this.pageUpdates) {
                this.systemOpen(m.modUrl);
            }
        },

        copyModsList(e) {
            const list = this.mods.map(m => `- ${m.name} (v${m.localVersion || 'Unknown'}) - ${m.status}`).join('\n');
            navigator.clipboard.writeText(list).then(() => {
                this.showToast('Copied!', 'success');
            });
        },

        async showIgnoreDashboard() {
            this.ui.lastFocus = document.activeElement;
            this.ui.showIgnoreModal = true;
            await this.loadIgnores();
        },
        
        async loadIgnores() {
            this.ui.loadingIgnores = true;
            try {
                this.ignores = await fetchIgnores();
            } catch (e) {
                this.showToast(`Error loading ignores: ${e.message}`, 'error');
                this.ignores = [];
            } finally {
                this.ui.loadingIgnores = false;
            }
        },

        async showSettingsDashboard() {
            this.ui.lastFocus = document.activeElement;
            this.ui.showSettingsModal = true;
            this.ui.loadingSettings = true;
            try {
                this.settings = await fetchSettings();
                if(!this.settings.AppPaths) this.settings.AppPaths = { AppDataDirectory: '' };
                if(!this.settings.LoggingOptions) this.settings.LoggingOptions = { EnableFileLogging: true, MinimumLogLevel: 'Information', LogFilePath: 'checkmod.log', MaxFileSizeBytes: 10485760 };
                if(!this.settings.IgnoredUpdateOptions) this.settings.IgnoredUpdateOptions = { UseCommunityList: null };
            } catch (e) {
                this.showToast(`Error loading settings: ${e.message}`, 'error');
                this.settings = null;
            } finally {
                this.ui.loadingSettings = false;
            }
        },

        async saveSettings(btnEvent) {
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                await saveSettings(this.settings);
                this.closeModals();
                this.showToast('Settings saved! A restart may be required.', 'success');
            } catch (e) {
                this.showToast(`Error saving settings: ${e.message}`, 'error');
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
        },

        async setupCommunityList(useCommunityList, btnEvent) {
            if(btnEvent) btnEvent.target.classList.add('is-loading');
            try {
                if (!this.settings) this.settings = await fetchSettings();
                if (!this.settings.IgnoredUpdateOptions) this.settings.IgnoredUpdateOptions = {};
                this.settings.IgnoredUpdateOptions.UseCommunityList = useCommunityList;
                await saveSettings(this.settings);
                this.ui.showCommunityListModal = false;
                this.showToast('Community list preference saved.', 'success');
                if (useCommunityList) {
                    this.handleScan();
                }
            } catch (e) {
                this.showToast(`Error saving settings: ${e.message}`, 'error');
            } finally {
                if(btnEvent) btnEvent.target.classList.remove('is-loading');
            }
        },

        async confirmMatch(mod, accept) {
            this.ui.isConfirming = true;
            try {
                const updatedDto = await confirmModMatch(mod.localGuid, accept);
                const idx = this.mods.findIndex(m => m.localGuid ? m.localGuid === mod.localGuid : m.localName === mod.localName);
                if (idx >= 0) {
                    this.mods.splice(idx, 1, updatedDto);
                }
                if (accept) {
                    const cached = await fetchCache();
                    if (cached?.response?.mods) this.mods = cached.response.mods;
                }
                this.closeModals();
                this.selectedMod = updatedDto;
                this.showToast(accept ? `Confirmed: ${mod.name || mod.localName}` : `Rejected match for ${mod.localName}`, accept ? 'success' : 'info');
                this.updateFilteredMods();
            } catch (err) {
                this.showToast(`Confirmation failed: ${err.message}`, 'error');
            } finally {
                this.ui.isConfirming = false;
            }
        },

        openConfirmModal(mod) {
            this.confirmTarget = mod;
            this.ui.showConfirmModal = true;
        },

        closeModals() {
            this.ui.showIgnoreModal = false;
            this.ui.showSettingsModal = false;
            this.ui.showCommunityListModal = false;
            this.ui.showConfirmModal = false;
            setTimeout(() => { this.confirmTarget = null; }, 200);
            if (this.ui.lastFocus) {
                this.ui.lastFocus.focus();
                this.ui.lastFocus = null;
            }
        },

        showToast(message, type = 'info') {
            this.ui.toastIdCounter++;
            this.ui.toasts.push({ id: this.ui.toastIdCounter, message, type, show: true });
        },

        formatTimeAgo() {
            if (!this.meta.lastScan) return 'Never';
            const seconds = Math.floor((this.ui.currentTime - this.meta.lastScan) / 1000);
            if (seconds > 59) return `${Math.floor(seconds / 60)}m ago`;
            if (seconds > 10) return `${seconds}s ago`;
            return 'Just now';
        },

        getStatusClass(mod) {
            if (mod.needsConfirmation) return 'status-update';
            if (mod.isIgnored) return 'status-unknown';
            if (mod.status === 'UpToDate') return 'status-ok';
            if (mod.status === 'NewerInstalled') return 'status-newer';
            if (mod.status === 'UpdateAvailable') return 'status-update';
            if (['UpdateBlocked', 'Incompatible', 'Error', 'NoVersionsFound'].includes(mod.status)) return 'status-blocked';
            return 'status-unknown';
        },

        getPillClass(mod) {
            if (mod.needsConfirmation) return 'status-pill-confirm';
            if (mod.isIgnored) return 'status-pill-unknown';
            if (mod.status === 'UpToDate') return 'status-pill-ok';
            if (mod.status === 'NewerInstalled') return 'status-pill-newer';
            if (mod.status === 'UpdateAvailable') return 'status-pill-update';
            if (['UpdateBlocked', 'Incompatible', 'Error', 'NoVersionsFound'].includes(mod.status)) return 'status-pill-blocked';
            return 'status-pill-unknown';
        },

        getPillText(mod) {
            if (mod.needsConfirmation) return 'CONFIRM?';
            if (mod.isIgnored) return mod.ignoreSource === 'User' ? 'IGNORED (YOU)' : (mod.ignoreSource === 'Remote' ? 'IGNORED (COMMUNITY)' : 'IGNORED');
            if (mod.status === 'UpToDate') return 'UP TO DATE';
            if (mod.status === 'NewerInstalled') return 'NEWER';
            if (mod.status === 'UpdateAvailable') return 'UPDATE';
            if (mod.status === 'UpdateBlocked') return 'BLOCKED';
            if (mod.status === 'Incompatible') return 'INCOMPATIBLE';
            return 'UNKNOWN';
        },

        handleKeydown(e) {
            // Why: Enables keyboard navigation (Vim-style j/k or arrows)
            if (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA' || e.target.tagName === 'SELECT') return;

            const modalOpen = this.ui.showIgnoreModal || this.ui.showSettingsModal;
            if (e.key === 'Escape') {
                if (modalOpen) {
                    this.closeModals();
                    return;
                }
                this.selectedMod = null;
            } else if (!modalOpen && (e.key === 'j' || e.key === 'k' || e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
                if (this.filteredMods.length === 0) return;
                e.preventDefault();
                let idx = -1;
                if (this.selectedMod) {
                    idx = this.filteredMods.findIndex(m => m.localGuid ? m.localGuid === this.selectedMod.localGuid : m.id === this.selectedMod.id);
                }
                
                if (idx === -1) {
                    idx = 0;
                } else {
                    if (e.key === 'j' || e.key === 'ArrowDown') idx = Math.min(idx + 1, this.filteredMods.length - 1);
                    if (e.key === 'k' || e.key === 'ArrowUp') idx = Math.max(idx - 1, 0);
                }
                this.selectedMod = this.filteredMods[idx];
                if (this.selectedMod) {
                    this.ui.keyboardFocusedGuid = this.selectedMod.localGuid;
                    document.querySelector(`tr[data-guid="${this.selectedMod.localGuid}"]`)?.scrollIntoView({ block: 'nearest' });
                }
            }
        }
    }));
});
