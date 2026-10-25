/**
 * Exporter & System Maintenance Component module.
 * Provides mod reporting (JSON, Markdown, Discord code block), diagnostic bundle export,
 * cache clearing, and runtime SPT installation path configuration.
 */
import { ApiService } from '../services/api.js';

export const exporterMethods = {
    copyModsList(e) {
        const list = this.mods.map(m => `- ${m.name || m.localName} (v${m.localVersion || 'Unknown'}) - ${m.status}`).join('\n');
        navigator.clipboard.writeText(list).then(() => {
            this.showToast('Copied!', 'success');
        }).catch(() => {
            this.showToast('Failed to copy to clipboard', 'error');
        });
    },

    exportJson() {
        const exportData = {
            appVersion: this.meta.appVersion,
            sptVersion: this.meta.sptVersion,
            sptPath: this.meta.sptPath,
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

    exportMarkdown() {
        const lines = [
            `# SPT Installed Mods Summary`,
            `- **SPT Version:** ${this.meta.sptVersion || 'Unknown'}`,
            `- **App Version:** ${this.meta.appVersion || 'Unknown'}`,
            `- **Exported:** ${new Date().toLocaleString()}`,
            `- **Total Mods:** ${this.mods.length} (${this.updatesAvailable.length} updates available)`,
            '',
            '| Mod | Author | Version | Latest | Status | Type |',
            '|---|---|---|---|---|---|'
        ];
        for (const m of this.mods) {
            const typeStr = m.isPaired ? 'Paired' : (m.isServerMod ? 'Server' : 'Client');
            lines.push(`| ${m.name || m.localName || 'Unknown'} | ${m.author || 'Unknown'} | ${m.localVersion || '—'} | ${m.latestVersion || '—'} | ${m.status} | ${typeStr} |`);
        }
        const md = lines.join('\n');
        navigator.clipboard.writeText(md).then(() => {
            this.showToast('Markdown summary copied to clipboard!', 'success');
        }).catch(() => {
            this.showToast('Failed to copy Markdown to clipboard', 'error');
        });
        return md;
    },

    exportDiscordSummary() {
        const sptVer = this.meta.sptVersion || 'Unknown';
        const appVer = this.meta.appVersion || 'Unknown';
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
                problemLines.push(`- [Update Available] **${m.name || m.localName}** (v${m.localVersion || '?'} ➔ v${m.latestVersion || '?'})`);
            }
        }
        if (incompatibleCount > 0) {
            for (const m of this.incompatibleMods) {
                const reason = m.incompatibilityReason || 'Not compatible with current SPT';
                problemLines.push(`- [Incompatible] **${m.name || m.localName}** (v${m.localVersion || '?'}) — ${reason}`);
            }
        }
        if (blockedCount > 0) {
            for (const m of this.updatesBlocked) {
                const reason = m.blockReason ? m.blockReason.replace(/_/g, ' ') : 'Blocked by dependencies';
                problemLines.push(`- [Blocked] **${m.name || m.localName}** (v${m.localVersion || '?'}) — ${reason}`);
            }
        }
        if (misplacedCount > 0) {
            for (const m of (this.misplacedMods || [])) {
                problemLines.push(`- [Misplaced] **${m.modsLabel || m.foundPath}** — ${m.reason}`);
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
                const statusStr = m.isIgnored ? 'Ignored' : m.status;
                lines.push(`- ${m.name || m.localName} (v${m.localVersion || 'Unknown'}) [${typeStr}] — ${statusStr}`);
            }
        }

        const summary = lines.join('\n');
        this.ui.discordReportMarkdown = summary;
        this.ui.showDiscordModal = true;

        if (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
            navigator.clipboard.writeText(summary).then(() => {
                this.showToast('Discord support summary copied to clipboard.', 'success');
            }).catch(() => {
                this.showToast('Discord support summary copied to clipboard.', 'info');
            });
        } else {
            this.showToast('Discord support summary copied to clipboard.', 'info');
        }

        return summary;
    },

    openDiagnosticsModal() {
        this.ui.lastFocus = document.activeElement;
        if (!this.ui.diagOutputPath && this.meta.sptPath) {
            this.ui.diagOutputPath = this.meta.sptPath;
        }
        this.ui.lastDiagArchivePath = '';
        this.ui.showDiagnosticsModal = true;
    },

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
            throw err;
        } finally {
            this.ui.diagExporting = false;
        }
    },

    downloadDiagnosticsBrowser() {
        const link = document.createElement('a');
        link.href = '/api/system/diag/download';
        link.download = '';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        this.showToast('Downloading diagnostic bundle in browser…', 'info');
    },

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

    async cleanAppData() {
        try {
            const res = await ApiService.cleanAppData();
            this.showToast(res.message || res.Message || 'Application cache and state cleared.', 'success');
            await this.handleScan();
            return res;
        } catch (err) {
            this.showToast(`Cache cleanup failed: ${err.message}`, 'error');
            throw err;
        }
    },

    async cleanCache() {
        return await this.cleanAppData();
    },

    async setSptPath(newPath = null) {
        const targetPath = newPath || this.ui.pathInput;
        if (!targetPath || !targetPath.trim()) {
            this.showToast('Please enter a valid directory path', 'warning');
            return null;
        }

        try {
            const res = await ApiService.setSptPath(targetPath.trim());
            this.meta.sptPath = res.sptPath || res.SptPath;
            this.meta.sptVersion = res.sptVersion || res.SptVersion;
            this.ui.pathInput = '';
            this.showToast(`SPT path switched to: ${this.meta.sptPath}`, 'success');
            await this.handleScan();
            return res;
        } catch (err) {
            this.showToast(`Failed to switch SPT path: ${err.message}`, 'error');
            throw err;
        }
    }
};
