/**
 * Mod Backups Component module.
 * Handles backup inventory inspection, mod-specific filtering, and archive rollbacks.
 */
import { ApiService } from '../services/api.js';
import { compareSemVer } from '../utils.js';

export const backupsMethods = {
    /**
     * Opens the backups modal and loads available backup entries (optionally filtered to one mod).
     * @param {import('../types.js').ModDto|null} [mod=null] - Optional mod to filter backups for.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    openBackupsModal(mod = null) {
        this.ui.lastFocus = document.activeElement;
        this.ui.backupsModalOpen = true;
        const modFilter = mod ? (mod.localName || mod.name || (mod.id > 0 ? String(mod.id) : null)) : null;
        return this.loadBackups(modFilter);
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
     * Fetches mod backup archives from `/api/backups` into `backups.items`.
     * @param {import('../types.js').ModDto|string|null} [mod=null] - Optional mod DTO or name/ID filter string.
     * @returns {Promise<import('../types.js').ModBackupEntry[]>}
     */
    async loadBackups(mod = null) {
        this.backups.loading = true;
        try {
            const modFilter = mod && typeof mod === 'object'
                ? (mod.localName || mod.name || (mod.id > 0 ? String(mod.id) : null))
                : mod;
            const res = await ApiService.getBackups(modFilter);
            this.backups.items = res.backups || res.Backups || [];
            return this.backups.items;
        } catch (err) {
            this.showToast(`Failed to load backups: ${err.message}`, 'error');
            this.backups.items = [];
            return [];
        } finally {
            this.backups.loading = false;
        }
    },

    /**
     * Filters loaded `backups.items` matching a mod DTO, name, or Forge API ID.
     * @param {import('../types.js').ModDto|string|null|undefined} modOrName - Mod DTO or search term.
     * @returns {import('../types.js').ModBackupEntry[]}
     */
    getBackupsForMod(modOrName) {
        if (!modOrName) return this.backups.items;
        const term = (typeof modOrName === 'string' ? modOrName : (modOrName.localName || modOrName.name || String(modOrName.id || ''))).toLowerCase();
        return this.backups.items.filter(item => {
            const modId = String(item.apiModId || item.ApiModId || item.modId || item.ModId || '').toLowerCase();
            const modName = (item.modName || item.ModName || '').toLowerCase();
            const archive = (item.backupZipPath || item.BackupZipPath || '').toLowerCase();
            return (modId && modId === term) || (modName && modName.includes(term)) || (archive && archive.includes(term));
        });
    },

    /**
     * Restores a mod backup archive via `/api/backups/restore` and synchronizes the mod entry in place.
     * @param {string|import('../types.js').ModBackupEntry|import('../types.js').RestoreBackupRequest} payload - Backup zip path, entry, or request payload.
     * @returns {Promise<import('../types.js').RestoreBackupResponse|null>}
     */
    async restoreBackup(payload) {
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
            this.showToast(res.message || res.Message || 'Backup restored successfully.', 'success');
            this.closeBackupsModal();
            await this.loadBackups(this.selectedMod);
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
            await this.loadBackups(target);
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
            await this.loadBackups(this.selectedMod);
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
            await this.loadBackups(this.selectedMod);
            return res;
        } catch (err) {
            this.showToast(`Full backup creation failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.backups.creating = false;
        }
    }
};
