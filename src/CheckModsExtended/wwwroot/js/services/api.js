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
 * @param {AbortSignal} [signal]
 * @returns {Promise<Object>} Local mods found on disk.
 */
export async function fetchLocalScan(signal) {
    const response = await fetch('/api/local', { signal });
    if (!response.ok) throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
    return await response.json();
}

/**
 * Fetches the current status of the application.
 * @returns {Promise<Object|null>} The status object (e.g., version, scan state) or null on error.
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
 * Initiates a new scan and fetches the results.
 * @returns {Promise<Object>} The scan result containing the parsed mod data.
 */
export async function fetchScan() {
    const response = await fetch('/api/scan', { method: 'POST' });
    if (!response.ok) throw new Error(await parseErrorMessage(response, `HTTP error! Status: ${response.status}`));
    return await response.json();
}

/**
 * Fetches the list of ignored mods.
 * @returns {Promise<Array<Object>>} Array of ignored mod objects.
 */
export async function fetchIgnores() {
    const response = await fetch('/api/ignores');
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to fetch ignore list'));
    return await response.json();
}

/**
 * Adds a mod to the ignore list.
 * @param {string|number} id - Mod API ID.
 * @param {string} localVersion - Currently installed version.
 * @param {string} latestVersion - Latest version available.
 * @param {string|null} [name] - Optional mod display name.
 * @param {string|null} [localGuid] - Optional local mod GUID.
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
 * Removes a mod from the ignore list.
 * @param {string|number} id - Mod API ID.
 * @returns {Promise<void>}
 */
export async function unignoreMod(id) {
    const response = await fetch(`/api/ignore/${id}`, {
        method: 'DELETE'
    });
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to update ignore list'));
}

/**
 * Opens a given target URL or local directory in the host system.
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
 * Fetches the cached mod scan results.
 * @returns {Promise<Object|null>} The cached scan response or null if no cache exists.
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
 * Fetches the current settings from the backend.
 * @returns {Promise<Object>} The settings object.
 */
export async function fetchSettings() {
    const response = await fetch('/api/settings');
    if (!response.ok) throw new Error(await parseErrorMessage(response, 'Failed to fetch settings'));
    return await response.json();
}

/**
 * Saves the settings object to the backend.
 * @param {Object} settings - The updated settings object.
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
 * @param {boolean} accept - Whether to accept candidate match.
 * @param {number|null} [apiModId=null] - Optional explicit Forge API mod ID when re-linking.
 * @returns {Promise<Object>}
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
 * @returns {Promise<Array<Object>>}
 */
export async function fetchConfirmedMatches() {
    const res = await fetch('/api/confirmed-matches');
    if (!res.ok) throw new Error(await parseErrorMessage(res, `Failed to fetch confirmed matches (${res.status})`));
    return res.json();
}

/**
 * Unlinks a previously confirmed mod match.
 * @param {string} localGuid - Local GUID of the mod to unlink.
 * @returns {Promise<Object>}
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
 * Previews updates (dry run) without modifying disk files.
 * @param {Object} [payload={}] - Update request payload.
 * @returns {Promise<Object>} Update planning results.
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
 * Executes installation of mod updates.
 * @param {Object} [payload={}] - Update request payload.
 * @returns {Promise<Object>} Update installation results.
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
 * Retrieves mod backup archives.
 * @param {string|null} [mod=null] - Optional mod name or id filter.
 * @returns {Promise<Object>} Backups response.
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
 * Restores a mod backup from archive.
 * @param {Object} [payload={}] - Restore request payload.
 * @returns {Promise<Object>} Restore result.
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
 * Creates manual backups for specified or all mods.
 * @param {Object} [payload={}] - Create backup request payload.
 * @returns {Promise<Object>} Backup creation result.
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
 * @param {string} path - Target directory path.
 * @returns {Promise<Object>} Set path response.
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
 * @returns {Promise<Object>} Pick folder response with { path, cancelled, supported }.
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
 * Exports application diagnostic zip bundle.
 * @param {string|null} [outputDirectory] - Optional destination directory or .zip file path.
 * @returns {Promise<Object>} Diagnostic export response.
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
 * Clears application cache and temporary scan state.
 * @returns {Promise<Object>} Clean result.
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
