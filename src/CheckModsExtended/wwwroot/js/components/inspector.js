/**
 * Inspector & Detail Pane Component module.
 * Handles mod inspection, tab navigation, match confirmation, ignore lists, and opening paths/URLs.
 */
import { ApiService } from '../services/api.js';
import { compareSemVer } from '../utils.js';

export const inspectorMethods = {
    ensureValidInspectorTab() {
        if (this.ui.inspectorTab === 'updater' && (!this.selectedMod || !this.canUpdateMod(this.selectedMod))) {
            this.ui.inspectorTab = 'overview';
        }
    },

    selectMod(mod) {
        this.selectedMod = mod;
        this.ui.keyboardFocusedKey = null;
        this.ensureValidInspectorTab();
    },

    setInspectorTab(tab) {
        if (tab === 'updater' && (!this.selectedMod || !this.canUpdateMod(this.selectedMod))) {
            return;
        }
        this.ui.inspectorTab = tab;
        if (tab === 'backups' && typeof this.loadBackups === 'function') {
            this.loadBackups(this.selectedMod);
        }
    },

    openLocalFolder(mod) {
        const target = (mod && mod.localDirectory) || (this.selectedMod && this.selectedMod.localDirectory);
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No local folder available for this mod', 'warning');
        }
    },

    openForgeUrl(mod) {
        const target = (mod && (mod.modUrl || mod.downloadUrl || mod.sourceCodeUrl)) || (this.selectedMod && (this.selectedMod.modUrl || this.selectedMod.downloadUrl || this.selectedMod.sourceCodeUrl));
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No Forge or source URL available for this mod', 'warning');
        }
    },

    openSourceUrl(mod) {
        const target = (mod && mod.sourceCodeUrl) || (this.selectedMod && this.selectedMod.sourceCodeUrl);
        if (target) {
            this.systemOpen(target);
        } else {
            this.showToast('No source code URL available for this mod', 'warning');
        }
    },

    systemOpen(target) {
        ApiService.systemOpen(target).catch(e => this.showToast(`Error opening target: ${e.message}`, 'error'));
    },

    async confirmMatch(mod, accept, apiModId = null, skipUndo = false) {
        this.ui.isConfirming = true;
        this.ui.confirmingAction = accept ? 'accept' : 'reject';
        try {
            const updatedDto = await ApiService.confirmModMatch(mod.localGuid, accept, apiModId);
            const idx = this.mods.findIndex(m => m.localGuid ? m.localGuid === mod.localGuid : m.localName === mod.localName);
            if (idx >= 0) {
                this.mods.splice(idx, 1, updatedDto);
            }
            this.selectedMod = updatedDto;
            this.ensureValidInspectorTab();
            this.closeModals();
            this.updateFilteredMods();
            await this.loadConfirmedMatches();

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

            if (accept) {
                const cached = await ApiService.fetchCache();
                if (cached?.response?.mods) {
                    this.mods = cached.response.mods;
                    this.selectedMod = this.mods.find(m =>
                        (mod.localGuid && m.localGuid === mod.localGuid) || m.localName === mod.localName
                    ) || this.selectedMod;
                    this.updateFilteredMods();
                }
            }
        } catch (err) {
            this.showToast(`Confirmation failed: ${err.message}`, 'error');
        } finally {
            this.ui.isConfirming = false;
            this.ui.confirmingAction = null;
        }
    },

    async loadConfirmedMatches() {
        try {
            const list = await ApiService.fetchConfirmedMatches();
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
            this.confirmedMatches = [];
        }
    },

    isModManuallyLinked(mod) {
        if (!mod || !mod.localGuid || !mod.id) return false;
        const guid = mod.localGuid.toLowerCase();
        return (this.confirmedMatches || []).some(cm => (cm.localGuid || '').toLowerCase() === guid);
    },

    async unlinkConfirmedMatch(localGuid, skipUndo = false) {
        if (!localGuid || this.ui.isUnlinking) return;
        this.ui.isUnlinking = true;
        const prevEntry = (this.confirmedMatches || []).find(cm => (cm.localGuid || '').toLowerCase() === localGuid.toLowerCase());
        const targetMod = (this.mods || []).find(m => m.localGuid && m.localGuid.toLowerCase() === localGuid.toLowerCase());
        const prevApiModId = prevEntry?.apiModId || targetMod?.id || null;
        const displayName = targetMod?.localName || prevEntry?.localName || localGuid;

        try {
            const result = await ApiService.unlinkConfirmedMatch(localGuid);
            if (result && (result.localGuid || result.localName)) {
                const idx = this.mods.findIndex(m => m.localGuid && m.localGuid.toLowerCase() === localGuid.toLowerCase());
                if (idx >= 0) {
                    this.mods.splice(idx, 1, result);
                }
                if (this.selectedMod && this.selectedMod.localGuid && this.selectedMod.localGuid.toLowerCase() === localGuid.toLowerCase()) {
                    this.selectedMod = result;
                    this.ensureValidInspectorTab();
                }
                this.updateFilteredMods();
            }
            await this.loadConfirmedMatches();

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
            this.showToast(`Failed to unlink mod: ${err.message}`, 'error');
        } finally {
            this.ui.isUnlinking = false;
        }
    },

    openConfirmModal(mod) {
        this.ui.lastFocus = document.activeElement;
        this.confirmTarget = mod;
        this.ui.showConfirmModal = true;
    },

    closeModals() {
        this.ui.showIgnoreModal = false;
        this.ui.showSettingsModal = false;
        this.ui.showCommunityListModal = false;
        this.ui.showConfirmModal = false;
        this.ui.backupsModalOpen = false;
        this.ui.updateModalOpen = false;
        this.ui.showDiscordModal = false;
        this.ui.showDiagnosticsModal = false;
        setTimeout(() => { this.confirmTarget = null; }, 200);
        if (this.ui.lastFocus) {
            this.ui.lastFocus.focus();
            this.ui.lastFocus = null;
        }
    },

    async ignoreMod(id, localVer, latestVer, btnEvent) {
        if (btnEvent) btnEvent.target.classList.add('is-loading');
        try {
            const target = this.mods.find(m => m.id === id);
            await ApiService.ignoreMod(
                id,
                localVer,
                latestVer,
                target ? (target.name || target.localName || null) : null,
                target ? (target.localGuid || null) : null
            );
            if (target) {
                target.isIgnored = true;
                target.ignoreSource = 'User';
            }
            if (this.selectedMod && this.selectedMod.id === id) {
                this.selectedMod.isIgnored = true;
                this.selectedMod.ignoreSource = 'User';
                this.ensureValidInspectorTab();
            }
            this.updateFilteredMods();
            this.showToast(`Successfully ignored ${target ? (target.name || target.localName) : id}.`, 'success');
        } catch (err) {
            this.showToast(`Error ignoring mod: ${err.message}`, 'error');
        } finally {
            if (btnEvent) btnEvent.target.classList.remove('is-loading');
        }
    },

    async unignoreMod(id, btnEvent, fromModal = false) {
        if (btnEvent) btnEvent.target.classList.add('is-loading');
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
            this.updateFilteredMods();
            this.showToast(`Successfully un-ignored ${target ? (target.name || target.localName) : id}.`, 'success');
            if (fromModal) {
                await this.loadIgnores();
            }
        } catch (err) {
            this.showToast(`Error un-ignoring mod: ${err.message}`, 'error');
        } finally {
            if (btnEvent) btnEvent.target.classList.remove('is-loading');
        }
    },

    async bulkIgnore(btnEvent) {
        const selectedMods = this.selectedMods.filter(mod =>
            mod && mod.id > 0 && mod.localVersion && mod.latestVersion && mod.latestVersion !== 'Unknown' && mod.status === 'UpdateAvailable'
        );
        if (btnEvent) btnEvent.target.classList.add('is-loading');
        try {
            for (const mod of selectedMods) {
                try {
                    await ApiService.ignoreMod(
                        mod.id,
                        mod.localVersion,
                        mod.latestVersion,
                        mod.name || mod.localName || null,
                        mod.localGuid || null
                    );
                    mod.isIgnored = true;
                    mod.ignoreSource = 'User';
                    this.showToast(`Successfully ignored ${mod.id}.`, 'success');
                } catch (err) {
                    this.showToast(`Error ignoring mod ${mod.id}: ${err.message}`, 'error');
                }
            }
        } finally {
            if (btnEvent) btnEvent.target.classList.remove('is-loading');
        }
        this.selectedModIds = [];
        this.updateFilteredMods();
    },

    async showIgnoreDashboard() {
        this.ui.lastFocus = document.activeElement;
        this.ui.showIgnoreModal = true;
        await this.loadIgnores();
    },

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

    canUpdateMod(mod) {
        if (!mod || mod.isIgnored || mod.blockReason || (mod.blockingMods && mod.blockingMods.length > 0)) return false;
        if (mod.status === 'UpdateAvailable' && Boolean(mod.downloadUrl)) return true;
        if (mod.status === 'Incompatible' && Boolean(mod.compatibleVersion && mod.downloadUrl)) return true;
        return false;
    },

    getStatusClass(mod) {
        if (!mod) return 'status-unknown';
        if (mod.needsConfirmation) return 'status-update';
        if (mod.isIgnored) return 'status-unknown';
        if (mod.status === 'UpToDate') return 'status-ok';
        if (mod.status === 'NewerInstalled') return 'status-newer';
        if (mod.status === 'UpdateAvailable' || this.canUpdateMod(mod)) return 'status-update';
        if (['UpdateBlocked', 'Incompatible', 'NoVersionsFound'].includes(mod.status)) return 'status-blocked';
        return 'status-unknown';
    },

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

    handleKeydown(e) {
        const modalOpen = this.ui.showIgnoreModal || this.ui.showSettingsModal || this.ui.showConfirmModal || this.ui.showCommunityListModal || this.ui.backupsModalOpen || this.ui.updateModalOpen || this.ui.showDiscordModal || this.ui.showDiagnosticsModal;
        if (e.key === 'Escape') {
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

        if (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA' || e.target.tagName === 'SELECT') return;

        if (!modalOpen && !this.ui.showPathSwitcher && (e.key === 'j' || e.key === 'k' || e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
            if (this.filteredMods.length === 0) return;
            e.preventDefault();
            let idx = -1;
            if (this.selectedMod) {
                const selectedKey = this.getModKey(this.selectedMod);
                idx = this.filteredMods.findIndex(m => this.getModKey(m) === selectedKey);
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
                const escapedKey = (typeof CSS !== 'undefined' && typeof CSS.escape === 'function')
                    ? CSS.escape(modKey)
                    : String(modKey).replace(/["\\]/g, '\\$&');
                document.querySelector(`tr[data-mod-key="${escapedKey}"]`)?.scrollIntoView({ block: 'nearest' });
            }
        }
    }
};
