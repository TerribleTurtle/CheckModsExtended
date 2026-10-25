/**
 * Mod Backups Component module.
 * Handles backup inventory inspection, mod-specific filtering, and archive rollbacks.
 */
import { ApiService } from '../services/api.js';

export const backupsMethods = {
    openBackupsModal(mod = null) {
        this.ui.backupsModalOpen = true;
        const modFilter = mod ? (mod.localName || mod.name || (mod.id > 0 ? String(mod.id) : null)) : null;
        return this.loadBackups(modFilter);
    },

    closeBackupsModal() {
        this.ui.backupsModalOpen = false;
    },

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

    getBackupsForMod(modOrName) {
        if (!modOrName) return this.backups.items;
        const term = (typeof modOrName === 'string' ? modOrName : (modOrName.localName || modOrName.name || String(modOrName.id || ''))).toLowerCase();
        return this.backups.items.filter(item => {
            const modId = String(item.apiModId || item.ApiModId || item.modId || item.ModId || '').toLowerCase();
            const modName = (item.modName || item.ModName || '').toLowerCase();
            const archive = (item.archivePath || item.ArchivePath || item.backupZipPath || '').toLowerCase();
            return (modId && modId === term) || (modName && modName.includes(term)) || (archive && archive.includes(term));
        });
    },

    async restoreBackup(payload) {
        let req;
        if (typeof payload === 'string') {
            req = { backupZipPath: payload };
        } else if (payload && typeof payload === 'object') {
            req = {
                backupZipPath: payload.backupZipPath || payload.archivePath || payload.ArchivePath || null,
                modIdOrName: payload.modIdOrName || payload.modName || payload.ModName || (payload.modId ? String(payload.modId) : null)
            };
        } else {
            this.showToast('Invalid backup restoration target', 'error');
            return null;
        }

        this.backups.restoring = true;
        try {
            const res = await ApiService.restoreBackup(req);
            const restoredVer = res.restoredVersion || res.RestoredVersion;
            const restoredModName = res.modName || res.ModName || req.modIdOrName;
            if (restoredVer && restoredModName) {
                const mod = this.mods.find(m =>
                    m.name === restoredModName || m.localName === restoredModName
                );
                if (mod) {
                    mod.localVersion = restoredVer;
                    mod.status = (mod.latestVersion && mod.localVersion !== mod.latestVersion) ? 'UpdateAvailable' : 'UpToDate';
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
            throw err;
        } finally {
            this.backups.restoring = false;
        }
    }
};
