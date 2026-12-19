/**
 * Mod Backups Component module.
 * Handles scoped backup inventory inspection (global modal vs. selected-mod inspector),
 * mod-specific filtering, and archive rollbacks.
 */
import { ApiService } from '../services/api.js';
import { compareSemVer } from '../utils.js';

let inspectorLoadSeq = 0;
let modalLoadSeq = 0;

export const backupsMethods = {
    /**
     * Opens the global backups modal and loads available backup entries into `backups.modalItems`.
     * @param {import('../types.js').ModDto|null} [mod=null] - Optional mod to filter modal backups for.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    openBackupsModal(mod = null) {
        this.ui.lastFocus = typeof this.captureModalReturnFocus === 'function'
            ? this.captureModalReturnFocus()
            : document.activeElement;
        this.ui.backupSearch = '';
        this.ui.backupsModalOpen = true;
        if (typeof this.focusActiveModal === 'function') {
            this.focusActiveModal();
        }
        const modFilter = mod ? (mod.localName || mod.name || (mod.id > 0 ? String(mod.id) : null)) : null;
        return this.loadModalBackups(modFilter);
    },

    /**
     * Global backup entries filtered by `ui.backupSearch` and grouped alphabetically by mod name (newest first per group).
     * @returns {Array<{modName: string, apiModId: number|null, items: import('../types.js').ModBackupEntry[]}>}
     */
    get groupedModalBackups() {
        const items = Array.isArray(this.backups.modalItems) ? this.backups.modalItems : [];
        const query = (this.ui.backupSearch || '').trim().toLowerCase();
        const filtered = query
            ? items.filter(item => {
                const modName = (item.modName || item.ModName || '').toLowerCase();
                const version = String(item.version || item.Version || '').toLowerCase();
                const archive = (item.backupZipPath || item.BackupZipPath || '').toLowerCase();
                const modId = String(item.apiModId || item.ApiModId || '').toLowerCase();
                return modName.includes(query) || version.includes(query) || archive.includes(query) || modId.includes(query);
            })
            : items;

        const groups = new Map();
        for (const item of filtered) {
            const displayName = item.modName || item.ModName || 'Mod Backup';
            const groupKey = displayName.toLowerCase();
            if (!groups.has(groupKey)) {
                groups.set(groupKey, {
                    modName: displayName,
                    apiModId: item.apiModId ?? item.ApiModId ?? null,
                    items: []
                });
            }
            groups.get(groupKey).items.push(item);
        }

        const sortedGroups = Array.from(groups.values()).sort((a, b) =>
            a.modName.toLowerCase().localeCompare(b.modName.toLowerCase())
        );
        for (const group of sortedGroups) {
            group.items.sort((a, b) => {
                const timeA = new Date(a.createdAtUtc || a.CreatedAtUtc || 0).getTime();
                const timeB = new Date(b.createdAtUtc || b.CreatedAtUtc || 0).getTime();
                return timeB - timeA;
            });
        }
        return sortedGroups;
    },

    /**
     * Opens a confirmation dialog before restoring a mod backup archive via `restoreBackup`.
     * @param {{backupZipPath?: string|null, modIdOrName?: string|null, modName?: string|null, version?: string|null}} payload
     * @returns {void}
     */
    requestRestoreBackup(payload) {
        if (this.isWorkspaceBusy) return;
        const modLabel = payload?.modIdOrName || payload?.modName || 'this mod';
        const verSuffix = payload?.version ? ` to v${payload.version}` : '';
        if (typeof this.openConfirmDialog === 'function') {
            this.openConfirmDialog({
                title: 'Confirm Mod Rollback',
                message: `Restore ${modLabel}${verSuffix} from its backup archive? Existing mod files for this version will be replaced.`,
                detail: payload?.backupZipPath || '',
                confirmLabel: 'Confirm Rollback',
                confirmVariant: 'danger',
                onConfirm: () => this.restoreBackup(payload)
            });
            return;
        }
        this.restoreBackup(payload);
    },

    /**
     * Closes the backups modal and restores focus to the triggering element.
     * @returns {void}
     */
    closeBackupsModal() {
        this.ui.backupsModalOpen = false;
        if (this.ui.lastFocus) {
            this.ui.lastFocus.focus();
            this.ui.lastFocus = null;
        }
    },

    /**
     * Fetches mod backup archives from `/api/backups` into `backups.modalItems`.
     * @param {import('../types.js').ModDto|string|null} [mod=null] - Optional mod DTO or name/ID filter string.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    async loadModalBackups(mod = null) {
        const seq = ++modalLoadSeq;
        const capturedPath = this.meta?.sptPath;
        this.backups.modalLoading = true;
        this.backups.loading = true;
        try {
            const modFilter = mod && typeof mod === 'object'
                ? (mod.localName || mod.name || (mod.id > 0 ? String(mod.id) : null))
                : mod;
            const res = await ApiService.getBackups(modFilter);
            if (seq !== modalLoadSeq || capturedPath !== this.meta?.sptPath) {
                return this.backups.modalItems;
            }
            this.backups.modalItems = res.backups || res.Backups || [];
            return this.backups.modalItems;
        } catch (err) {
            if (seq === modalLoadSeq && capturedPath === this.meta?.sptPath) {
                this.showToast(`Failed to load backups: ${err.message}`, 'error');
                this.backups.modalItems = [];
            }
            return [];
        } finally {
            if (seq === modalLoadSeq) {
                this.backups.modalLoading = false;
                this.backups.loading = Boolean(this.backups.modalLoading || this.backups.inspectorLoading);
            }
        }
    },

    /**
     * Fetches mod backup archives for the inspected mod into `backups.inspectorItems`.
     * Guards against out-of-order responses when rapidly switching inspected rows or SPT paths.
     * @param {import('../types.js').ModDto|null} [mod=null] - Target mod, defaulting to `selectedMod`.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    async loadInspectorBackups(mod = null) {
        const target = mod || this.selectedMod;
        if (!target) {
            ++inspectorLoadSeq;
            this.backups.inspectorLoading = false;
            this.backups.loading = Boolean(this.backups.modalLoading || this.backups.inspectorLoading);
            this.backups.inspectorItems = [];
            return [];
        }

        const seq = ++inspectorLoadSeq;
        const capturedPath = this.meta?.sptPath;
        const targetKey = typeof target === 'object' && typeof this.getModKey === 'function'
            ? this.getModKey(target)
            : null;
        this.backups.inspectorLoading = true;
        this.backups.loading = true;
        try {
            const modFilter = typeof target === 'object'
                ? (target.localName || target.name || (target.id > 0 ? String(target.id) : null))
                : target;
            const res = await ApiService.getBackups(modFilter);
            const activeKey = this.selectedMod && typeof this.getModKey === 'function'
                ? this.getModKey(this.selectedMod)
                : null;
            if (
                seq !== inspectorLoadSeq ||
                !this.selectedMod ||
                (targetKey !== null && activeKey !== targetKey) ||
                capturedPath !== this.meta?.sptPath
            ) {
                return this.backups.inspectorItems;
            }
            this.backups.inspectorItems = res.backups || res.Backups || [];
            return this.backups.inspectorItems;
        } catch (err) {
            if (seq === inspectorLoadSeq && capturedPath === this.meta?.sptPath) {
                this.showToast(`Failed to load backups: ${err.message}`, 'error');
                this.backups.inspectorItems = [];
            }
            return [];
        } finally {
            if (seq === inspectorLoadSeq) {
                this.backups.inspectorLoading = false;
                this.backups.loading = Boolean(this.backups.modalLoading || this.backups.inspectorLoading);
            }
        }
    },

    /**
     * Loads backups into the appropriate scoped list (`inspectorItems` when a mod is provided, `modalItems` otherwise).
     * @param {import('../types.js').ModDto|string|null} [mod=null] - Optional mod DTO or name/ID filter string.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    loadBackups(mod = null) {
        if (mod) {
            return this.loadInspectorBackups(mod);
        }
        return this.loadModalBackups(null);
    },

    /**
     * Filters loaded `backups.inspectorItems` matching a mod DTO, name, or Forge API ID.
     * @param {import('../types.js').ModDto|string|null|undefined} modOrName - Mod DTO or search term.
     * @returns {import('../types.js').ModBackupEntry[]}
     */
    getBackupsForMod(modOrName) {
        const source = this.backups.inspectorItems || [];
        if (!modOrName) return source;
        const term = (typeof modOrName === 'string' ? modOrName : (modOrName.localName || modOrName.name || String(modOrName.id || ''))).toLowerCase();
        const modIdTerm = (typeof modOrName === 'object' && modOrName.id > 0) ? String(modOrName.id) : null;
        return source.filter(item => {
            const modId = String(item.apiModId || item.ApiModId || item.modId || item.ModId || '').toLowerCase();
            const modName = (item.modName || item.ModName || '').toLowerCase();
            const archive = (item.backupZipPath || item.BackupZipPath || '').toLowerCase();
            return (modIdTerm && modId === modIdTerm) || (modId && modId === term) || (modName && modName.includes(term)) || (archive && archive.includes(term));
        });
    },

    /**
     * Restores a mod backup archive via `/api/backups/restore` and synchronizes the mod entry in place.
     * @param {string|import('../types.js').ModBackupEntry|import('../types.js').RestoreBackupRequest} payload - Backup zip path, entry, or request payload.
     * @returns {Promise<import('../types.js').RestoreBackupResponse|null>}
     */
    async restoreBackup(payload) {
        if (this.isWorkspaceBusy) return null;

        let req;
        if (typeof payload === 'string') {
            req = { backupZipPath: payload };
        } else if (payload && typeof payload === 'object') {
            req = {
                backupZipPath: payload.backupZipPath || payload.BackupZipPath || null,
                modIdOrName: payload.modIdOrName || payload.modName || payload.ModName || (payload.modId ? String(payload.modId) : null)
            };
        } else {
            this.showToast('Invalid backup restoration target', 'error');
            return null;
        }

        const wasModalOpen = Boolean(this.ui.backupsModalOpen);
        this.backups.restoring = true;
        try {
            const res = await ApiService.restoreBackup(req);
            const updatedDto = res.updatedMod || res.UpdatedMod || null;
            const restoredVer = res.restoredVersion || res.RestoredVersion;
            const restoredModName = res.modName || res.ModName || req.modIdOrName;

            if (updatedDto) {
                const matchIdx = this.mods.findIndex(m =>
                    (updatedDto.localGuid && m.localGuid && m.localGuid.toLowerCase() === updatedDto.localGuid.toLowerCase()) ||
                    (updatedDto.id && m.id === updatedDto.id) ||
                    m.name === updatedDto.name ||
                    m.localName === updatedDto.localName
                );
                if (matchIdx >= 0) {
                    const prevMod = this.mods[matchIdx];
                    this.mods.splice(matchIdx, 1, updatedDto);
                    if (
                        this.selectedMod &&
                        (this.selectedMod === prevMod ||
                            this.getModKey(this.selectedMod) === this.getModKey(prevMod) ||
                            this.getModKey(this.selectedMod) === this.getModKey(updatedDto))
                    ) {
                        this.selectedMod = updatedDto;
                        if (typeof this.ensureValidInspectorTab === 'function') {
                            this.ensureValidInspectorTab();
                        }
                    }
                }
                if (typeof this.updateFilteredMods === 'function') {
                    this.updateFilteredMods();
                }
            } else if (restoredVer && restoredModName) {
                const mod = this.mods.find(m =>
                    m.name === restoredModName || m.localName === restoredModName
                );
                if (mod) {
                    mod.localVersion = restoredVer;
                    mod.incompatibilityReason = null;
                    mod.isIgnored = false;
                    mod.ignoreSource = null;
                    mod.addedDependencies = null;
                    mod.removedDependencies = null;
                    if (!mod.latestVersion || mod.latestVersion === 'Unknown') {
                        mod.status = 'Unknown';
                    } else {
                        const cmp = compareSemVer(mod.localVersion, mod.latestVersion);
                        if (cmp === 0) {
                            mod.status = 'UpToDate';
                        } else if (cmp > 0) {
                            mod.status = 'NewerInstalled';
                        } else {
                            mod.status = (mod.blockReason || (mod.blockingMods && mod.blockingMods.length > 0))
                                ? 'UpdateBlocked'
                                : 'UpdateAvailable';
                        }
                    }
                    if (this.selectedMod && this.selectedMod !== mod && this.getModKey(this.selectedMod) === this.getModKey(mod)) {
                        this.selectedMod.localVersion = mod.localVersion;
                        this.selectedMod.status = mod.status;
                        this.selectedMod.incompatibilityReason = null;
                        this.selectedMod.isIgnored = false;
                        this.selectedMod.ignoreSource = null;
                        this.selectedMod.addedDependencies = null;
                        this.selectedMod.removedDependencies = null;
                    }
                    if (typeof this.ensureValidInspectorTab === 'function') {
                        this.ensureValidInspectorTab();
                    }
                }
                if (typeof this.updateFilteredMods === 'function') {
                    this.updateFilteredMods();
                }
            }
            if (typeof this.prunePlanResults === 'function') {
                this.prunePlanResults();
            }
            this.showToast(res.message || res.Message || 'Backup restored successfully.', 'success');
            if (wasModalOpen) {
                this.closeBackupsModal();
            }
            if (this.selectedMod) {
                await this.loadInspectorBackups(this.selectedMod);
            }
            if (wasModalOpen || (this.backups.modalItems && this.backups.modalItems.length > 0)) {
                await this.loadModalBackups(null);
            }
            return res;
        } catch (err) {
            this.showToast(`Backup restoration failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.backups.restoring = false;
        }
    },

    /**
     * Creates a manual backup archive for a single mod via `/api/backups/create`.
     * @param {import('../types.js').ModDto|null} [mod=null] - Target mod, defaulting to `selectedMod`.
     * @returns {Promise<import('../types.js').CreateBackupResponse|null>}
     */
    async createModBackup(mod = null) {
        if (this.isWorkspaceBusy) return null;
        const target = mod || this.selectedMod;
        if (!target) {
            this.showToast('No mod selected to back up.', 'warning');
            return null;
        }

        const modIds = target.id && target.id > 0 ? [target.id] : null;
        const modNames = !modIds ? [target.localName || target.name] : null;

        this.backups.creating = true;
        try {
            const res = await ApiService.createBackup({
                modIds,
                modNames,
                allMods: false
            });
            const created = res.created || res.Created || [];
            const errors = res.errors || res.Errors || [];
            if (errors.length > 0) {
                this.showToast(`Backup warning: ${errors.join(', ')}`, 'warning');
            } else if (created.length > 0) {
                this.showToast(`Backup created for ${target.name || target.localName || 'mod'}.`, 'success');
            } else {
                this.showToast(res.message || res.Message || 'No backup created.', 'info');
            }
            await this.loadInspectorBackups(target);
            if (this.ui.backupsModalOpen) {
                await this.loadModalBackups(null);
            }
            return res;
        } catch (err) {
            this.showToast(`Backup creation failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.backups.creating = false;
        }
    },

    /**
     * Creates manual backup archives for all currently selected mods.
     * @returns {Promise<import('../types.js').CreateBackupResponse|null>}
     */
    async backupSelectedMods() {
        if (this.isWorkspaceBusy) return null;
        const mods = this.selectedMods;
        if (!mods || mods.length === 0) {
            this.showToast('No mods selected to back up.', 'warning');
            return null;
        }

        const modIds = mods.filter(m => m.id && m.id > 0).map(m => m.id);
        const modNames = mods.filter(m => !m.id || m.id <= 0).map(m => m.localName || m.name);

        this.backups.creating = true;
        try {
            const res = await ApiService.createBackup({
                modIds: modIds.length > 0 ? modIds : null,
                modNames: modNames.length > 0 ? modNames : null,
                allMods: false
            });
            const created = res.created || res.Created || [];
            const errors = res.errors || res.Errors || [];
            if (errors.length > 0) {
                this.showToast(`Backups created with warnings (${created.length} succeeded, ${errors.length} failed).`, 'warning');
            } else {
                this.showToast(`Created backup(s) for ${created.length} mod(s).`, 'success');
            }
            if (this.ui.backupsModalOpen || (this.backups.modalItems && this.backups.modalItems.length > 0)) {
                await this.loadModalBackups(null);
            }
            if (this.selectedMod) {
                await this.loadInspectorBackups(this.selectedMod);
            }
            return res;
        } catch (err) {
            this.showToast(`Batch backup creation failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.backups.creating = false;
        }
    },

    /**
     * Creates manual backup archives for every installed mod in the active SPT installation.
     * @returns {Promise<import('../types.js').CreateBackupResponse|null>}
     */
    async backupAllMods() {
        if (this.isWorkspaceBusy) return null;
        this.backups.creating = true;
        try {
            const res = await ApiService.createBackup({
                allMods: true
            });
            const created = res.created || res.Created || [];
            const errors = res.errors || res.Errors || [];
            if (errors.length > 0) {
                this.showToast(`Backups created with warnings (${created.length} succeeded, ${errors.length} failed).`, 'warning');
            } else {
                this.showToast(`Created backups for ${created.length} mod(s).`, 'success');
            }
            await this.loadModalBackups(null);
            if (this.selectedMod) {
                await this.loadInspectorBackups(this.selectedMod);
            }
            return res;
        } catch (err) {
            this.showToast(`Full backup creation failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.backups.creating = false;
        }
    }
};
