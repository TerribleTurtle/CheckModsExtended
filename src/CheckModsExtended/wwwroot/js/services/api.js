import { logToConsole } from '../utils.js';

/**
 * Extracts a human-readable error message from a failed HTTP response body.
 * @param {Response} response - Fetch response object.
 * @param {string} fallbackMessage - Default error message when response body has no error payload.
 * @returns {Promise<string>}
 */
async function parseErrorMessage(response, fallbackMessage) {
    const fallback = fallbackMessage || `HTTP error! Status: ${response.status}`;
    try {
        const text = await response.text();
        if (!text) return fallback;
        try {
            const parsed = JSON.parse(text);
            if (parsed && typeof parsed === 'object') {
                const msg = parsed.error || parsed.Error || parsed.message || parsed.Message;
                if (typeof msg === 'string' && msg.trim()) {
                    return msg;
                }
            }
        } catch {
            if (text.trim()) {
                return `${fallback}: ${text.trim()}`;
            }
        }
    } catch {
        // Ignore response body read error
    }
    return fallback;
}

/**
 * Performs a lightweight local file scan.
 * @param {AbortSignal} [signal] - Optional abort signal to cancel the request.
 * @returns {Promise<import('../types.js').LocalScanResponse>} Local mods and misplaced-mod report found on disk.
 */
export async function fetchLocalScan(signal) {
    const response = await fetch('/api/local', { signal });
    if (!response.ok) throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
    return await response.json();
}

/**
 * Fetches application status metadata, active SPT path/version, and app update availability.
 * @returns {Promise<import('../types.js').StatusResponse|null>} Status metadata (`status`, `version`, `sptVersion`, `latestAppVersion`, `appUpdateAvailable`, `sptPath`), or `null` on error.
 */
export async function fetchStatus() {
    try {
        const response = await fetch('/api/status');
        if (!response.ok) throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
        return await response.json();
    } catch (err) {
        logToConsole(`Error connecting to core: ${err}`, 'error');
        return null;
    }
}

/**
 * Initiates a new scan against the Forge API and returns the analyzed results.
 * @returns {Promise<import('../types.js').ScanResponse>} The scan result containing analyzed mods and misplaced-mod report.
 */
export async function fetchScan() {
    const response = await fetch('/api/scan', { method: 'POST' });
    if (!response.ok) throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
    return await response.json();
}

/**
 * Fetches the list of ignored mod updates.
 * @returns {Promise<import('../types.js').IgnoredUpdate[]>} Array of ignored update entries.
 */
export async function fetchIgnores() {
    const response = await fetch('/api/ignores');
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to fetch ignore list'));
    return await response.json();
}

/**
 * Adds a mod update to the ignore list.
 * @param {string|number} id - Forge API mod ID.
 * @param {string} localVersion - Currently installed version.
 * @param {string} latestVersion - Remote latest version to suppress.
 * @param {string|null} [name=null] - Optional mod display name.
 * @param {string|null} [localGuid=null] - Optional local mod GUID.
 * @returns {Promise<void>}
 */
export async function ignoreMod(id, localVersion, latestVersion, name = null, localGuid = null) {
    const payload = { id: parseInt(id, 10), localVersion, latestVersion };
    if (name) payload.name = name;
    if (localGuid) payload.localGuid = localGuid;
    const response = await fetch('/api/ignore', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to update ignore list'));
}

/**
 * Removes all ignore entries for a mod from the ignore list.
 * @param {string|number} id - Forge API mod ID.
 * @returns {Promise<void>}
 */
export async function unignoreMod(id) {
    const response = await fetch(`/api/ignore/${id}`, {
        method: 'DELETE'
    });
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to update ignore list'));
}

/**
 * Opens a given target URL or local directory on the host system.
 * @param {string} target - The URL or local path to open.
 * @returns {Promise<void>}
 */
export async function systemOpen(target) {
    const response = await fetch('/api/system/open', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ target: target })
    });
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to open target'));
}

/**
 * Fetches the cached mod scan snapshot for the active SPT installation.
 * @returns {Promise<import('../types.js').ScanCacheRecord|null>} The cached scan record, or `null` if no valid cache exists.
 */
export async function fetchCache() {
    try {
        const response = await fetch('/api/cache');
        if (!response.ok) {
            if (response.status === 404) return null;
            throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
        }
        return await response.json();
    } catch (err) {
        logToConsole(`Error fetching cache: ${err}`, 'error');
        return null;
    }
}

/**
 * Fetches the current settings JSON object from the backend.
 * @returns {Promise<Record<string, any>>} The settings object.
 */
export async function fetchSettings() {
    const response = await fetch('/api/settings');
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to fetch settings'));
    return await response.json();
}

/**
 * Persists the updated settings object to the backend.
 * @param {Record<string, any>} settings - The updated settings object.
 * @returns {Promise<void>}
 */
export async function saveSettings(settings) {
    const response = await fetch('/api/settings', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(settings, null, 2)
    });
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to save settings'));
}

/**
 * Confirms or rejects a candidate mod match.
 * @param {string} localGuid - Local GUID of the mod.
 * @param {boolean} accept - Whether to accept the candidate match.
 * @param {number|null} [apiModId=null] - Optional explicit Forge API mod ID when re-linking.
 * @returns {Promise<import('../types.js').ModDto>} Updated mod DTO after confirmation or rejection.
 */
export async function confirmModMatch(localGuid, accept, apiModId = null) {
    const payload = { localGuid, accept };
    if (apiModId !== null && apiModId !== undefined) {
        payload.apiModId = apiModId;
    }
    const res = await fetch('/api/confirm', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Confirm failed (${res.status})`));
    }
    return res.json();
}

/**
 * Fetches all manually confirmed mod matches.
 * @returns {Promise<import('../types.js').ConfirmedMatchDto[]>} Persisted confirmed match mappings.
 */
export async function fetchConfirmedMatches() {
    const res = await fetch('/api/confirmed-matches');
    if (!res.ok) throw new Error(await parseErrorMessage(res, `Failed to fetch confirmed matches (${res.status})`));
    return res.json();
}

/**
 * Unlinks a previously confirmed mod match.
 * @param {string} localGuid - Local GUID of the mod to unlink.
 * @returns {Promise<import('../types.js').ModDto|import('../types.js').MessageResponse>} Updated unlinked mod DTO, or a message response if not in memory.
 */
export async function unlinkConfirmedMatch(localGuid) {
    const res = await fetch('/api/confirm/unlink', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ localGuid })
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Unlink failed (${res.status})`));
    }
    return res.json();
}

/**
 * Previews mod updates (dry run) without modifying disk files.
 * @param {import('../types.js').UpdateModsRequest} [payload={}] - Update planning request options.
 * @returns {Promise<import('../types.js').UpdateModsResponse>} Update planning results.
 */
export async function planUpdates(payload = {}) {
    const res = await fetch('/api/updates/plan', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to plan updates (${res.status})`));
    }
    return res.json();
}

/**
 * Executes download and installation of mod updates.
 * @param {import('../types.js').UpdateModsRequest} [payload={}] - Update installation request options.
 * @returns {Promise<import('../types.js').UpdateModsResponse>} Update installation results.
 */
export async function installUpdates(payload = {}) {
    const res = await fetch('/api/updates/install', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to install updates (${res.status})`));
    }
    return res.json();
}

/**
 * Retrieves mod backup archives for the active SPT installation.
 * @param {string|null} [mod=null] - Optional mod name or ID filter.
 * @returns {Promise<import('../types.js').BackupsResponse>} Backups response payload.
 */
export async function getBackups(mod = null) {
    const url = mod ? `/api/backups?mod=${encodeURIComponent(mod)}` : '/api/backups';
    const res = await fetch(url);
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to fetch backups (${res.status})`));
    }
    return res.json();
}

/**
 * Restores a mod backup from an archive.
 * @param {import('../types.js').RestoreBackupRequest} [payload={}] - Restore request payload.
 * @returns {Promise<import('../types.js').RestoreBackupResponse>} Restore outcome including any synchronized `updatedMod`.
 */
export async function restoreBackup(payload = {}) {
    const res = await fetch('/api/backups/restore', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to restore backup (${res.status})`));
    }
    return res.json();
}

/**
 * Creates manual backups for specified or all installed mods.
 * @param {import('../types.js').CreateBackupRequest} [payload={}] - Create backup request payload.
 * @returns {Promise<import('../types.js').CreateBackupResponse>} Backup creation summary.
 */
export async function createBackup(payload = {}) {
    const res = await fetch('/api/backups/create', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to create backup (${res.status})`));
    }
    return res.json();
}

/**
 * Sets or switches the active SPT installation directory.
 * @param {string} path - Target SPT directory path.
 * @returns {Promise<import('../types.js').SetSptPathResponse>} Validated SPT path and version response.
 */
export async function setSptPath(path) {
    const res = await fetch('/api/system/path', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ path })
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to set SPT path (${res.status})`));
    }
    return res.json();
}

/**
 * Opens the native OS folder selection dialog on the host machine.
 * @param {string|null} [initialPath=null] - Optional starting directory path.
 * @returns {Promise<import('../types.js').PickFolderResponse>} Folder picker result (`path`, `cancelled`, `supported`).
 */
export async function pickFolder(initialPath = null) {
    const body = initialPath && initialPath.trim()
        ? JSON.stringify({ initialPath: initialPath.trim() })
        : undefined;
    const res = await fetch('/api/system/pick-folder', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to open folder picker (${res.status})`));
    }
    return res.json();
}

/**
 * Exports an application diagnostic `.zip` bundle to disk.
 * @param {string|null} [outputDirectory=null] - Optional destination directory or `.zip` file path.
 * @returns {Promise<import('../types.js').DiagExportResponse>} Diagnostic export response containing `archivePath` and `message`.
 */
export async function exportDiagnostics(outputDirectory = null) {
    const body = outputDirectory && outputDirectory.trim() ? JSON.stringify({ outputDirectory: outputDirectory.trim() }) : undefined;
    const res = await fetch('/api/system/diag', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to export diagnostics (${res.status})`));
    }
    return res.json();
}

/**
 * Clears cached scan data, ignored updates, confirmed matches, logs, and in-memory scan state while preserving mod backups.
 * @returns {Promise<import('../types.js').MessageResponse>} Status message confirming cleanup.
 */
export async function cleanAppData() {
    const res = await fetch('/api/system/clean', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' }
    });
    if (!res.ok) {
        throw new Error(await parseErrorMessage(res, `Failed to clean app data (${res.status})`));
    }
    return res.json();
}

export const ApiService = {
    fetchLocalScan,
    fetchStatus,
    fetchScan,
    fetchIgnores,
    ignoreMod,
    unignoreMod,
    systemOpen,
    fetchCache,
    fetchSettings,
    saveSettings,
    confirmModMatch,
    fetchConfirmedMatches,
    unlinkConfirmedMatch,
    planUpdates,
    installUpdates,
    getBackups,
    restoreBackup,
    createBackup,
    setSptPath,
    pickFolder,
    exportDiagnostics,
    cleanAppData
};
