/**
 * Exporter & System Maintenance Component module.
 * Provides mod reporting (JSON, Markdown, Discord code block), diagnostic bundle export,
 * cache clearing, and runtime SPT installation path configuration.
 */
import { ApiService } from '../services/api.js';

/**
 * Normalizes a filesystem path into a lowercase comparison key without trailing separators.
 * @param {string|null|undefined} p - Filesystem path.
 * @returns {string}
 */
function normalizePathKey(p) {
    return (p || '').trim().replace(/[\\/]+$/, '').toLowerCase();
}

/**
 * Extracts the leaf directory name for display in the saved SPT path switcher.
 * @param {string|null|undefined} p - Filesystem path.
 * @returns {string}
 */
function getFolderDisplayName(p) {
    if (!p) return 'SPT Root';
    const parts = p.split(/[\\/]/).filter(Boolean);
    return parts.length > 0 ? parts[parts.length - 1] : p;
}

/**
 * Redacts or relativizes host filesystem paths against the active SPT installation root so support
 * exports never leak host usernames, drive letters, or directory structures.
 * @param {string|null|undefined} rawPath - Candidate path string.
 * @param {string|null|undefined} sptRoot - Active SPT installation root.
 * @returns {string}
 */
function relativizeHostPath(rawPath, sptRoot) {
    if (!rawPath) return '';
    const normPath = String(rawPath).trim().replace(/\\/g, '/').replace(/\/+$/, '');
    if (!normPath) return '';

    if (sptRoot) {
        const normRoot = String(sptRoot).trim().replace(/\\/g, '/').replace(/\/+$/, '');
        if (normRoot) {
            const lowerPath = normPath.toLowerCase();
            const lowerRoot = normRoot.toLowerCase();
            if (lowerPath === lowerRoot) {
                return '<SPT_ROOT>';
            }
            if (lowerPath.startsWith(lowerRoot + '/')) {
                return `<SPT_ROOT>/${normPath.slice(normRoot.length + 1)}`;
            }

            const rootSegments = normRoot.split('/').filter(Boolean);
            const rootLeaf = rootSegments.length > 0 ? rootSegments[rootSegments.length - 1].toLowerCase() : '';
            if ((rootLeaf === 'spt' || rootLeaf === 'spt_runtime') && rootSegments.length > 1) {
                const lastSlash = normRoot.lastIndexOf('/');
                const parentRoot = lastSlash > 0 ? normRoot.slice(0, lastSlash) : '';
                if (parentRoot) {
                    const lowerParent = parentRoot.toLowerCase();
                    if (lowerPath === lowerParent) {
                        return '<GAME_ROOT>';
                    }
                    if (lowerPath.startsWith(lowerParent + '/')) {
                        return `<GAME_ROOT>/${normPath.slice(parentRoot.length + 1)}`;
                    }
                }
            }
        }
    }

    if (/^(?:[a-zA-Z]:\/|\/)/.test(normPath)) {
        const knownSubtree = normPath.match(/\/(BepInEx|SPT_Runtime|SPT|user\/mods)(\/.*|$)/i);
        if (knownSubtree) {
            return `<GAME_ROOT>/${knownSubtree[1]}${knownSubtree[2]}`;
        }
        return `<REDACTED_PATH>/${getFolderDisplayName(normPath)}`;
    }

    return normPath;
}

/**
 * Redacts embedded absolute host paths inside free-text messages and escapes Markdown/Discord
 * injection tokens (newlines, code fences, masked links, bold markers, pipes, and mass mentions).
 * @param {unknown} rawValue - Input text field.
 * @param {string|null|undefined} sptRoot - Active SPT installation root.
 * @param {{ escapePipe?: boolean, insideCodeFence?: boolean }} [options] - Escaping options.
 * @returns {string}
 */
function sanitizeSupportText(rawValue, sptRoot, options = {}) {
    if (rawValue === null || rawValue === undefined) return '';
    let text = String(rawValue).replace(/[\r\n\t]+/g, ' ');

    if (sptRoot) {
        const normRoot = String(sptRoot).trim().replace(/\\/g, '/').replace(/\/+$/, '');
        if (normRoot) {
            const escapedRoot = normRoot.replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/\//g, '[\\\\/]');
            text = text.replace(new RegExp(escapedRoot, 'gi'), '<SPT_ROOT>');
        }
    }

    text = text
        .replace(/[a-zA-Z]:[\\/](?:Users|Documents and Settings)[\\/][^\\/\s]+/gi, '<USER_HOME>')
        .replace(/\/(?:home|Users)\/[^/\s]+/g, '<USER_HOME>')
        .replace(/@(everyone|here)\b/gi, '@\u200B$1')
        .replace(/<(@[&!]?\d+|#\d+)>/g, '<\u200B$1>');

    if (options.insideCodeFence) {
        return text.replace(/`/g, "'").replace(/~~~/g, '~ ~ ~');
    }

    text = text
        .replace(/`/g, '\\`')
        .replace(/~~~/g, '\\~\\~\\~')
        .replace(/\[/g, '\\[')
        .replace(/\]/g, '\\]')
        .replace(/\*/g, '\\*');

    if (options.escapePipe) {
        text = text.replace(/\|/g, '\\|');
    }

    return text;
}

export const exporterMethods = {
    /**
     * Copies a plain-text bullet list of installed mods to the clipboard.
     * @param {Event} [e] - Optional click event.
     * @returns {void}
     */
    copyModsList(e) {
        const sptRoot = this.meta?.sptPath;
        const list = this.mods.map(m => {
            const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot);
            const ver = sanitizeSupportText(m.localVersion || 'Unknown', sptRoot);
            const status = sanitizeSupportText(m.status || 'Unknown', sptRoot);
            return `- ${name} (v${ver}) - ${status}`;
        }).join('\n');
        navigator.clipboard.writeText(list).then(() => {
            this.showToast('Copied!', 'success');
        }).catch(() => {
            this.showToast('Failed to copy to clipboard', 'error');
        });
    },

    /**
     * Serializes installed mods and metadata to formatted JSON and copies it to the clipboard.
     * @returns {string} Serialized JSON string.
     */
    exportJson() {
        const exportData = {
            appVersion: this.meta.appVersion,
            sptVersion: this.meta.sptVersion,
            sptPath: this.meta.sptPath ? relativizeHostPath(this.meta.sptPath, this.meta.sptPath) : null,
            exportedAt: new Date().toISOString(),
            mods: this.mods.map(m => ({
                name: m.name || m.localName || 'Unknown',
                author: m.author || 'Unknown',
                localVersion: m.localVersion || '',
                latestVersion: m.latestVersion || null,
                status: m.status,
                type: m.isPaired ? 'Paired' : (m.isServerMod ? 'Server' : 'Client'),
                isPaired: Boolean(m.isPaired),
                dependencies: (m.addedDependencies || []).map(d => d.name || d.slug)
            }))
        };
        const jsonStr = JSON.stringify(exportData, null, 2);
        navigator.clipboard.writeText(jsonStr).then(() => {
            this.showToast('Mods JSON copied to clipboard!', 'success');
        }).catch(() => {
            this.showToast('Failed to copy JSON to clipboard', 'error');
        });
        return jsonStr;
    },

    /**
     * Formats installed mods as a Markdown summary table and copies it to the clipboard.
     * @returns {string} Markdown report text.
     */
    exportMarkdown() {
        const sptRoot = this.meta?.sptPath;
        const lines = [
            `# SPT Installed Mods Summary`,
            `- **SPT Version:** ${sanitizeSupportText(this.meta.sptVersion || 'Unknown', sptRoot)}`,
            `- **App Version:** ${sanitizeSupportText(this.meta.appVersion || 'Unknown', sptRoot)}`,
            `- **Exported:** ${new Date().toLocaleString()}`,
            `- **Total Mods:** ${this.mods.length} (${this.updatesAvailable.length} updates available)`,
            '',
            '| Mod | Author | Version | Latest | Status | Type |',
            '|---|---|---|---|---|---|'
        ];
        for (const m of this.mods) {
            const typeStr = m.isPaired ? 'Paired' : (m.isServerMod ? 'Server' : 'Client');
            const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot, { escapePipe: true });
            const author = sanitizeSupportText(m.author || 'Unknown', sptRoot, { escapePipe: true });
            const localVer = sanitizeSupportText(m.localVersion || '—', sptRoot, { escapePipe: true });
            const latestVer = sanitizeSupportText(m.latestVersion || '—', sptRoot, { escapePipe: true });
            const status = sanitizeSupportText(m.status || 'Unknown', sptRoot, { escapePipe: true });
            lines.push(`| ${name} | ${author} | ${localVer} | ${latestVer} | ${status} | ${typeStr} |`);
        }
        const md = lines.join('\n');
        navigator.clipboard.writeText(md).then(() => {
            this.showToast('Markdown summary copied to clipboard!', 'success');
        }).catch(() => {
            this.showToast('Failed to copy Markdown to clipboard', 'error');
        });
        return md;
    },

    /**
     * Builds the Discord-ready Markdown support summary string without mutating clipboard state.
     * @returns {string} Discord Markdown summary text.
     */
    buildDiscordSummary() {
        const sptRoot = this.meta?.sptPath;
        const sptVer = sanitizeSupportText(this.meta.sptVersion || 'Unknown', sptRoot, { insideCodeFence: true });
        const appVer = sanitizeSupportText(this.meta.appVersion || 'Unknown', sptRoot, { insideCodeFence: true });
        const totalCount = this.mods.length;
        const updatesCount = this.updatesAvailable.length;
        const blockedCount = this.updatesBlocked.length;
        const incompatibleCount = this.incompatibleMods.length;
        const misplacedCount = (this.misplacedMods || []).length;
        const needsConfirmCount = this.needsConfirmationMods.length;
        const ignoredCount = this.ignoredMods.length;

        const lines = [
            '**CheckModsExtended Support Summary**',
            '```yaml',
            `SPT Version: ${sptVer}`,
            `App Version: ${appVer}`,
            `Total Mods: ${totalCount}`,
            `Updates Available: ${updatesCount}`,
            `Incompatible Mods: ${incompatibleCount}`,
            `Updates Blocked: ${blockedCount}`,
            `Misplaced Items: ${misplacedCount}`,
            `Needs Confirmation: ${needsConfirmCount}`,
            `Ignored: ${ignoredCount}`,
            '```'
        ];

        // Problem & Outdated Mods
        const problemLines = [];
        if (updatesCount > 0) {
            for (const m of this.updatesAvailable) {
                const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot);
                const localVer = sanitizeSupportText(m.localVersion || '?', sptRoot);
                const latestVer = sanitizeSupportText(m.latestVersion || '?', sptRoot);
                problemLines.push(`- [Update Available] **${name}** (v${localVer} ➔ v${latestVer})`);
            }
        }
        if (incompatibleCount > 0) {
            for (const m of this.incompatibleMods) {
                const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot);
                const localVer = sanitizeSupportText(m.localVersion || '?', sptRoot);
                const reason = sanitizeSupportText(m.incompatibilityReason || 'Not compatible with current SPT', sptRoot);
                const compatVer = m.compatibleVersion ? sanitizeSupportText(m.compatibleVersion, sptRoot) : '';
                const safeSptVer = sanitizeSupportText(this.meta.sptVersion || 'Unknown', sptRoot);
                const updateNote = compatVer ? ` (v${compatVer} available for SPT ${safeSptVer})` : '';
                problemLines.push(`- [Incompatible] **${name}** (v${localVer}) — ${reason}${updateNote}`);
            }
        }
        if (blockedCount > 0) {
            for (const m of this.updatesBlocked) {
                const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot);
                const localVer = sanitizeSupportText(m.localVersion || '?', sptRoot);
                const rawReason = m.blockReason ? String(m.blockReason).replace(/_/g, ' ') : 'Blocked by dependencies';
                const reason = sanitizeSupportText(rawReason, sptRoot);
                problemLines.push(`- [Blocked] **${name}** (v${localVer}) — ${reason}`);
            }
        }
        if (misplacedCount > 0) {
            for (const m of (this.misplacedMods || [])) {
                const rawLabel = m.modsLabel ? String(m.modsLabel) : relativizeHostPath(m.foundPath, sptRoot);
                const label = sanitizeSupportText(rawLabel || 'Unknown', sptRoot);
                const reason = sanitizeSupportText(m.reason || 'Misplaced item', sptRoot);
                problemLines.push(`- [Misplaced] **${label}** — ${reason}`);
            }
        }

        if (problemLines.length > 0) {
            lines.push('', '**Problem & Outdated Mods:**');
            lines.push(...problemLines);
        }

        // Full Installed Mod List
        if (this.mods.length > 0) {
            lines.push('', '**Installed Mods:**');
            for (const m of this.mods) {
                const typeStr = m.isPaired ? 'Paired' : (m.isServerMod ? 'Server' : 'Client');
                const statusStr = sanitizeSupportText(m.isIgnored ? 'Ignored' : (m.status || 'Unknown'), sptRoot);
                const name = sanitizeSupportText(m.name || m.localName || 'Unknown', sptRoot);
                const localVer = sanitizeSupportText(m.localVersion || 'Unknown', sptRoot);
                lines.push(`- ${name} (v${localVer}) [${typeStr}] — ${statusStr}`);
            }
        }

        return lines.join('\n');
    },

    /**
     * Renders the Discord support summary and opens the preview modal without overwriting the clipboard.
     * @returns {string} Rendered Discord Markdown summary text.
     */
    openDiscordModal() {
        const summary = this.buildDiscordSummary();
        if (!this.ui.showDiscordModal) {
            this.ui.lastFocus = typeof this.captureModalReturnFocus === 'function'
                ? this.captureModalReturnFocus()
                : document.activeElement;
        }
        this.ui.discordReportMarkdown = summary;
        this.ui.showDiscordModal = true;
        if (typeof this.focusActiveModal === 'function') {
            this.focusActiveModal();
        }
        return summary;
    },

    /**
     * Copies the rendered Discord support summary to the clipboard on explicit user action.
     * @returns {string} Discord Markdown summary text.
     */
    copyDiscordSummary() {
        const summary = this.ui.discordReportMarkdown || this.buildDiscordSummary();
        this.ui.discordReportMarkdown = summary;

        if (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
            navigator.clipboard.writeText(summary).then(() => {
                this.showToast('Discord support summary copied to clipboard.', 'success');
            }).catch(() => {
                this.showToast('Could not copy automatically — copy manually from the dialog.', 'warning');
            });
        } else {
            this.showToast('Clipboard access unavailable — copy manually from the dialog.', 'warning');
        }

        return summary;
    },

    /**
     * Legacy convenience wrapper that opens the Discord modal and copies the summary to the clipboard.
     * @returns {string} Discord Markdown summary text.
     */
    exportDiscordSummary() {
        this.openDiscordModal();
        return this.copyDiscordSummary();
    },

    /**
     * Opens the diagnostics export modal with an empty default output path.
     * @returns {void}
     */
    openDiagnosticsModal() {
        this.ui.lastFocus = typeof this.captureModalReturnFocus === 'function'
            ? this.captureModalReturnFocus()
            : document.activeElement;
        this.ui.diagOutputPath = '';
        this.ui.lastDiagArchivePath = '';
        this.ui.showDiagnosticsModal = true;
        if (typeof this.focusActiveModal === 'function') {
            this.focusActiveModal();
        }
    },

    /**
     * Exports a diagnostic log `.zip` bundle to disk via `/api/system/diag`.
     * @param {string|null} [customPath=null] - Optional custom destination directory or `.zip` path.
     * @returns {Promise<import('../types.js').DiagExportResponse|null>}
     */
    async exportDiagnostics(customPath = null) {
        this.ui.diagExporting = true;
        try {
            const targetDir = customPath !== null ? customPath : this.ui.diagOutputPath;
            const res = await ApiService.exportDiagnostics(targetDir);
            const archivePath = res.archivePath || res.ArchivePath || 'diagnostic zip';
            this.ui.lastDiagArchivePath = archivePath;
            this.showToast(res.message || res.Message || `Diagnostic bundle exported to ${archivePath}`, 'success');
            return res;
        } catch (err) {
            this.showToast(`Diagnostic export failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.ui.diagExporting = false;
        }
    },

    /**
     * Triggers a browser file download of the diagnostic `.zip` bundle from `/api/system/diag/download`.
     * @returns {void}
     */
    downloadDiagnosticsBrowser() {
        const link = document.createElement('a');
        link.href = '/api/system/diag/download';
        link.download = '';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        this.showToast('Downloading diagnostic bundle in browser…', 'info');
    },

    /**
     * Opens the containing directory of the most recently exported diagnostic bundle on the host OS.
     * @returns {Promise<void>}
     */
    async openDiagnosticsFolder() {
        const archive = this.ui.lastDiagArchivePath || '';
        const lastSep = Math.max(archive.lastIndexOf('\\'), archive.lastIndexOf('/'));
        const folder = lastSep > 0 ? archive.substring(0, lastSep) : (this.ui.diagOutputPath || this.meta.sptPath);
        if (!folder) return;
        try {
            await ApiService.systemOpen(folder);
        } catch (err) {
            this.showToast(`Could not open folder: ${err.message}`, 'error');
        }
    },

    /**
     * Prompts for confirmation before clearing CheckModsExtended cache and state via `cleanAppData()`.
     * @returns {void}
     */
    requestCleanAppData() {
        if (this.isWorkspaceBusy) return;
        if (typeof this.openConfirmDialog === 'function') {
            this.openConfirmDialog({
                title: 'Clear Cache & Reset State',
                message: 'Clear cached scans, ignored updates, confirmed matches, and logs? Your mod backups in the backups folder will be preserved.',
                confirmLabel: 'Clear Cache & Reset',
                confirmVariant: 'danger',
                onConfirm: () => this.cleanAppData()
            });
            return;
        }
        this.cleanAppData();
    },

    /**
     * Clears application cache and state via `/api/system/clean` and runs a fresh scan.
     * @returns {Promise<import('../types.js').MessageResponse|null>}
     */
    async cleanAppData() {
        if (this.isWorkspaceBusy) return null;
        this.ui.cleaning = true;
        let res = null;
        try {
            if (typeof this.clearDriftTimer === 'function') {
                this.clearDriftTimer();
            }
            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }
            res = await ApiService.cleanAppData();
            this.mods = [];
            this.misplacedMods = [];
            this.selectedMod = null;
            this.selectedModIds = [];
            this.ui.lastSelectedKey = null;
            this.ignores = [];
            this.confirmedMatches = [];
            this.backups.modalItems = [];
            this.backups.inspectorItems = [];
            this.updater.planResults = [];
            this.updater.installResults = [];
            this.ui.driftDetected = false;
            this.ui.lastDiagArchivePath = '';
            this.meta.lastScan = null;
            if (typeof this.ensureValidInspectorTab === 'function') {
                this.ensureValidInspectorTab();
            }
            if (typeof this.updateFilteredMods === 'function') {
                this.updateFilteredMods();
            }
            this.closeModals();
            this.showToast(res.message || res.Message || 'Application cache and state cleared.', 'success');
        } catch (err) {
            this.showToast(`Cache cleanup failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.ui.cleaning = false;
        }
        if (this.meta.sptVersion) {
            await this.handleScan();
        }
        return res;
    },

    /**
     * Loads previously saved SPT installation paths from `localStorage`.
     * @returns {void}
     */
    loadSavedSptPaths() {
        try {
            if (typeof localStorage === 'undefined') return;
            const raw = localStorage.getItem('cme-saved-spt-paths');
            if (!raw) {
                this.ui.savedSptPaths = [];
                return;
            }
            const parsed = JSON.parse(raw);
            if (Array.isArray(parsed)) {
                this.ui.savedSptPaths = parsed
                    .filter(item => item && typeof item.path === 'string' && item.path.trim())
                    .map(item => ({
                        path: item.path.trim(),
                        name: item.name || getFolderDisplayName(item.path),
                        sptVersion: item.sptVersion || null
                    }));
            }
        } catch (err) {
            this.ui.savedSptPaths = [];
        }
    },

    /**
     * Adds or updates an SPT installation entry in `ui.savedSptPaths` and `localStorage`.
     * @param {string} path - Validated SPT installation path.
     * @param {string|null} [sptVersion=null] - Detected SPT version for the path.
     * @returns {void}
     */
    rememberSptPath(path, sptVersion = null) {
        if (!path || !path.trim()) return;
        const cleanPath = path.trim();
        const key = normalizePathKey(cleanPath);
        const existing = Array.isArray(this.ui.savedSptPaths) ? [...this.ui.savedSptPaths] : [];
        const idx = existing.findIndex(item => normalizePathKey(item.path) === key);
        const entry = {
            path: cleanPath,
            name: getFolderDisplayName(cleanPath),
            sptVersion: sptVersion || (idx >= 0 ? existing[idx].sptVersion : null)
        };
        if (idx >= 0) {
            existing.splice(idx, 1, entry);
        } else {
            existing.unshift(entry);
        }
        this.ui.savedSptPaths = existing;
        try {
            if (typeof localStorage !== 'undefined') {
                localStorage.setItem('cme-saved-spt-paths', JSON.stringify(this.ui.savedSptPaths));
            }
        } catch (err) {
            // Ignore storage quota errors
        }
    },

    /**
     * Removes a saved SPT installation path from `ui.savedSptPaths` and `localStorage`.
     * @param {string} path - Path to remove.
     * @returns {void}
     */
    removeSavedSptPath(path) {
        const key = normalizePathKey(path);
        this.ui.savedSptPaths = (this.ui.savedSptPaths || []).filter(item => normalizePathKey(item.path) !== key);
        try {
            if (typeof localStorage !== 'undefined') {
                localStorage.setItem('cme-saved-spt-paths', JSON.stringify(this.ui.savedSptPaths));
            }
        } catch (err) {
            // Ignore storage errors
        }
    },

    /**
     * Returns whether a path matches the currently active `meta.sptPath`.
     * @param {string|null|undefined} path - Candidate SPT directory path.
     * @returns {boolean}
     */
    isCurrentSptPath(path) {
        if (!path || !this.meta.sptPath) return false;
        return normalizePathKey(path) === normalizePathKey(this.meta.sptPath);
    },

    /**
     * Toggles the saved SPT installation path switcher popover and closes conflicting menus.
     * @returns {void}
     */
    togglePathSwitcher() {
        this.ui.showToolsMenu = false;
        this.ui.showPathSwitcher = !this.ui.showPathSwitcher;
        if (this.ui.showPathSwitcher && this.meta.sptPath && this.meta.sptVersion) {
            this.rememberSptPath(this.meta.sptPath, this.meta.sptVersion);
        }
    },

    /**
     * Handles ArrowUp/ArrowDown/Home/End keyboard navigation across `role="option"` items in the saved paths listbox.
     * @param {KeyboardEvent} e - Keydown event fired inside `.saved-paths-list`.
     * @returns {void}
     */
    handleSavedPathKeydown(e) {
        if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(e.key)) return;
        const container = e.currentTarget;
        if (!container) return;
        const options = Array.from(container.querySelectorAll('[role="option"]'));
        if (options.length === 0) return;

        const currentIdx = options.indexOf(document.activeElement);
        let nextIdx = currentIdx;
        if (e.key === 'ArrowDown') {
            nextIdx = currentIdx === -1 ? 0 : (currentIdx + 1) % options.length;
        } else if (e.key === 'ArrowUp') {
            nextIdx = currentIdx === -1 ? options.length - 1 : (currentIdx - 1 + options.length) % options.length;
        } else if (e.key === 'Home') {
            nextIdx = 0;
        } else if (e.key === 'End') {
            nextIdx = options.length - 1;
        }

        e.preventDefault();
        options[nextIdx].focus();
    },

    /**
     * Opens the native OS folder picker and switches the active SPT installation to the selected folder.
     * @returns {Promise<import('../types.js').SetSptPathResponse|null>}
     */
    async pickSptFolder() {
        this.ui.pickingFolder = true;
        try {
            const res = await ApiService.pickFolder(this.ui.pathInput || this.meta.sptPath || null);
            const supported = res.supported ?? res.Supported ?? true;
            const cancelled = res.cancelled ?? res.Cancelled ?? false;
            const pickedPath = res.path || res.Path || null;

            if (!supported) {
                this.showToast('Native folder picker is only available on Windows. Enter the path manually.', 'info');
                return null;
            }

            if (cancelled || !pickedPath) {
                return null;
            }

            this.ui.pathInput = '';
            const applied = await this.setSptPath(pickedPath);
            if (applied) {
                this.ui.showPathSwitcher = false;
            }
            return applied;
        } catch (err) {
            this.showToast(`Folder picker failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.ui.pickingFolder = false;
        }
    },

    /**
     * Opens the native OS folder picker and writes the chosen path into the specified settings or diagnostics input.
     * @param {'diag'|'appdata'} targetType - Destination form field identifier.
     * @returns {Promise<string|null>} Selected directory path, or `null` when cancelled or on error.
     */
    async pickFolderForInput(targetType) {
        this.ui.pickingFolder = true;
        try {
            const initial = targetType === 'diag'
                ? (this.ui.diagOutputPath || this.meta.sptPath || null)
                : (this.settings?.AppPaths?.AppDataDirectory || this.meta.sptPath || null);
            const res = await ApiService.pickFolder(initial);
            const pickedPath = res.path || res.Path || null;
            const cancelled = res.cancelled ?? res.Cancelled ?? false;
            if (!cancelled && pickedPath) {
                if (targetType === 'diag') {
                    this.ui.diagOutputPath = pickedPath;
                } else if (targetType === 'appdata' && this.settings?.AppPaths) {
                    this.settings.AppPaths.AppDataDirectory = pickedPath;
                }
            }
            return pickedPath;
        } catch (err) {
            this.showToast(`Folder picker failed: ${err.message}`, 'error');
            return null;
        } finally {
            this.ui.pickingFolder = false;
        }
    },

    /**
     * Validates and switches the active SPT installation path via `/api/system/path`, loading cached results or scanning.
     * @param {string|null} [newPath=null] - Target path; defaults to `ui.pathInput`.
     * @returns {Promise<import('../types.js').SetSptPathResponse|null>}
     */
    async setSptPath(newPath = null) {
        if (this.isWorkspaceBusy) return null;
        const targetPath = newPath || this.ui.pathInput;
        if (!targetPath || !targetPath.trim()) {
            this.showToast('Please enter a valid directory path', 'warning');
            return null;
        }

        this.ui.switchingPath = true;
        let res = null;
        let shouldScan = false;
        try {
            res = await ApiService.setSptPath(targetPath.trim());

            // Only clear previous folder's state after backend validates the new SPT installation
            if (typeof this.clearDriftTimer === 'function') {
                this.clearDriftTimer();
            }
            if (this.ui.localScanController) {
                this.ui.localScanController.abort();
            }
            this.mods = [];
            this.misplacedMods = [];
            this.selectedMod = null;
            this.selectedModIds = [];
            this.ui.lastSelectedKey = null;
            this.ignores = [];
            this.updater.planResults = [];
            this.updater.installResults = [];
            this.backups.modalItems = [];
            this.backups.inspectorItems = [];
            this.confirmedMatches = [];
            this.ui.diagOutputPath = '';
            this.ui.lastDiagArchivePath = '';
            this.meta.lastScan = null;
            this.ui.driftDetected = false;
            if (typeof this.ensureValidInspectorTab === 'function') {
                this.ensureValidInspectorTab();
            }
            if (typeof this.updateFilteredMods === 'function') {
                this.updateFilteredMods();
            }

            this.meta.sptPath = res.sptPath || res.SptPath;
            this.meta.sptVersion = res.sptVersion || res.SptVersion;
            this.ui.pathInput = '';
            this.ui.showPathSwitcher = false;
            this.rememberSptPath(this.meta.sptPath, this.meta.sptVersion);

            if (typeof this.loadConfirmedMatches === 'function') {
                await this.loadConfirmedMatches();
            }

            // Check if we already have a cached scan for this specific SPT folder
            const cacheData = await ApiService.fetchCache();
            const responseData = cacheData?.response || cacheData?.Response;
            const cachedAt = cacheData?.cachedAtUtc || cacheData?.CachedAtUtc;
            const cachedSptVer = responseData?.sptVersion || responseData?.SptVersion;

            if (cacheData && responseData && (!this.meta.sptVersion || !cachedSptVer || cachedSptVer === this.meta.sptVersion)) {
                this.mods = responseData.mods || responseData.Mods || [];
                const cachedMisplaced = responseData.misplacedMods || responseData.MisplacedMods || cacheData?.lastScanResult?.misplacedMods || cacheData?.misplacedMods;
                this.misplacedMods = this.normalizeMisplacedMods(cachedMisplaced);
                this.meta.lastScan = cachedAt ? new Date(cachedAt).getTime() : Date.now();
                this.showToast(`Switched to ${this.meta.sptPath} (loaded ${this.mods.length} cached mods).`, 'success');
                if (typeof this.scheduleDriftCheck === 'function') {
                    this.scheduleDriftCheck(500);
                }
            } else {
                this.showToast(`SPT path switched to: ${this.meta.sptPath}`, 'success');
                shouldScan = Boolean(this.meta.sptVersion);
            }
        } catch (err) {
            this.showToast(`Failed to switch SPT path: ${err.message}`, 'error');
            return null;
        } finally {
            this.ui.switchingPath = false;
        }

        if (shouldScan) {
            await this.handleScan();
        }
        return res;
    }
};
