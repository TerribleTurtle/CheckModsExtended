/**
 * Mod Updater Component module.
 * Provides dry-run preview and live update installation workflows for single mods,
 * selected batches, and bulk safe updates.
 */
import { ApiService } from '../services/api.js';
import { compareSemVer } from '../utils.js';

export const updaterMethods = {
    /**
     * Opens the batch update preview modal and saves the currently focused element.
     * @returns {void}
     */
    openUpdateModal() {
        if (!this.ui.updateModalOpen) {
            this.ui.lastFocus = typeof this.captureModalReturnFocus === 'function'
                ? this.captureModalReturnFocus()
                : document.activeElement;
        }
        this.ui.updateModalOpen = true;
        if (typeof this.focusActiveModal === 'function') {
            this.focusActiveModal();
        }
    },

    /**
     * Formats an absolute deployment path relative to the active SPT installation root (or parent game root for split layouts).
     * @param {string|null|undefined} targetPath - Absolute or relative target path from a planned file action.
     * @returns {string}
     */
    formatSptRelativePath(targetPath) {
        if (!targetPath) return '—';
        const normTarget = String(targetPath).trim().replace(/\\/g, '/');
        const sptRoot = this.meta?.sptPath ? String(this.meta.sptPath).trim().replace(/\\/g, '/').replace(/\/+$/, '') : '';
        if (sptRoot) {
            const lowerTarget = normTarget.toLowerCase();
            const lowerRoot = sptRoot.toLowerCase();
            if (lowerTarget.startsWith(lowerRoot + '/')) {
                return normTarget.slice(sptRoot.length + 1);
            }
            const segments = sptRoot.split('/').filter(Boolean);
            const leaf = segments.length > 0 ? segments[segments.length - 1].toLowerCase() : '';
            if ((leaf === 'spt' || leaf === 'spt_runtime') && segments.length > 1) {
                const lastSlash = sptRoot.lastIndexOf('/');
                const parentRoot = lastSlash > 0 ? sptRoot.slice(0, lastSlash) : '';
                if (parentRoot && lowerTarget.startsWith(parentRoot.toLowerCase() + '/')) {
                    return normTarget.slice(parentRoot.length + 1);
                }
            }
        }
        return normTarget;
    },

    /**
     * Closes the batch update preview modal and restores focus.
     * @returns {void}
     */
    closeUpdateModal() {
        this.ui.updateModalOpen = false;
        if (this.ui.lastFocus) {
            this.ui.lastFocus.focus();
            this.ui.lastFocus = null;
        }
    },

    /**
     * Removes completed or no-longer-eligible mod entries from `updater.planResults`.
     * @param {import('../types.js').ModInstallResult[]|null} [completedResults=null] - Optional install results to remove when succeeded and not rolled back.
     * @returns {void}
     */
    prunePlanResults(completedResults = null) {
        if (!Array.isArray(this.updater.planResults) || this.updater.planResults.length === 0) {
            return;
        }
        const completedIds = new Set();
        const completedNames = new Set();
        if (Array.isArray(completedResults)) {
            for (const r of completedResults) {
                if (r && r.success && !r.rolledBack) {
                    if (r.apiModId) completedIds.add(r.apiModId);
                    if (r.modName) completedNames.add(String(r.modName).toLowerCase());
                }
            }
        }

        this.updater.planResults = this.updater.planResults.filter(plan => {
            if (!plan) return false;
            const planName = (plan.modName || '').toLowerCase();
            if ((plan.apiModId && completedIds.has(plan.apiModId)) || (planName && completedNames.has(planName))) {
                return false;
            }
            const matchedMod = (this.mods || []).find(m =>
                (plan.apiModId && m.id === plan.apiModId) ||
                (planName && ((m.name || '').toLowerCase() === planName || (m.localName || '').toLowerCase() === planName))
            );
            if (!matchedMod) {
                return false;
            }
            return typeof this.canUpdateMod === 'function' ? this.canUpdateMod(matchedMod) : true;
        });
    },

    /**
     * Requests a dry-run update plan from `/api/updates/plan` and merges results into `updater.planResults`.
     * @param {import('../types.js').UpdateModsRequest & {openModal?: boolean}} [options={}] - Target mods, install options, and modal flag.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async planModUpdates({ modIds = null, modNames = null, componentFilter = null, keepExtraFiles = null, createBackup = null, openModal = false } = {}) {
        if (this.isWorkspaceBusy) return null;
        const filter = componentFilter ?? this.updater.componentFilter ?? 'all';
        const keepExtra = keepExtraFiles ?? this.updater.keepExtraFiles ?? false;
        const backup = createBackup ?? this.updater.createBackup ?? true;

        this.updater.planning = true;
        if (openModal) {
            this.openUpdateModal();
        }
        if (typeof this.startLoader === 'function') this.startLoader();
        try {
            const payload = {
                modIds: modIds && modIds.length > 0 ? modIds : null,
                modNames: modNames && modNames.length > 0 ? modNames : null,
                componentFilter: filter,
                keepExtraFiles: keepExtra,
                createBackup: backup
            };
            const res = await ApiService.planUpdates(payload);
            const newResults = res.results || res.Results || [];

            if (openModal || !this.updater.planResults || this.updater.planResults.length === 0) {
                this.updater.planResults = newResults;
            } else {
                const modNamesSet = new Set(newResults.map(r => r.modName));
                const modIdsSet = new Set(newResults.map(r => r.apiModId).filter(Boolean));
                const filteredOld = this.updater.planResults.filter(r => !modNamesSet.has(r.modName) && (!r.apiModId || !modIdsSet.has(r.apiModId)));
                this.updater.planResults = [...filteredOld, ...newResults];
            }

            return res;
        } catch (err) {
            this.showToast(`Update planning failed: ${err.message}`, 'error');
            return null;
        } finally {
            if (typeof this.stopLoader === 'function' && !this.ui.scanning && !this.updater.installing) this.stopLoader();
            this.updater.planning = false;
        }
    },

    /**
     * Installs mod updates via `/api/updates/install`, synchronizes updated mod state in place, and refreshes backups.
     * @param {import('../types.js').UpdateModsRequest} [options={}] - Target mods and installation options.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async installModUpdates({ modIds = null, modNames = null, componentFilter = null, keepExtraFiles = null, createBackup = null } = {}) {
        if (this.isWorkspaceBusy) return null;
        const filter = componentFilter ?? this.updater.componentFilter ?? 'all';
        const keepExtra = keepExtraFiles ?? this.updater.keepExtraFiles ?? false;
        const backup = createBackup ?? this.updater.createBackup ?? true;

        this.updater.installing = true;
        if (typeof this.startLoader === 'function') this.startLoader();
        try {
            const payload = {
                modIds: modIds && modIds.length > 0 ? modIds : null,
                modNames: modNames && modNames.length > 0 ? modNames : null,
                componentFilter: filter,
                keepExtraFiles: keepExtra,
                createBackup: backup
            };
            const res = await ApiService.installUpdates(payload);
            const results = res.results || res.Results || [];

            const modNamesSet = new Set(results.map(r => r.modName));
            const modIdsSet = new Set(results.map(r => r.apiModId).filter(Boolean));
            const filteredOld = (this.updater.installResults || []).filter(r => !modNamesSet.has(r.modName) && (!r.apiModId || !modIdsSet.has(r.apiModId)));
            this.updater.installResults = [...filteredOld, ...results];

            // Update local mod version state
            for (const result of results) {
                if (result.success && !result.rolledBack) {
                    const mod = this.mods.find(m =>
                        (result.apiModId && m.id === result.apiModId) ||
                        (m.name === result.modName || m.localName === result.modName)
                    );
                    if (mod) {
                        const installedCompat = Boolean(
                            mod.status === 'Incompatible' &&
                            mod.compatibleVersion &&
                            result.newVersion &&
                            compareSemVer(result.newVersion, mod.compatibleVersion) === 0
                        );
                        if (!result.authorUnbumpedVersionWarning) {
                            mod.localVersion = result.newVersion || mod.compatibleVersion || mod.latestVersion || mod.localVersion;
                        }
                        if (installedCompat) {
                            mod.latestVersion = mod.localVersion;
                            mod.compatibleVersion = null;
                        }
                        if (
                            !result.authorUnbumpedVersionWarning &&
                            (
                                installedCompat
                                || (mod.latestVersion && mod.latestVersion !== 'Unknown' && compareSemVer(mod.localVersion, mod.latestVersion) === 0)
                                || (mod.compatibleVersion && compareSemVer(mod.localVersion, mod.compatibleVersion) === 0)
                            )
                        ) {
                            mod.status = 'UpToDate';
                            mod.incompatibilityReason = null;
                        }
                        mod.addedDependencies = null;
                        mod.removedDependencies = null;
                        mod.isIgnored = false;
                        mod.ignoreSource = null;
                        if (this.selectedMod && this.selectedMod !== mod && this.getModKey(this.selectedMod) === this.getModKey(mod)) {
                            this.selectedMod.localVersion = mod.localVersion;
                            this.selectedMod.latestVersion = mod.latestVersion;
                            this.selectedMod.compatibleVersion = mod.compatibleVersion;
                            this.selectedMod.status = mod.status;
                            this.selectedMod.incompatibilityReason = mod.incompatibilityReason;
                            this.selectedMod.addedDependencies = null;
                            this.selectedMod.removedDependencies = null;
                            this.selectedMod.isIgnored = false;
                            this.selectedMod.ignoreSource = null;
                        }
                    }
                }
            }
            this.prunePlanResults(results);
            if (typeof this.updateFilteredMods === 'function') {
                this.updateFilteredMods();
            }

            // Refresh scoped backups (global archive + inspected mod if selected)
            if (typeof this.loadModalBackups === 'function') {
                await this.loadModalBackups(null);
            }
            if (this.selectedMod && typeof this.loadInspectorBackups === 'function') {
                await this.loadInspectorBackups(this.selectedMod);
            }

            const successCount = results.filter(r => r.success && !r.rolledBack).length;
            const failCount = results.length - successCount;
            if (failCount > 0) {
                this.showToast(`Updates completed with warnings/failures (${successCount} succeeded, ${failCount} failed).`, 'warning');
            } else {
                this.showToast('Updates installed successfully.', 'success');
            }

            return res;
        } catch (err) {
            this.showToast(`Update installation failed: ${err.message}`, 'error');
            return null;
        } finally {
            if (typeof this.stopLoader === 'function' && !this.ui.scanning && !this.updater.planning) this.stopLoader();
            this.updater.installing = false;
        }
    },

    /**
     * Selects a single mod, switches the inspector to `'updater'`, and previews its update inline.
     * @param {import('../types.js').ModDto|null} [mod=null] - Target mod, defaulting to `selectedMod`.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async previewUpdate(mod = null) {
        const target = mod || this.selectedMod;
        if (!target) {
            this.showToast('No mod selected to preview update.', 'warning');
            return null;
        }
        if (typeof this.selectMod === 'function') {
            this.selectMod(target);
        } else {
            this.selectedMod = target;
        }
        if (typeof this.setInspectorTab === 'function') {
            this.setInspectorTab('updater');
        } else {
            this.ui.inspectorTab = 'updater';
        }
        const modIds = target.id && target.id > 0 ? [target.id] : null;
        const modNames = !modIds ? [target.localName || target.name] : null;
        return await this.planModUpdates({ modIds, modNames, openModal: false });
    },

    /**
     * Selects a single mod, switches the inspector to `'updater'`, and installs its update.
     * @param {import('../types.js').ModDto|null} [mod=null] - Target mod, defaulting to `selectedMod`.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async applyUpdate(mod = null) {
        const target = mod || this.selectedMod;
        if (!target) {
            this.showToast('No mod selected to update.', 'warning');
            return null;
        }
        if (typeof this.selectMod === 'function') {
            this.selectMod(target);
        } else {
            this.selectedMod = target;
        }
        if (typeof this.setInspectorTab === 'function') {
            this.setInspectorTab('updater');
        } else {
            this.ui.inspectorTab = 'updater';
        }
        const modIds = target.id && target.id > 0 ? [target.id] : null;
        const modNames = !modIds ? [target.localName || target.name] : null;
        return await this.installModUpdates({ modIds, modNames });
    },

    /**
     * Opens the update modal and previews dry-run plans for all updatable selected mods.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async previewSelectedUpdates() {
        if (this.isWorkspaceBusy) return null;
        const mods = (this.selectedMods || []).filter(m =>
            this.canUpdateMod
                ? this.canUpdateMod(m)
                : (!m.isIgnored && !m.blockReason && !(m.blockingMods && m.blockingMods.length > 0) && Boolean(m.downloadUrl) && (m.status === 'UpdateAvailable' || (m.status === 'Incompatible' && Boolean(m.compatibleVersion))))
        );
        if (mods.length === 0) {
            this.showToast('No selected mods have available updates.', 'warning');
            return null;
        }
        const modIds = mods.filter(m => m.id && m.id > 0).map(m => m.id);
        const modNames = mods.filter(m => !m.id || m.id <= 0).map(m => m.localName || m.name);
        this.openUpdateModal();
        return await this.planModUpdates({
            modIds: modIds.length > 0 ? modIds : null,
            modNames: modNames.length > 0 ? modNames : null,
            openModal: true
        });
    },

    /**
     * Installs updates for all updatable selected mods.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async applySelectedUpdates() {
        const mods = (this.selectedMods || []).filter(m =>
            this.canUpdateMod
                ? this.canUpdateMod(m)
                : (!m.isIgnored && !m.blockReason && !(m.blockingMods && m.blockingMods.length > 0) && Boolean(m.downloadUrl) && (m.status === 'UpdateAvailable' || (m.status === 'Incompatible' && Boolean(m.compatibleVersion))))
        );
        if (mods.length === 0) {
            this.showToast('No selected mods have available updates.', 'warning');
            return null;
        }
        const modIds = mods.filter(m => m.id && m.id > 0).map(m => m.id);
        const modNames = mods.filter(m => !m.id || m.id <= 0).map(m => m.localName || m.name);
        return await this.installModUpdates({
            modIds: modIds.length > 0 ? modIds : null,
            modNames: modNames.length > 0 ? modNames : null
        });
    },

    /**
     * Opens the update modal and previews dry-run plans for all mods in `safeUpdates`.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async previewAllSafeUpdates() {
        if (this.isWorkspaceBusy) return null;
        const safeMods = this.safeUpdates;
        if (safeMods.length === 0) {
            this.showToast('No safe updates available to preview.', 'info');
            return null;
        }
        const modIds = safeMods.filter(m => m.id && m.id > 0).map(m => m.id);
        const modNames = safeMods.filter(m => !m.id || m.id <= 0).map(m => m.localName || m.name);
        this.openUpdateModal();
        return await this.planModUpdates({
            modIds: modIds.length > 0 ? modIds : null,
            modNames: modNames.length > 0 ? modNames : null,
            openModal: true
        });
    },

    /**
     * Installs the mods currently listed in `updater.planResults` (or all eligible mods if no plan is active).
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async installPlannedUpdates() {
        const plans = this.updater.planResults || [];
        if (plans.length === 0) {
            return await this.installModUpdates();
        }
        const modIds = plans.filter(p => p.apiModId && p.apiModId > 0).map(p => p.apiModId);
        const modNames = plans.filter(p => !p.apiModId || p.apiModId <= 0).map(p => p.modName).filter(Boolean);
        return await this.installModUpdates({
            modIds: modIds.length > 0 ? modIds : null,
            modNames: modNames.length > 0 ? modNames : null
        });
    },

    /**
     * Re-runs dry-run planning for the targets currently shown in the update modal.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async refreshPlannedUpdates() {
        const plans = this.updater.planResults || [];
        if (plans.length === 0) {
            return await this.previewAllSafeUpdates();
        }
        const modIds = plans.filter(p => p.apiModId && p.apiModId > 0).map(p => p.apiModId);
        const modNames = plans.filter(p => !p.apiModId || p.apiModId <= 0).map(p => p.modName).filter(Boolean);
        return await this.planModUpdates({
            modIds: modIds.length > 0 ? modIds : null,
            modNames: modNames.length > 0 ? modNames : null,
            openModal: true
        });
    },

    /**
     * Refreshes the inline inspector update preview for `selectedMod` without opening the batch modal.
     * @returns {Promise<import('../types.js').UpdateModsResponse|null>}
     */
    async refreshInspectorPlan() {
        const target = this.selectedMod;
        if (!target || !this.canUpdateMod(target)) {
            return null;
        }
        const modIds = target.id && target.id > 0 ? [target.id] : null;
        const modNames = !modIds ? [target.localName || target.name] : null;
        return await this.planModUpdates({
            modIds,
            modNames,
            openModal: false
        });
    }
};
