/**
 * Filters & Sorting Component module.
 * Manages search, status/type/scope filtering, multi-column sorting, batch selection, and count summaries.
 */

export const filterMethods = {
    updateFilteredMods() {
        if (this.filters.status === 'unknown' && this.mods.length > 0 && this.unknownMods.length === 0) {
            this.filters.status = 'all';
            localStorage.setItem('cme-filter-status', 'all');
        }

        let res = this.mods.filter(mod => {
            // Search text filter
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

            // Status filter
            if (this.filters.status && this.filters.status !== 'all') {
                if (this.filters.status === 'ignored') return mod.isIgnored === true;
                if (mod.isIgnored) return false;
                const isBlocked = Boolean(mod.blockReason || (mod.blockingMods && mod.blockingMods.length > 0));
                const hasSptUpdate = mod.status === 'Incompatible' && !isBlocked && Boolean(mod.compatibleVersion && mod.downloadUrl);
                if (this.filters.status === 'ok') return mod.status === 'UpToDate' || mod.status === 'NewerInstalled';
                if (this.filters.status === 'attention') return mod.needsConfirmation || ['UpdateAvailable', 'UpdateBlocked', 'Incompatible'].includes(mod.status);
                if (this.filters.status === 'unknown') return !mod.needsConfirmation && ['Unknown', 'NoVersionsFound', 'Error'].includes(mod.status);
                if (this.filters.status === 'updates' || this.filters.status === 'update') return mod.status === 'UpdateAvailable' || hasSptUpdate;
                if (this.filters.status === 'blocked') return mod.status === 'UpdateBlocked';
                if (this.filters.status === 'incompatible') return mod.status === 'Incompatible' && !hasSptUpdate;
                if (this.filters.status === 'confirm' || this.filters.status === 'needs-confirmation') return Boolean(mod.needsConfirmation);
            }

            // Type filter (all, server, client, paired)
            if (this.filters.type && this.filters.type !== 'all') {
                if (this.filters.type === 'paired' && !mod.isPaired) return false;
                if (this.filters.type === 'server' && (!mod.isServerMod || mod.isPaired)) return false;
                if (this.filters.type === 'client' && (mod.isServerMod || mod.isPaired)) return false;
            }

            // Scope filter (all, user, workshop, core)
            if (this.filters.scope && this.filters.scope !== 'all') {
                if (mod.scope && mod.scope !== this.filters.scope) return false;
            }

            return true;
        });

        // Sorting
        res.sort((a, b) => {
            let valA, valB;
            if (this.sort.column === 'name') {
                valA = (a.name || '').toLowerCase();
                valB = (b.name || '').toLowerCase();
            } else if (this.sort.column === 'status') {
                if (a.isIgnored && !b.isIgnored) return this.sort.direction === 'asc' ? 1 : -1;
                if (!a.isIgnored && b.isIgnored) return this.sort.direction === 'asc' ? -1 : 1;
                const order = {
                    'UpdateAvailable': 0,
                    'SptUpdate': 1,
                    'NeedsConfirmation': 2,
                    'UpdateBlocked': 3,
                    'Incompatible': 4,
                    'Error': 5,
                    'NoVersionsFound': 6,
                    'NewerInstalled': 7,
                    'UpToDate': 8,
                    'Unknown': 9
                };
                const getOrder = (m) => {
                    if (m.needsConfirmation) return order['NeedsConfirmation'];
                    if (m.status === 'Incompatible' && m.compatibleVersion && m.downloadUrl) return order['SptUpdate'];
                    return order[m.status] !== undefined ? order[m.status] : 10;
                };
                valA = getOrder(a);
                valB = getOrder(b);
            } else if (this.sort.column === 'version') {
                const parseVer = v => (v || '').split('-')[0].split('+')[0].split('.').map(n => parseInt(n, 10) || 0);
                const verA = a.latestVersion && a.latestVersion !== 'Unknown' ? a.latestVersion : a.localVersion;
                const verB = b.latestVersion && b.latestVersion !== 'Unknown' ? b.latestVersion : b.localVersion;
                const pA = parseVer(verA);
                const pB = parseVer(verB);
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
                valA = '';
                valB = '';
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

    setFilter(status) {
        this.filters.status = status;
        localStorage.setItem('cme-filter-status', status);
        this.ui.selectedIds.clear();
        this.selectedModIds = [];
    },

    clearFilters() {
        this.filters.search = '';
        this.filters.type = 'all';
        this.filters.scope = 'all';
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
        if (mod.filePath) return mod.filePath;
        if (mod.localGuid) {
            return (mod.isDuplicate && mod.localDirectory) ? `${mod.localGuid}::${mod.localDirectory}` : mod.localGuid;
        }
        return String(mod.id || mod.localName || '');
    },

    isSelected(mod) {
        return this.isModSelected(mod);
    },

    isModSelected(mod) {
        if (!mod) return false;
        const key = this.getModKey(mod);
        return Array.isArray(this.selectedModIds) && this.selectedModIds.includes(key);
    },

    clearSelection() {
        this.ui.selectedIds.clear();
        this.selectedModIds = [];
    },

    toggleSelect(modOrId, event) {
        let key;
        if (typeof modOrId === 'object' && modOrId !== null) {
            key = this.getModKey(modOrId);
        } else {
            const found = this.mods.find(m => String(m.id) === String(modOrId) || m.localGuid === modOrId || m.filePath === modOrId);
            key = found ? this.getModKey(found) : String(modOrId);
        }

        if (this.selectedModIds.includes(key)) {
            this.ui.selectedIds.delete(key);
            this.selectedModIds = this.selectedModIds.filter(id => id !== key);
        } else {
            this.ui.selectedIds.add(key);
            this.selectedModIds = [...this.selectedModIds, key];
        }
    },

    toggleSelectMod(modOrId, event) {
        this.toggleSelect(modOrId, event);
    },

    toggleSelectAll() {
        if (this.isAllSelected) {
            const filteredKeys = new Set(this.filteredMods.map(m => this.getModKey(m)));
            filteredKeys.forEach(k => this.ui.selectedIds.delete(k));
            this.selectedModIds = this.selectedModIds.filter(id => !filteredKeys.has(id));
        } else {
            const next = new Set(this.selectedModIds);
            this.filteredMods.forEach(m => {
                const key = this.getModKey(m);
                this.ui.selectedIds.add(key);
                next.add(key);
            });
            this.selectedModIds = Array.from(next);
        }
    },

    getSemverDiffBadge(localVer, latestVer) {
        if (!localVer || !latestVer) return null;
        const parse = (v) => {
            if (!v) return [0, 0, 0];
            const clean = String(v).replace(/^[vV]/, '').split('-')[0].split('+')[0];
            const parts = clean.split('.').map(p => parseInt(p, 10));
            return [
                isNaN(parts[0]) ? 0 : parts[0],
                isNaN(parts[1]) ? 0 : parts[1],
                isNaN(parts[2]) ? 0 : parts[2]
            ];
        };
        const [lMaj, lMin, lPat] = parse(localVer);
        const [rMaj, rMin, rPat] = parse(latestVer);
        if (rMaj !== lMaj) return 'major';
        if (rMin !== lMin) return 'minor';
        if (rPat !== lPat) return 'patch';
        return null;
    },

    get activeMods() {
        return this.mods.filter(m => !m.isIgnored);
    },

    get ignoredMods() {
        return this.mods.filter(m => m.isIgnored);
    },

    get updatesAvailable() {
        return this.activeMods.filter(m => {
            const isBlocked = Boolean(m.blockReason || (m.blockingMods && m.blockingMods.length > 0));
            return m.status === 'UpdateAvailable' || (m.status === 'Incompatible' && !isBlocked && Boolean(m.compatibleVersion && m.downloadUrl));
        });
    },

    get updatesBlocked() {
        return this.activeMods.filter(m => m.status === 'UpdateBlocked');
    },

    get incompatibleMods() {
        return this.activeMods.filter(m => {
            const isBlocked = Boolean(m.blockReason || (m.blockingMods && m.blockingMods.length > 0));
            return m.status === 'Incompatible' && (isBlocked || !(m.compatibleVersion && m.downloadUrl));
        });
    },

    get needsConfirmationMods() {
        return this.activeMods.filter(m => m.needsConfirmation);
    },

    get unknownMods() {
        return this.activeMods.filter(m => !m.needsConfirmation && ['Unknown', 'NoVersionsFound', 'Error'].includes(m.status));
    },

    get attentionMods() {
        return this.activeMods.filter(m => m.needsConfirmation || ['UpdateAvailable', 'UpdateBlocked', 'Incompatible'].includes(m.status));
    },

    get upToDateMods() {
        return this.activeMods.filter(m => ['UpToDate', 'NewerInstalled'].includes(m.status));
    },

    get downloadableUpdates() {
        return this.updatesAvailable.filter(m => m.downloadUrl);
    },

    get pageUpdates() {
        return this.updatesAvailable.filter(m => m.modUrl);
    },

    get selectedMods() {
        return this.mods.filter(m => this.isModSelected(m));
    },

    get isAllSelected() {
        return this.filteredMods.length > 0 && this.filteredMods.every(m => this.isModSelected(m));
    },

    get isIndeterminate() {
        return this.filteredMods.some(m => this.isModSelected(m)) && !this.isAllSelected;
    },

    get documentTitle() {
        const outdatedCount = this.updatesAvailable.length + this.updatesBlocked.length;
        return outdatedCount > 0 ? `(${outdatedCount} outdated) CheckModsExtended` : "CheckModsExtended // MANAGER";
    },

    get counts() {
        return {
            total: this.mods.length,
            filtered: this.filteredMods.length,
            active: this.activeMods.length,
            ignored: this.ignoredMods.length,
            upToDate: this.upToDateMods.length,
            attention: this.attentionMods.length,
            updatesAvailable: this.updatesAvailable.length,
            updatesBlocked: this.updatesBlocked.length,
            incompatible: this.incompatibleMods.length,
            unknown: this.unknownMods.length,
            needsConfirmation: this.needsConfirmationMods.length,
            downloadable: this.downloadableUpdates.length,
            selected: this.selectedMods.length
        };
    }
};
