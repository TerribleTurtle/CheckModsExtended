/**
 * Filters & Sorting Component module.
 * Manages search, status/type/scope filtering, multi-column sorting, batch selection, and count summaries.
 */

import { compareSemVer } from '../utils.js';

const ALLOWED_STATUS_FILTERS = new Set(['all', 'updates', 'blocked', 'incompatible', 'confirm', 'ok', 'unknown', 'ignored']);
const STATUS_FILTER_ALIASES = {
    update: 'updates',
    'needs-confirmation': 'confirm'
};

export const filterMethods = {
    /**
     * Recomputes `filteredMods` from `mods` using active search, status, type filters, and sort state.
     * @returns {void}
     */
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
                const matchLocalName = mod.localName && mod.localName.toLowerCase().includes(query);
                const matchGuid = mod.localGuid && mod.localGuid.toLowerCase().includes(query);
                const matchAuthor = mod.author && mod.author.toLowerCase().includes(query);
                let matchCandidateName = false;
                let matchCandidateAuthor = false;
                if (mod.needsConfirmation) {
                    matchCandidateName = mod.candidateApiName && mod.candidateApiName.toLowerCase().includes(query);
                    matchCandidateAuthor = mod.candidateApiAuthor && mod.candidateApiAuthor.toLowerCase().includes(query);
                }
                if (!matchName && !matchLocalName && !matchGuid && !matchAuthor && !matchCandidateName && !matchCandidateAuthor) return false;
            }

            // Status filter
            if (this.filters.status && this.filters.status !== 'all') {
                if (this.filters.status === 'ignored') return mod.isIgnored === true;
                if (mod.isIgnored) return false;
                const isBlocked = Boolean(mod.blockReason || (mod.blockingMods && mod.blockingMods.length > 0));
                const hasSptUpdate = mod.status === 'Incompatible' && !isBlocked && Boolean(mod.compatibleVersion && mod.downloadUrl);
                if (this.filters.status === 'ok') return mod.status === 'UpToDate' || mod.status === 'NewerInstalled';
                if (this.filters.status === 'unknown') return !mod.needsConfirmation && ['Unknown', 'NoVersionsFound'].includes(mod.status);
                if (this.filters.status === 'updates' || this.filters.status === 'update') return this.canUpdateMod(mod);
                if (this.filters.status === 'blocked') return mod.status === 'UpdateBlocked';
                if (this.filters.status === 'incompatible') return mod.status === 'Incompatible' && !hasSptUpdate;
                if (this.filters.status === 'confirm' || this.filters.status === 'needs-confirmation') return Boolean(mod.needsConfirmation);
            }

            // Type filter (all, server, client, paired — paired mods belong to both server and client views)
            if (this.filters.type && this.filters.type !== 'all') {
                if (this.filters.type === 'paired' && !mod.isPaired) return false;
                if (this.filters.type === 'server' && !mod.isServerMod && !mod.isPaired) return false;
                if (this.filters.type === 'client' && mod.isServerMod && !mod.isPaired) return false;
            }

            return true;
        });

        // Sorting
        res.sort((a, b) => {
            let valA, valB;
            if (this.sort.column === 'name') {
                valA = (a.name || a.localName || '').toLowerCase();
                valB = (b.name || b.localName || '').toLowerCase();
            } else if (this.sort.column === 'author') {
                valA = (a.author || '').toLowerCase();
                valB = (b.author || '').toLowerCase();
            } else if (this.sort.column === 'status') {
                if (a.isIgnored && !b.isIgnored) return this.sort.direction === 'asc' ? 1 : -1;
                if (!a.isIgnored && b.isIgnored) return this.sort.direction === 'asc' ? -1 : 1;
                const order = {
                    'UpdateAvailable': 0,
                    'SptUpdate': 1,
                    'NeedsConfirmation': 2,
                    'UpdateBlocked': 3,
                    'Incompatible': 4,
                    'NoVersionsFound': 5,
                    'NewerInstalled': 6,
                    'UpToDate': 7,
                    'Unknown': 8
                };
                const getOrder = (m) => {
                    if (m.needsConfirmation) return order['NeedsConfirmation'];
                    const isBlocked = Boolean(m.blockReason || (m.blockingMods && m.blockingMods.length > 0));
                    if (m.status === 'Incompatible' && !isBlocked && m.compatibleVersion && m.downloadUrl) return order['SptUpdate'];
                    return order[m.status] !== undefined ? order[m.status] : 9;
                };
                valA = getOrder(a);
                valB = getOrder(b);
            } else if (this.sort.column === 'version') {
                const verA = (a.compatibleVersion && a.compatibleVersion !== 'Unknown')
                    ? a.compatibleVersion
                    : (a.latestVersion && a.latestVersion !== 'Unknown' ? a.latestVersion : a.localVersion);
                const verB = (b.compatibleVersion && b.compatibleVersion !== 'Unknown')
                    ? b.compatibleVersion
                    : (b.latestVersion && b.latestVersion !== 'Unknown' ? b.latestVersion : b.localVersion);
                const cmp = compareSemVer(verA, verB);
                if (cmp !== 0) {
                    return this.sort.direction === 'asc' ? cmp : -cmp;
                }
                const localCmp = compareSemVer(a.localVersion, b.localVersion);
                if (localCmp !== 0) {
                    return this.sort.direction === 'asc' ? localCmp : -localCmp;
                }
                valA = 0;
                valB = 0;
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

            const nameA = (a.name || a.localName || '').toLowerCase();
            const nameB = (b.name || b.localName || '').toLowerCase();
            if (nameA < nameB) return -1;
            if (nameA > nameB) return 1;
            return 0;
        });

        this.filteredMods = res;
        this.updateDocumentTitle();
    },

    /**
     * Synchronizes `document.title` with the current outdated-mod count.
     * @returns {void}
     */
    updateDocumentTitle() {
        if (typeof document !== 'undefined') {
            document.title = this.documentTitle;
        }
    },

    /**
     * Sets the active status filter, persists it to `localStorage`, and clears row selection.
     * @param {string} status - Status filter key (e.g., `'all'`, `'updates'`, `'blocked'`, `'ignored'`).
     * @returns {void}
     */
    setFilter(status) {
        const lowered = typeof status === 'string' ? status.trim().toLowerCase() : 'all';
        const mapped = STATUS_FILTER_ALIASES[lowered] || lowered;
        const validated = ALLOWED_STATUS_FILTERS.has(mapped) ? mapped : 'all';
        this.filters.status = validated;
        localStorage.setItem('cme-filter-status', validated);
        this.selectedModIds = [];
        this.ui.lastSelectedKey = null;
    },

    /**
     * Resets search, type, and status filters back to defaults.
     * @returns {void}
     */
    clearFilters() {
        this.filters.search = '';
        this.filters.type = 'all';
        this.setFilter('all');
    },

    /**
     * Cycles or switches the active table sort column and direction, persisting both to `localStorage`.
     * @param {'name'|'author'|'status'|'version'|'type'|string} column - Column identifier to sort by.
     * @returns {void}
     */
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

    /**
     * Computes a stable selection/DOM key for a mod entry.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {string}
     */
    getModKey(mod) {
        if (!mod) return '';
        if (mod.filePath) return mod.filePath;
        if (mod.localGuid) {
            return (mod.isDuplicate && mod.localDirectory) ? `${mod.localGuid}::${mod.localDirectory}` : mod.localGuid;
        }
        return String(mod.id || mod.localName || '');
    },

    /**
     * Alias for `isModSelected`.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {boolean}
     */
    isSelected(mod) {
        return this.isModSelected(mod);
    },

    /**
     * Returns whether the given mod is currently selected for batch operations.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {boolean}
     */
    isModSelected(mod) {
        if (!mod) return false;
        const key = this.getModKey(mod);
        return Array.isArray(this.selectedModIds) && this.selectedModIds.includes(key);
    },

    /**
     * Clears all selected mod keys.
     * @returns {void}
     */
    clearSelection() {
        this.selectedModIds = [];
        this.ui.lastSelectedKey = null;
    },

    /**
     * Toggles selection membership for a mod object or identifier, supporting `Shift+Click` range selection (`M19A`).
     * @param {import('../types.js').ModDto|string|number} modOrId - Mod DTO or identifier (`id`, `localGuid`, or `filePath`).
     * @param {MouseEvent|Event} [event] - Optional DOM mouse event carrying `shiftKey`.
     * @returns {void}
     */
    toggleSelect(modOrId, event) {
        let key;
        if (typeof modOrId === 'object' && modOrId !== null) {
            key = this.getModKey(modOrId);
        } else {
            const found = this.mods.find(m => String(m.id) === String(modOrId) || m.localGuid === modOrId || m.filePath === modOrId);
            key = found ? this.getModKey(found) : String(modOrId);
        }

        if (event && event.shiftKey && this.ui.lastSelectedKey && Array.isArray(this.filteredMods) && this.filteredMods.length > 0) {
            const startIdx = this.filteredMods.findIndex(m => this.getModKey(m) === this.ui.lastSelectedKey);
            const endIdx = this.filteredMods.findIndex(m => this.getModKey(m) === key);
            if (startIdx !== -1 && endIdx !== -1) {
                const [from, to] = startIdx < endIdx ? [startIdx, endIdx] : [endIdx, startIdx];
                const rangeKeys = this.filteredMods.slice(from, to + 1).map(m => this.getModKey(m));
                const shouldSelect = !this.selectedModIds.includes(key);
                const next = new Set(this.selectedModIds);
                for (const rk of rangeKeys) {
                    if (shouldSelect) {
                        next.add(rk);
                    } else {
                        next.delete(rk);
                    }
                }
                this.selectedModIds = Array.from(next);
                this.ui.lastSelectedKey = key;
                return;
            }
        }

        if (this.selectedModIds.includes(key)) {
            this.selectedModIds = this.selectedModIds.filter(id => id !== key);
        } else {
            this.selectedModIds = [...this.selectedModIds, key];
        }
        this.ui.lastSelectedKey = key;
    },

    /**
     * Resolves the effective remote target version (`compatibleVersion` taking precedence over `latestVersion`).
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {string|null}
     */
    getTargetVersion(mod) {
        if (!mod) return null;
        if (mod.compatibleVersion && mod.compatibleVersion !== 'Unknown') return mod.compatibleVersion;
        if (mod.latestVersion && mod.latestVersion !== 'Unknown') return mod.latestVersion;
        return null;
    },

    /**
     * Returns whether a mod has a remote target version distinct from its locally installed version.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {boolean}
     */
    hasDistinctTargetVersion(mod) {
        const target = this.getTargetVersion(mod);
        if (!target) return false;
        if (!mod.localVersion || mod.localVersion === 'Unknown') return true;
        return compareSemVer(mod.localVersion, target) !== 0;
    },

    /**
     * Selects or deselects all currently visible rows in `filteredMods`.
     * @returns {void}
     */
    toggleSelectAll() {
        if (this.isAllSelected) {
            const filteredKeys = new Set(this.filteredMods.map(m => this.getModKey(m)));
            this.selectedModIds = this.selectedModIds.filter(id => !filteredKeys.has(id));
        } else {
            const next = new Set(this.selectedModIds);
            this.filteredMods.forEach(m => {
                next.add(this.getModKey(m));
            });
            this.selectedModIds = Array.from(next);
        }
    },

    /**
     * Classifies the SemVer delta between installed and remote versions for badge styling.
     * @param {string|null|undefined} localVer - Locally installed version string.
     * @param {string|null|undefined} latestVer - Remote latest version string.
     * @returns {'major'|'minor'|'patch'|null}
     */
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

    /**
     * Mods not currently suppressed by the ignore list.
     * @returns {import('../types.js').ModDto[]}
     */
    get activeMods() {
        return this.mods.filter(m => !m.isIgnored);
    },

    /**
     * Mods currently suppressed by the ignore list.
     * @returns {import('../types.js').ModDto[]}
     */
    get ignoredMods() {
        return this.mods.filter(m => m.isIgnored);
    },

    /**
     * Active mods eligible for update installation (`canUpdateMod`).
     * @returns {import('../types.js').ModDto[]}
     */
    get updatesAvailable() {
        return this.activeMods.filter(m => this.canUpdateMod(m));
    },

    /**
     * Active mods eligible for unattended safe batch updates (updatable, no warnings, no pending confirmation).
     * @returns {import('../types.js').ModDto[]}
     */
    get safeUpdates() {
        return this.activeMods.filter(m => this.canUpdateMod(m) && !m.hasWarnings && !m.needsConfirmation);
    },

    /**
     * Active mods whose updates are blocked by dependency constraints.
     * @returns {import('../types.js').ModDto[]}
     */
    get updatesBlocked() {
        return this.activeMods.filter(m => m.status === 'UpdateBlocked');
    },

    /**
     * Active mods incompatible with the current SPT version without an unblocked compatible download.
     * @returns {import('../types.js').ModDto[]}
     */
    get incompatibleMods() {
        return this.activeMods.filter(m => {
            const isBlocked = Boolean(m.blockReason || (m.blockingMods && m.blockingMods.length > 0));
            return m.status === 'Incompatible' && (isBlocked || !(m.compatibleVersion && m.downloadUrl));
        });
    },

    /**
     * Active mods with low-confidence Forge matches awaiting confirmation.
     * @returns {import('../types.js').ModDto[]}
     */
    get needsConfirmationMods() {
        return this.activeMods.filter(m => m.needsConfirmation);
    },

    /**
     * Active mods with unknown status or no published Forge versions.
     * @returns {import('../types.js').ModDto[]}
     */
    get unknownMods() {
        return this.activeMods.filter(m => !m.needsConfirmation && ['Unknown', 'NoVersionsFound'].includes(m.status));
    },

    /**
     * Active mods requiring user attention (updates, blocks, incompatibilities, or confirmation).
     * @returns {import('../types.js').ModDto[]}
     */
    get attentionMods() {
        return this.activeMods.filter(m => m.needsConfirmation || ['UpdateAvailable', 'UpdateBlocked', 'Incompatible'].includes(m.status));
    },

    /**
     * Active mods that are up to date or newer than the latest Forge release.
     * @returns {import('../types.js').ModDto[]}
     */
    get upToDateMods() {
        return this.activeMods.filter(m => ['UpToDate', 'NewerInstalled'].includes(m.status));
    },

    /**
     * Updatable mods that have a direct download URL.
     * @returns {import('../types.js').ModDto[]}
     */
    get downloadableUpdates() {
        return this.updatesAvailable.filter(m => m.downloadUrl);
    },

    /**
     * Updatable mods that have a Forge detail page URL.
     * @returns {import('../types.js').ModDto[]}
     */
    get pageUpdates() {
        return this.updatesAvailable.filter(m => m.modUrl);
    },

    /**
     * Mod DTOs currently selected in `selectedModIds`.
     * @returns {import('../types.js').ModDto[]}
     */
    get selectedMods() {
        return this.mods.filter(m => this.isModSelected(m));
    },

    /**
     * Whether every mod currently shown in `filteredMods` is selected.
     * @returns {boolean}
     */
    get isAllSelected() {
        return this.filteredMods.length > 0 && this.filteredMods.every(m => this.isModSelected(m));
    },

    /**
     * Whether a partial subset of `filteredMods` is selected.
     * @returns {boolean}
     */
    get isIndeterminate() {
        return this.filteredMods.some(m => this.isModSelected(m)) && !this.isAllSelected;
    },

    /**
     * Browser tab title reflecting the current count of outdated and blocked mods.
     * @returns {string}
     */
    get documentTitle() {
        const outdatedCount = this.updatesAvailable.length + this.updatesBlocked.length;
        return outdatedCount > 0 ? `(${outdatedCount} outdated) CheckModsExtended` : "CheckModsExtended // MANAGER";
    },

    /**
     * Aggregate summary counts across all status and selection buckets.
     * @returns {{total: number, filtered: number, active: number, ignored: number, upToDate: number, attention: number, updatesAvailable: number, safeUpdates: number, updatesBlocked: number, incompatible: number, unknown: number, needsConfirmation: number, downloadable: number, selected: number}}
     */
    get counts() {
        return {
            total: this.mods.length,
            filtered: this.filteredMods.length,
            active: this.activeMods.length,
            ignored: this.ignoredMods.length,
            upToDate: this.upToDateMods.length,
            attention: this.attentionMods.length,
            updatesAvailable: this.updatesAvailable.length,
            safeUpdates: this.safeUpdates.length,
            updatesBlocked: this.updatesBlocked.length,
            incompatible: this.incompatibleMods.length,
            unknown: this.unknownMods.length,
            needsConfirmation: this.needsConfirmationMods.length,
            downloadable: this.downloadableUpdates.length,
            selected: this.selectedMods.length
        };
    }
};
