/**
 * Inspector & Detail Pane Component module.
 * Handles mod inspection, tab navigation, match confirmation, ignore lists, and opening paths/URLs.
 */
import { ApiService } from '../services/api.js';
import { compareSemVer } from '../utils.js';

/**
 * Checks whether a mod candidate represents the same local mod entry as a target mod.
 * @param {import('../types.js').ModDto|null|undefined} candidate - Mod in state.
 * @param {import('../types.js').ModDto|{localGuid?: string, filePath?: string, localName?: string, name?: string}|null|undefined} target - Target mod reference.
 * @returns {boolean}
 */
function matchesModIdentity(candidate, target) {
    if (!candidate || !target) return false;
    if (candidate.filePath && target.filePath && candidate.filePath.toLowerCase() === target.filePath.toLowerCase()) {
        return true;
    }
    if (candidate.localGuid && target.localGuid && candidate.localGuid.toLowerCase() === target.localGuid.toLowerCase()) {
        return true;
    }
    if (!target.localGuid && candidate.localName && target.localName && candidate.localName === target.localName) {
        return true;
    }
    return false;
}

export const inspectorMethods = {
    /**
     * Captures the element to restore focus to when a modal closes, mapping hidden Tools menu items back to `.tools-menu-btn`.
     * @returns {Element|null}
     */
    captureModalReturnFocus() {
        const active = typeof document !== 'undefined' ? document.activeElement : null;
        if (active && typeof active.closest === 'function' && active.closest('#tools-menu-dropdown')) {
            return document.querySelector('.tools-menu-btn') || active;
        }
        return active;
    },

    /**
     * Resets the inspector tab to `'overview'` if `'updater'` is active for a non-updatable or unselected mod.
     * @returns {void}
     */
    ensureValidInspectorTab() {
        if (this.ui.inspectorTab === 'updater' && (!this.selectedMod || !this.canUpdateMod(this.selectedMod))) {
            this.ui.inspectorTab = 'overview';
        }
    },

    /**
     * Selects a mod for the docked inspector pane, validates the active tab, and refreshes inspector backups when needed.
     * @param {import('../types.js').ModDto|null} mod - Mod to inspect.
     * @returns {void}
     */
    selectMod(mod) {
        const prevKey = this.selectedMod ? this.getModKey(this.selectedMod) : null;
        const nextKey = mod ? this.getModKey(mod) : null;
        this.selectedMod = mod;
        this.ui.keyboardFocusedKey = null;
        this.ensureValidInspectorTab();
        if (!mod) {
            if (typeof this.loadInspectorBackups === 'function') {
                this.loadInspectorBackups(null);
            } else {
                this.backups.inspectorItems = [];
            }
        } else if (this.ui.inspectorTab === 'backups' && prevKey !== nextKey && typeof this.loadInspectorBackups === 'function') {
            this.loadInspectorBackups(mod);
        }
    },

    /**
     * Switches the active inspector tab, gating `'updater'` on mod eligibility and loading scoped inspector backups when needed.
     * @param {'overview'|'dependencies'|'updater'|'backups'|string} tab - Target tab name.
     * @returns {void}
     */
    setInspectorTab(tab) {
        if (tab === 'updater' && (!this.selectedMod || !this.canUpdateMod(this.selectedMod))) {
            return;
        }
        this.ui.inspectorTab = tab;
        if (tab === 'backups' && typeof this.loadInspectorBackups === 'function') {
            this.loadInspectorBackups(this.selectedMod);
        }
    },

    /**
     * Opens the mod's local installation directory on the host OS.
     * @param {import('../types.js').ModDto|null} [mod] - Mod to open, defaulting to `selectedMod`.
     * @returns {void}
     */
    openLocalFolder(mod) {
        const target = (mod && mod.localDirectory) || (this.selectedMod && this.selectedMod.localDirectory);
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No local folder available for this mod', 'warning');
        }
    },

    /**
     * Opens the mod's Forge page (falling back to download or source URL) via the host OS.
     * @param {import('../types.js').ModDto|null} [mod] - Mod to open, defaulting to `selectedMod`.
     * @returns {void}
     */
    openForgeUrl(mod) {
        const target = (mod && (mod.modUrl || mod.downloadUrl || mod.sourceCodeUrl)) || (this.selectedMod && (this.selectedMod.modUrl || this.selectedMod.downloadUrl || this.selectedMod.sourceCodeUrl));
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No Forge or source URL available for this mod', 'warning');
        }
    },

    /**
     * Opens the mod's source code repository URL via the host OS.
     * @param {import('../types.js').ModDto|null} [mod] - Mod to open, defaulting to `selectedMod`.
     * @returns {void}
     */
    openSourceUrl(mod) {
        const target = (mod && mod.sourceCodeUrl) || (this.selectedMod && this.selectedMod.sourceCodeUrl);
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No source code URL available for this mod', 'warning');
        }
    },

    /**
     * Builds a safe Forge candidate URL from an integer `candidateApiModId > 0`, omitting null/empty slugs
     * and URL-encoding non-empty slugs (`M5` / Contract C4).
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod awaiting confirmation.
     * @returns {string|null}
     */
    getCandidateForgeUrl(mod) {
        if (!mod) return null;
        const rawId = mod.candidateApiModId;
        if (rawId === null || rawId === undefined || rawId === '') return null;
        const modId = Number(rawId);
        if (!Number.isInteger(modId) || modId <= 0) return null;
        const slug = typeof mod.candidateApiSlug === 'string' ? mod.candidateApiSlug.trim() : '';
        if (slug) {
            return `https://sp-mod.com/mod/${modId}/${encodeURIComponent(slug)}`;
        }
        return `https://sp-mod.com/mod/${modId}`;
    },

    /**
     * Opens the Forge candidate detail page for a low-confidence match via `/api/system/open` (`M5` / Contract C4).
     * @param {import('../types.js').ModDto|null} [mod] - Mod awaiting confirmation, defaulting to `selectedMod`.
     * @returns {void}
     */
    openCandidateForgeUrl(mod) {
        const url = this.getCandidateForgeUrl(mod || this.selectedMod);
        if (url) {
            this.systemOpen(url);
        } else {
            this.showToast('No Forge candidate URL available for this mod', 'warning');
        }
    },

    /**
     * Selects and scrolls to a blocking mod from the Inspector Dependencies tab, relaxing any filters hiding it (`M19C`).
     * @param {import('../types.js').BlockingModDto|null|undefined} blockingMod - Blocking mod reference.
     * @returns {void}
     */
    jumpToBlockingMod(blockingMod) {
        if (!blockingMod) return;
        const blockingName = (blockingMod.name || '').trim().toLowerCase();
        const target = (this.mods || []).find(m =>
            (blockingMod.modId && m.id === blockingMod.modId) ||
            (blockingName && ((m.name || '').toLowerCase() === blockingName || (m.localName || '').toLowerCase() === blockingName))
        );
        if (!target) {
            this.showToast(`Could not locate "${blockingMod.name || 'blocking mod'}" in installed mods.`, 'warning');
            return;
        }

        const targetKey = this.getModKey(target);
        const isVisibleInFiltered = () => (this.filteredMods || []).some(m => this.getModKey(m) === targetKey);

        if (!isVisibleInFiltered()) {
            if (this.filters.status !== 'all') {
                this.setFilter('all');
                this.updateFilteredMods();
            }
            if (!isVisibleInFiltered() && this.filters.type !== 'all') {
                this.filters.type = 'all';
                this.updateFilteredMods();
            }
            if (!isVisibleInFiltered() && this.filters.search) {
                this.filters.search = '';
                this.updateFilteredMods();
            }
        }

        this.selectMod(target);
        this.setInspectorTab('overview');
        this.ui.keyboardFocusedKey = targetKey;

        const scrollToRow = () => {
            const escapedKey = (typeof CSS !== 'undefined' && typeof CSS.escape === 'function')
                ? CSS.escape(targetKey)
                : String(targetKey).replace(/["\\]/g, '\\$&');
            document.querySelector(`tr[data-mod-key="${escapedKey}"]`)?.scrollIntoView({ block: 'nearest' });
        };
        if (typeof this.$nextTick === 'function') {
            this.$nextTick(scrollToRow);
        } else {
            queueMicrotask(scrollToRow);
        }
    },

    /**
     * Requests the backend to open a URL or local path on the host system, showing a toast on error.
     * @param {string} target - URL or local filesystem path.
     * @returns {void}
     */
    systemOpen(target) {
        ApiService.systemOpen(target).catch(e => this.showToast(`Error opening target: ${e.message}`, 'error'));
    },

    /**
     * Accepts or rejects a pending Forge match confirmation and synchronizes local table/inspector state.
     * @param {import('../types.js').ModDto|{localGuid: string, localName?: string, name?: string}} mod - Target mod entry.
     * @param {boolean} accept - `true` to accept the match, `false` to reject it.
     * @param {number|null} [apiModId=null] - Optional explicit Forge API mod ID when re-linking.
     * @param {boolean} [skipUndo=false] - Suppresses the undo toast action when invoked from an undo callback.
     * @returns {Promise<void>}
     */
    async confirmMatch(mod, accept, apiModId = null, skipUndo = false) {
        if (!mod || this.ui.isConfirming || this.isWorkspaceBusy) return;
        const capturedPath = this.meta?.sptPath;
        this.ui.isConfirming = true;
        this.ui.confirmingAction = accept ? 'accept' : 'reject';
        try {
            const updatedDto = await ApiService.confirmModMatch(mod.localGuid, accept, apiModId);
            if (this.meta?.sptPath !== capturedPath) return;

            const idx = this.mods.findIndex(m => matchesModIdentity(m, mod));
            if (idx >= 0) {
                this.mods.splice(idx, 1, updatedDto);
            }
            if (this.selectedMod && matchesModIdentity(this.selectedMod, mod)) {
                this.selectedMod = updatedDto;
                this.ensureValidInspectorTab();
            }
            if (typeof this.prunePlanResults === 'function') {
                this.prunePlanResults();
            }
            this.updateFilteredMods();

            if (accept) {
                const cached = await ApiService.fetchCache();
                if (this.meta?.sptPath !== capturedPath) return;
                if (cached?.response?.mods) {
                    const activeSelection = this.selectedMod;
                    const activeKey = activeSelection ? this.getModKey(activeSelection) : null;
                    this.mods = cached.response.mods;
                    if (activeSelection) {
                        this.selectedMod = this.mods.find(m => activeKey && this.getModKey(m) === activeKey)
                            || this.mods.find(m => matchesModIdentity(m, activeSelection))
                            || activeSelection;
                        this.ensureValidInspectorTab();
                    }
                    if (typeof this.prunePlanResults === 'function') {
                        this.prunePlanResults();
                    }
                    this.updateFilteredMods();
                }
            }

            await this.loadConfirmedMatches();
            if (this.meta?.sptPath !== capturedPath) return;

            const displayName = updatedDto.name || mod.name || mod.localName;
            if (accept && !skipUndo && mod.localGuid) {
                this.showToast(`Confirmed: ${displayName}`, 'success', {
                    duration: 6000,
                    actionLabel: 'Undo',
                    onAction: () => this.unlinkConfirmedMatch(mod.localGuid, true)
                });
            } else {
                this.showToast(accept ? `Confirmed: ${displayName}` : `Rejected match for ${mod.localName}`, accept ? 'success' : 'info');
            }
        } catch (err) {
            if (this.meta?.sptPath === capturedPath) {
                this.showToast(`Confirmation failed: ${err.message}`, 'error');
            }
        } finally {
            this.ui.isConfirming = false;
            this.ui.confirmingAction = null;
        }
    },

    /**
     * Fetches persisted manual match confirmations from `/api/confirmed-matches`.
     * @returns {Promise<void>}
     */
    async loadConfirmedMatches() {
        const capturedPath = this.meta?.sptPath;
        try {
            const list = await ApiService.fetchConfirmedMatches();
            if (this.meta?.sptPath !== capturedPath) return;
            this.confirmedMatches = (list || []).map(item => {
                const localGuid = item.localGuid || item.LocalGuid || '';
                const apiModId = item.apiModId || item.ApiModId || 0;
                const matchedMod = (this.mods || []).find(m => m.localGuid && m.localGuid.toLowerCase() === localGuid.toLowerCase());
                return {
                    localGuid,
                    apiModId,
                    localName: item.localName || item.LocalName || matchedMod?.localName || localGuid,
                    apiName: item.apiName || item.ApiName || matchedMod?.name || `Forge #${apiModId}`
                };
            });
        } catch (e) {
            if (this.meta?.sptPath === capturedPath) {
                this.confirmedMatches = [];
            }
        }
    },

    /**
     * Returns whether a mod's current Forge match comes from a manually persisted confirmation.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {boolean}
     */
    isModManuallyLinked(mod) {
        if (!mod || !mod.localGuid || !mod.id) return false;
        const guid = mod.localGuid.toLowerCase();
        return (this.confirmedMatches || []).some(cm => (cm.localGuid || '').toLowerCase() === guid);
    },

    /**
     * Removes a manually confirmed match via `/api/confirm/unlink` and updates table/inspector state.
     * @param {string} localGuid - Local mod GUID to unlink.
     * @param {boolean} [skipUndo=false] - Suppresses the undo toast action when invoked from an undo callback.
     * @returns {Promise<void>}
     */
    async unlinkConfirmedMatch(localGuid, skipUndo = false) {
        if (!localGuid || this.ui.isUnlinking || this.isWorkspaceBusy) return;
        const capturedPath = this.meta?.sptPath;
        this.ui.isUnlinking = true;
        const prevEntry = (this.confirmedMatches || []).find(cm => (cm.localGuid || '').toLowerCase() === localGuid.toLowerCase());
        const targetMod = (this.mods || []).find(m => m.localGuid && m.localGuid.toLowerCase() === localGuid.toLowerCase());
        const prevApiModId = prevEntry?.apiModId || targetMod?.id || null;
        const displayName = targetMod?.localName || prevEntry?.localName || localGuid;

        try {
            const result = await ApiService.unlinkConfirmedMatch(localGuid);
            if (this.meta?.sptPath !== capturedPath) return;

            if (result && (result.localGuid || result.localName)) {
                const idx = this.mods.findIndex(m => m.localGuid && m.localGuid.toLowerCase() === localGuid.toLowerCase());
                if (idx >= 0) {
                    this.mods.splice(idx, 1, result);
                }
                if (this.selectedMod && this.selectedMod.localGuid && this.selectedMod.localGuid.toLowerCase() === localGuid.toLowerCase()) {
                    this.selectedMod = result;
                    this.ensureValidInspectorTab();
                }
                if (typeof this.prunePlanResults === 'function') {
                    this.prunePlanResults();
                }
                this.updateFilteredMods();
            }
            await this.loadConfirmedMatches();
            if (this.meta?.sptPath !== capturedPath) return;

            if (!skipUndo && prevApiModId) {
                this.showToast(`Unlinked: ${displayName}`, 'info', {
                    duration: 6000,
                    actionLabel: 'Undo',
                    onAction: () => this.confirmMatch({ localGuid, localName: displayName, name: prevEntry?.apiName }, true, prevApiModId, true)
                });
            } else {
                this.showToast(`Unlinked: ${displayName}`, 'info');
            }
        } catch (err) {
            if (this.meta?.sptPath === capturedPath) {
                this.showToast(`Failed to unlink mod: ${err.message}`, 'error');
            }
        } finally {
            this.ui.isUnlinking = false;
        }
    },

    /**
     * Returns the topmost currently open modal overlay element, prioritizing the confirmation dialog.
     * @returns {HTMLElement|null}
     */
    getActiveModalElement() {
        if (typeof document === 'undefined') return null;
        if (this.ui.confirmDialog?.open) {
            const confirmOverlay = document.querySelector('.modal-overlay.confirm-dialog-overlay:not(.hidden)');
            if (confirmOverlay) return confirmOverlay;
        }
        const overlays = Array.from(document.querySelectorAll('.modal-overlay:not(.hidden)'));
        return overlays.length > 0 ? overlays[overlays.length - 1] : null;
    },

    /**
     * Returns visible, enabled focusable descendants inside a modal container.
     * @param {HTMLElement|null} container - Modal overlay or content container.
     * @returns {HTMLElement[]}
     */
    getFocusableElements(container) {
        if (!container) return [];
        const selector = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
        return Array.from(container.querySelectorAll(selector)).filter(el => {
            if (el.getAttribute('aria-hidden') === 'true') return false;
            const style = window.getComputedStyle(el);
            return style.display !== 'none' && style.visibility !== 'hidden' && el.getClientRects().length > 0;
        });
    },

    /**
     * Moves keyboard focus into the topmost active modal after Alpine renders it.
     * @returns {void}
     */
    focusActiveModal() {
        const focusFirst = () => {
            const modal = this.getActiveModalElement();
            if (!modal) return;
            const focusables = this.getFocusableElements(modal);
            if (focusables.length > 0) {
                focusables[0].focus();
            } else {
                const content = modal.querySelector('.modal-content');
                if (content) content.focus();
            }
        };
        const schedule = () => {
            if (typeof requestAnimationFrame === 'function') {
                requestAnimationFrame(focusFirst);
            } else {
                setTimeout(focusFirst, 0);
            }
        };
        if (typeof this.$nextTick === 'function') {
            this.$nextTick(schedule);
        } else {
            queueMicrotask(schedule);
        }
    },

    /**
     * Opens the accessible confirmation dialog for destructive actions (e.g., rollback, cache reset).
     * @param {{title: string, message: string, detail?: string, confirmLabel?: string, confirmVariant?: 'primary'|'danger', onConfirm: (() => Promise<void>|void)}} options
     * @returns {void}
     */
    openConfirmDialog({ title, message, detail = '', confirmLabel = 'Confirm', confirmVariant = 'primary', onConfirm }) {
        this.ui.confirmDialog = {
            open: true,
            title,
            message,
            detail,
            confirmLabel,
            confirmVariant,
            onConfirm,
            lastFocus: this.captureModalReturnFocus()
        };
        this.focusActiveModal();
    },

    /**
     * Cancels and closes the confirmation dialog without disturbing any underlying modal.
     * @returns {void}
     */
    cancelConfirmDialog() {
        const returnEl = this.ui.confirmDialog?.lastFocus || null;
        this.ui.confirmDialog = {
            open: false,
            title: '',
            message: '',
            detail: '',
            confirmLabel: 'Confirm',
            confirmVariant: 'primary',
            onConfirm: null,
            lastFocus: null
        };
        if (returnEl && typeof returnEl.focus === 'function') {
            returnEl.focus();
        }
    },

    /**
     * Confirms and executes the pending confirmation dialog action.
     * @returns {Promise<void>}
     */
    async acceptConfirmDialog() {
        const action = this.ui.confirmDialog?.onConfirm;
        this.ui.confirmDialog = {
            open: false,
            title: '',
            message: '',
            detail: '',
            confirmLabel: 'Confirm',
            confirmVariant: 'primary',
            onConfirm: null,
            lastFocus: null
        };
        if (typeof action === 'function') {
            await action();
        }
    },

    /**
     * Opens the keyboard shortcuts legend modal (`?`).
     * @returns {void}
     */
    openShortcutsModal() {
        if (!this.ui.showShortcutsModal) {
            this.ui.lastFocus = this.captureModalReturnFocus();
        }
        this.ui.showToolsMenu = false;
        this.ui.showPathSwitcher = false;
        this.ui.showShortcutsModal = true;
        this.focusActiveModal();
    },

    /**
     * Toggles the header Tools dropdown menu, closes conflicting popovers, and focuses the first item on open.
     * @returns {void}
     */
    toggleToolsMenu() {
        this.ui.showPathSwitcher = false;
        this.ui.showToolsMenu = !this.ui.showToolsMenu;
        if (this.ui.showToolsMenu) {
            const focusFirst = () => this.focusToolsMenuItem(1);
            if (typeof this.$nextTick === 'function') {
                this.$nextTick(focusFirst);
            } else {
                queueMicrotask(focusFirst);
            }
        }
    },

    /**
     * Moves keyboard focus across enabled items inside the header Tools dropdown menu.
     * @param {number} delta - Direction offset (`1` for next, `-1` for previous).
     * @returns {void}
     */
    focusToolsMenuItem(delta) {
        const menu = document.getElementById('tools-menu-dropdown');
        if (!menu) return;
        const items = Array.from(menu.querySelectorAll('[role="menuitem"]:not(:disabled)'));
        if (items.length === 0) return;
        const currentIdx = items.indexOf(document.activeElement);
        const nextIdx = currentIdx === -1
            ? (delta > 0 ? 0 : items.length - 1)
            : (currentIdx + delta + items.length) % items.length;
        items[nextIdx].focus();
    },

    /**
     * Closes all open modal dialogs, persists a dismissed first-run community modal preference, and restores focus.
     * @returns {void}
     */
    closeModals() {
        const wasCommunityModalOpen = Boolean(this.ui.showCommunityListModal);
        const hadPendingScan = Boolean(this.ui.pendingInitialScan);
        this.ui.showToolsMenu = false;
        this.ui.showIgnoreModal = false;
        this.ui.showSettingsModal = false;
        this.ui.showCommunityListModal = false;
        this.ui.pendingInitialScan = false;
        this.ui.showShortcutsModal = false;
        this.ui.backupsModalOpen = false;
        this.ui.updateModalOpen = false;
        this.ui.showDiscordModal = false;
        this.ui.showDiagnosticsModal = false;
        if (this.ui.confirmDialog) {
            this.ui.confirmDialog = {
                open: false,
                title: '',
                message: '',
                detail: '',
                confirmLabel: 'Confirm',
                confirmVariant: 'primary',
                onConfirm: null,
                lastFocus: null
            };
        }
        if (this.ui.lastFocus) {
            this.ui.lastFocus.focus();
            this.ui.lastFocus = null;
        }
        if (wasCommunityModalOpen && typeof this.dismissCommunityListModal === 'function') {
            this.dismissCommunityListModal(hadPendingScan);
        }
    },

    /**
     * Adds an update suppression for a mod via `/api/ignore` and updates local state.
     * @param {number} id - Forge API mod ID.
     * @param {string} localVer - Locally installed version string.
     * @param {string} latestVer - Remote latest version string to suppress.
     * @param {Event} [btnEvent] - Optional button click event for loading indicator styling.
     * @returns {Promise<void>}
     */
    async ignoreMod(id, localVer, latestVer, btnEvent) {
        const btnEl = btnEvent?.currentTarget || btnEvent?.target?.closest?.('button') || btnEvent?.target || null;
        this.ui.ignoringMod = true;
        if (btnEl?.classList) btnEl.classList.add('is-loading');
        try {
            const matchingMods = this.mods.filter(m => m.id === id);
            const target = (this.selectedMod && this.selectedMod.id === id)
                ? this.selectedMod
                : (matchingMods[0] || null);
            await ApiService.ignoreMod(
                id,
                localVer,
                latestVer,
                target ? (target.name || target.localName || null) : null,
                target ? (target.localGuid || null) : null
            );
            const matchesIgnoredTriple = (candidate) =>
                candidate &&
                candidate.id === id &&
                candidate.status === 'UpdateAvailable' &&
                Boolean(candidate.localVersion) &&
                Boolean(candidate.latestVersion) &&
                candidate.latestVersion !== 'Unknown' &&
                compareSemVer(candidate.localVersion, localVer) === 0 &&
                compareSemVer(candidate.latestVersion, latestVer) === 0;
            const preserveExistingRemoteSource = (candidate) =>
                candidate.isIgnored && (candidate.ignoreSource === 'Remote' || candidate.ignoreSource === 'Community')
                    ? candidate.ignoreSource
                    : 'User';
            for (const m of matchingMods) {
                if (matchesIgnoredTriple(m)) {
                    m.isIgnored = true;
                    m.ignoreSource = preserveExistingRemoteSource(m);
                }
            }
            if (this.selectedMod && matchesIgnoredTriple(this.selectedMod)) {
                this.selectedMod.isIgnored = true;
                this.selectedMod.ignoreSource = preserveExistingRemoteSource(this.selectedMod);
                this.ensureValidInspectorTab();
            }
            if (typeof this.prunePlanResults === 'function') {
                this.prunePlanResults();
            }
            this.updateFilteredMods();
            this.showToast(`Successfully ignored ${target ? (target.name || target.localName) : id}.`, 'success');
        } catch (err) {
            this.showToast(`Error ignoring mod: ${err.message}`, 'error');
        } finally {
            this.ui.ignoringMod = false;
            if (btnEl?.classList) btnEl.classList.remove('is-loading');
        }
    },

    /**
     * Removes update suppression entries for a mod via `/api/ignore/{id}` and recomputes local mod status.
     * @param {number} id - Forge API mod ID.
     * @param {Event} [btnEvent] - Optional button click event for loading indicator styling.
     * @param {boolean} [fromModal=false] - Whether to reload the ignores modal list after removal.
     * @returns {Promise<void>}
     */
    async unignoreMod(id, btnEvent, fromModal = false) {
        const btnEl = btnEvent?.currentTarget || btnEvent?.target?.closest?.('button') || btnEvent?.target || null;
        this.ui.ignoringMod = true;
        if (btnEl?.classList) btnEl.classList.add('is-loading');
        try {
            await ApiService.unignoreMod(id);
            const recomputeStatus = (mod) => {
                mod.isIgnored = false;
                mod.ignoreSource = null;
                if (
                    mod.status !== 'Incompatible' &&
                    !mod.needsConfirmation &&
                    mod.localVersion &&
                    mod.latestVersion &&
                    mod.latestVersion !== 'Unknown'
                ) {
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
            };
            const matchingMods = this.mods.filter(m => m.id === id);
            const target = matchingMods[0] || null;
            for (const m of matchingMods) {
                recomputeStatus(m);
            }
            if (this.selectedMod && this.selectedMod.id === id && !matchingMods.includes(this.selectedMod)) {
                recomputeStatus(this.selectedMod);
            }
            this.ensureValidInspectorTab();
            this.updateFilteredMods();
            this.showToast(`Successfully un-ignored ${target ? (target.name || target.localName) : id}.`, 'success');
            if (fromModal) {
                await this.loadIgnores();
            }
        } catch (err) {
            this.showToast(`Error un-ignoring mod: ${err.message}`, 'error');
        } finally {
            this.ui.ignoringMod = false;
            if (btnEl?.classList) btnEl.classList.remove('is-loading');
        }
    },

    /**
     * Ignores all currently selected mods that have an available update and reports one aggregated summary toast.
     * @param {Event} [btnEvent] - Optional button click event for loading indicator styling.
     * @returns {Promise<void>}
     */
    async bulkIgnore(btnEvent) {
        if (this.ui.bulkIgnoring) return;
        const selectedMods = this.selectedMods.filter(mod =>
            mod && mod.id > 0 && mod.localVersion && mod.latestVersion && mod.latestVersion !== 'Unknown' && mod.status === 'UpdateAvailable' && !mod.isIgnored
        );
        const uniqueById = [];
        const seenIds = new Set();
        for (const mod of selectedMods) {
            if (!seenIds.has(mod.id)) {
                seenIds.add(mod.id);
                uniqueById.push(mod);
            }
        }
        if (uniqueById.length === 0) {
            this.showToast('No selected mods have ignorable updates.', 'warning');
            return;
        }
        const btnEl = btnEvent?.currentTarget || btnEvent?.target?.closest?.('button') || btnEvent?.target || null;
        this.ui.bulkIgnoring = true;
        if (btnEl?.classList) btnEl.classList.add('is-loading');
        let succeededCount = 0;
        let failedCount = 0;
        let lastError = '';
        try {
            for (const mod of uniqueById) {
                try {
                    await ApiService.ignoreMod(
                        mod.id,
                        mod.localVersion,
                        mod.latestVersion,
                        mod.name || mod.localName || null,
                        mod.localGuid || null
                    );
                    const matchesBulkTriple = (candidate) =>
                        candidate &&
                        candidate.id === mod.id &&
                        candidate.status === 'UpdateAvailable' &&
                        Boolean(candidate.localVersion) &&
                        Boolean(candidate.latestVersion) &&
                        candidate.latestVersion !== 'Unknown' &&
                        compareSemVer(candidate.localVersion, mod.localVersion) === 0 &&
                        compareSemVer(candidate.latestVersion, mod.latestVersion) === 0;
                    for (const m of this.mods) {
                        if (matchesBulkTriple(m)) {
                            const keepRemote = m.isIgnored && (m.ignoreSource === 'Remote' || m.ignoreSource === 'Community');
                            m.isIgnored = true;
                            m.ignoreSource = keepRemote ? m.ignoreSource : 'User';
                        }
                    }
                    if (this.selectedMod && matchesBulkTriple(this.selectedMod)) {
                        const keepRemote = this.selectedMod.isIgnored && (this.selectedMod.ignoreSource === 'Remote' || this.selectedMod.ignoreSource === 'Community');
                        this.selectedMod.isIgnored = true;
                        this.selectedMod.ignoreSource = keepRemote ? this.selectedMod.ignoreSource : 'User';
                    }
                    succeededCount++;
                } catch (err) {
                    failedCount++;
                    lastError = err?.message || String(err);
                }
            }
        } finally {
            this.ui.bulkIgnoring = false;
            if (btnEl?.classList) btnEl.classList.remove('is-loading');
        }
        if (succeededCount > 0 && failedCount === 0) {
            this.showToast(`Ignored updates for ${succeededCount} ${succeededCount === 1 ? 'mod' : 'mods'}.`, 'success');
        } else if (succeededCount > 0 && failedCount > 0) {
            this.showToast(`Ignored ${succeededCount} mod(s); ${failedCount} failed.`, 'warning');
        } else if (failedCount > 0) {
            this.showToast(`Failed to ignore ${failedCount} mod(s): ${lastError}`, 'error');
        }
        this.ensureValidInspectorTab();
        if (typeof this.prunePlanResults === 'function') {
            this.prunePlanResults();
        }
        this.selectedModIds = [];
        this.ui.lastSelectedKey = null;
        this.updateFilteredMods();
    },

    /**
     * Opens the ignored-updates modal and loads current ignore entries.
     * @returns {Promise<void>}
     */
    async showIgnoreDashboard() {
        this.ui.lastFocus = this.captureModalReturnFocus();
        this.ui.showIgnoreModal = true;
        this.focusActiveModal();
        await this.loadIgnores();
    },

    /**
     * Loads and normalizes ignored update entries from `/api/ignores`.
     * @returns {Promise<void>}
     */
    async loadIgnores() {
        this.ui.loadingIgnores = true;
        try {
            const list = await ApiService.fetchIgnores();
            this.ignores = (list || []).map(ig => {
                const modId = ig.apiModId || ig.id;
                const matchedMod = this.mods.find(m => m.id === modId);
                const rawSource = ig.source !== undefined ? ig.source : ig.Source;
                const sourceLabel = (rawSource === 1 || rawSource === 'Remote' || rawSource === 'Community') ? 'Community' : 'User';
                return {
                    ...ig,
                    id: modId,
                    apiModId: modId,
                    sourceLabel,
                    name: ig.name || (matchedMod ? (matchedMod.name || matchedMod.localName) : `Mod #${modId}`)
                };
            });
        } catch (e) {
            this.showToast(`Error loading ignores: ${e.message}`, 'error');
            this.ignores = [];
        } finally {
            this.ui.loadingIgnores = false;
        }
    },

    /**
     * Ignored update entries filtered by `ui.ignoreSourceFilter` and `ui.ignoreSearch`.
     * @returns {Array<import('../types.js').IgnoredUpdate & {id: number, sourceLabel: string}>}
     */
    get filteredIgnores() {
        const sourceFilter = (this.ui.ignoreSourceFilter || 'all').toLowerCase();
        const query = (this.ui.ignoreSearch || '').trim().toLowerCase();
        return (this.ignores || []).filter(ig => {
            if (sourceFilter === 'user' && ig.sourceLabel !== 'User') return false;
            if (sourceFilter === 'community' && ig.sourceLabel !== 'Community') return false;
            if (query) {
                const nameMatch = (ig.name || '').toLowerCase().includes(query);
                const idMatch = String(ig.apiModId || ig.id || '').includes(query);
                if (!nameMatch && !idMatch) return false;
            }
            return true;
        });
    },

    /**
     * Returns whether a mod is eligible for direct update installation via the updater workflow.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {boolean}
     */
    canUpdateMod(mod) {
        if (!mod || mod.isIgnored || mod.blockReason || (mod.blockingMods && mod.blockingMods.length > 0)) return false;
        if (mod.status === 'UpdateAvailable' && Boolean(mod.downloadUrl)) return true;
        if (mod.status === 'Incompatible' && Boolean(mod.compatibleVersion && mod.downloadUrl)) return true;
        return false;
    },

    /**
     * Returns the table-row CSS status class for a mod.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {string}
     */
    getStatusClass(mod) {
        if (!mod) return 'status-unknown';
        if (mod.needsConfirmation) return 'status-confirm';
        if (mod.isIgnored) return 'status-unknown';
        if (mod.status === 'UpToDate') return 'status-ok';
        if (mod.status === 'NewerInstalled') return 'status-newer';
        if (mod.status === 'UpdateAvailable' || this.canUpdateMod(mod)) return 'status-update';
        if (['UpdateBlocked', 'Incompatible', 'NoVersionsFound'].includes(mod.status)) return 'status-blocked';
        return 'status-unknown';
    },

    /**
     * Returns the status pill CSS class for a mod.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {string}
     */
    getPillClass(mod) {
        if (!mod) return 'status-pill-unknown';
        if (mod.needsConfirmation) return 'status-pill-confirm';
        if (mod.isIgnored) return 'status-pill-unknown';
        if (mod.status === 'UpToDate') return 'status-pill-ok';
        if (mod.status === 'NewerInstalled') return 'status-pill-newer';
        if (mod.status === 'UpdateAvailable' || this.canUpdateMod(mod)) return 'status-pill-update';
        if (['UpdateBlocked', 'Incompatible', 'NoVersionsFound'].includes(mod.status)) return 'status-pill-blocked';
        return 'status-pill-unknown';
    },

    /**
     * Returns the uppercase display label rendered inside a mod's status pill.
     * @param {import('../types.js').ModDto|null|undefined} mod - Mod DTO.
     * @returns {string}
     */
    getPillText(mod) {
        if (!mod) return 'UNKNOWN';
        if (mod.needsConfirmation) return 'CONFIRM?';
        if (mod.isIgnored) return mod.ignoreSource === 'User' ? 'IGNORED (YOU)' : (mod.ignoreSource === 'Remote' ? 'IGNORED (COMMUNITY)' : 'IGNORED');
        if (mod.status === 'UpToDate') return 'UP TO DATE';
        if (mod.status === 'NewerInstalled') return 'NEWER';
        if (mod.status === 'UpdateAvailable') return 'UPDATE';
        if (mod.status === 'UpdateBlocked') return 'BLOCKED';
        if (mod.status === 'Incompatible') {
            return this.canUpdateMod(mod) ? 'SPT UPDATE' : 'INCOMPATIBLE';
        }
        return 'UNKNOWN';
    },

    /**
     * Handles global keyboard shortcuts (`Escape`, `Tab` focus trap, `/`, `?`, `j`/`k`, `ArrowUp`/`ArrowDown`) for menus, modals, and table row navigation.
     * @param {KeyboardEvent} e - Keydown event.
     * @returns {void}
     */
    handleKeydown(e) {
        const confirmOpen = Boolean(this.ui.confirmDialog?.open);
        const modalOpen = confirmOpen || this.ui.showIgnoreModal || this.ui.showSettingsModal || this.ui.showCommunityListModal || this.ui.showShortcutsModal || this.ui.backupsModalOpen || this.ui.updateModalOpen || this.ui.showDiscordModal || this.ui.showDiagnosticsModal;

        if (e.key === 'Tab' && modalOpen) {
            const activeModal = this.getActiveModalElement();
            if (activeModal) {
                const focusables = this.getFocusableElements(activeModal);
                if (focusables.length === 0) {
                    e.preventDefault();
                    return;
                }
                const first = focusables[0];
                const last = focusables[focusables.length - 1];
                if (!activeModal.contains(document.activeElement)) {
                    e.preventDefault();
                    (e.shiftKey ? last : first).focus();
                    return;
                }
                if (e.shiftKey && document.activeElement === first) {
                    e.preventDefault();
                    last.focus();
                    return;
                }
                if (!e.shiftKey && document.activeElement === last) {
                    e.preventDefault();
                    first.focus();
                    return;
                }
            }
            return;
        }

        if (e.key === 'Escape') {
            if (confirmOpen) {
                this.cancelConfirmDialog();
                return;
            }
            if (this.ui.showToolsMenu) {
                this.ui.showToolsMenu = false;
                document.querySelector('.tools-menu-btn')?.focus();
                return;
            }
            if (this.ui.showPathSwitcher) {
                this.ui.showPathSwitcher = false;
                document.querySelector('.path-switcher-btn')?.focus();
                return;
            }
            if (modalOpen) {
                this.closeModals();
                return;
            }
            if (e.target.tagName !== 'INPUT' && e.target.tagName !== 'TEXTAREA' && e.target.tagName !== 'SELECT') {
                this.selectedMod = null;
            }
            return;
        }

        if (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA' || e.target.tagName === 'SELECT' || e.target.isContentEditable) return;

        if (e.key === '/' && !modalOpen && !this.ui.showToolsMenu && !this.ui.showPathSwitcher) {
            e.preventDefault();
            (this.$refs?.searchInput || document.querySelector('.search-input'))?.focus();
            return;
        }

        if (e.key === '?' && !modalOpen && !this.ui.showToolsMenu && !this.ui.showPathSwitcher) {
            e.preventDefault();
            this.openShortcutsModal();
            return;
        }

        if (!modalOpen && !this.ui.showPathSwitcher && !this.ui.showToolsMenu && (e.key === 'j' || e.key === 'k' || e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
            if (this.filteredMods.length === 0) return;
            e.preventDefault();
            const prevKey = this.selectedMod ? this.getModKey(this.selectedMod) : null;
            let idx = -1;
            if (this.selectedMod) {
                idx = this.filteredMods.findIndex(m => this.getModKey(m) === prevKey);
            }

            if (idx === -1) {
                idx = 0;
            } else {
                if (e.key === 'j' || e.key === 'ArrowDown') idx = Math.min(idx + 1, this.filteredMods.length - 1);
                if (e.key === 'k' || e.key === 'ArrowUp') idx = Math.max(idx - 1, 0);
            }
            this.selectedMod = this.filteredMods[idx];
            this.ensureValidInspectorTab();
            if (this.selectedMod) {
                const modKey = this.getModKey(this.selectedMod);
                this.ui.keyboardFocusedKey = modKey;
                if (this.ui.inspectorTab === 'backups' && modKey !== prevKey && typeof this.loadInspectorBackups === 'function') {
                    this.loadInspectorBackups(this.selectedMod);
                }
                const escapedKey = (typeof CSS !== 'undefined' && typeof CSS.escape === 'function')
                    ? CSS.escape(modKey)
                    : String(modKey).replace(/["\\]/g, '\\$&');
                document.querySelector(`tr[data-mod-key="${escapedKey}"]`)?.scrollIntoView({ block: 'nearest' });
            }
        }
    }
};
