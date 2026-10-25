/**
 * Server-Sent Events (SSE) Progress Service.
 * Manages /api/scan/progress stream subscriptions and updates Alpine component state.
 */

/**
 * Maps raw or JSON-deserialized ScanProgress payload onto the component state.
 * @param {Object} component - Alpine modManager component instance.
 * @param {Object} data - Parsed ScanProgress payload.
 */
export function mapScanProgress(component, data) {
    if (!component || !data) return;

    const text = data.text !== undefined ? data.text : (data.Text !== undefined ? data.Text : '');
    const rawProgress = data.progress !== undefined ? data.progress : (data.Progress !== undefined ? data.Progress : null);
    const phase = data.phase !== undefined ? data.phase : (data.Phase !== undefined ? data.Phase : null);
    const current = data.current !== undefined ? data.current : (data.Current !== undefined ? data.Current : null);
    const total = data.total !== undefined ? data.total : (data.Total !== undefined ? data.Total : null);
    const activeItem = data.activeItem !== undefined ? data.activeItem : (data.ActiveItem !== undefined ? data.ActiveItem : null);
    const isRateLimited = Boolean(data.isRateLimited !== undefined ? data.isRateLimited : (data.IsRateLimited !== undefined ? data.IsRateLimited : false));
    const rateLimitRetrySeconds = data.rateLimitRetrySeconds !== undefined ? data.rateLimitRetrySeconds : (data.RateLimitRetrySeconds !== undefined ? data.RateLimitRetrySeconds : null);

    if (component.ui) {
        component.ui.scanPhase = phase;
        component.ui.scanCurrent = current;
        component.ui.scanTotal = total;
        component.ui.scanActiveItem = activeItem;
        component.ui.isRateLimited = isRateLimited;
        component.ui.rateLimitRetrySeconds = rateLimitRetrySeconds;
    }

    let targetProgress = component.loaderProgress;

    if (text !== undefined && text !== '') {
        component.loaderText = text;
        const lowerText = text.toLowerCase();
        if (lowerText.includes('rate limit')) {
            // Keep steady while showing rate-limit cooldown
        } else if (lowerText.includes('validating spt') || lowerText.includes('checking for spt')) {
            component.loaderPhase = 0;
            targetProgress = Math.max(targetProgress, 5);
        } else if (lowerText.includes('loading mods') || lowerText.includes('scanning') || lowerText.includes('reconciling')) {
            component.loaderPhase = 0;
            targetProgress = Math.max(targetProgress, 12);
        } else if (lowerText.includes('verifying forge')) {
            component.loaderPhase = 1;
            targetProgress = Math.max(targetProgress, 15);
        } else if (lowerText.includes('enriching') || lowerText.includes('compatibility')) {
            component.loaderPhase = 2;
            targetProgress = Math.max(targetProgress, 60);
        } else if (lowerText.includes('dependencies') || lowerText.includes('resolving')) {
            component.loaderPhase = 3;
            targetProgress = Math.max(targetProgress, 65);
        }
    }

    if (rawProgress !== undefined && rawProgress !== null && rawProgress >= 0) {
        const clampedRaw = Math.min(100, Math.max(0, rawProgress));
        if (component.loaderPhase === 1) {
            targetProgress = Math.max(targetProgress, 15 + (clampedRaw * 0.42));
        } else if (component.loaderPhase === 2) {
            targetProgress = Math.max(targetProgress, 60 + (clampedRaw * 0.05));
        } else if (component.loaderPhase === 3) {
            targetProgress = Math.max(targetProgress, 65 + (clampedRaw * 0.34));
        } else {
            targetProgress = Math.max(targetProgress, clampedRaw);
        }
        component._lastRawProgress = clampedRaw;
    }

    component.loaderProgress = Math.min(99, Math.max(component.loaderProgress || 0, targetProgress));
}

/**
 * Subscribes to the /api/scan/progress SSE endpoint.
 * @param {Object} component - Alpine modManager component instance.
 * @returns {EventSource}
 */
export function subscribeScanProgress(component) {
    if (component.loaderEventSource) {
        component.loaderEventSource.close();
        component.loaderEventSource = null;
    }

    component.loaderProgress = 2;
    component.loaderPhase = 0;
    component._lastRawProgress = 0;
    component.loaderText = '> Initiating workspace scan…';
    if (component.ui) {
        component.ui.scanPhase = 'init';
        component.ui.scanCurrent = 0;
        component.ui.scanTotal = 0;
        component.ui.scanActiveItem = null;
        component.ui.isRateLimited = false;
        component.ui.rateLimitRetrySeconds = null;
    }

    const eventSource = new EventSource('/api/scan/progress');
    component.loaderEventSource = eventSource;

    eventSource.onmessage = (event) => {
        try {
            const data = JSON.parse(event.data);
            mapScanProgress(component, data);
        } catch (e) {
            console.error('Error parsing progress data', e);
        }
    };

    eventSource.onerror = (err) => {
        // EventSource will auto-reconnect or close when scan finishes
    };

    return eventSource;
}

/**
 * Closes the active scan progress SSE connection and marks completion.
 * @param {Object} component - Alpine modManager component instance.
 */
export function stopScanProgress(component) {
    if (component.loaderEventSource) {
        component.loaderEventSource.close();
        component.loaderEventSource = null;
    }
    component.loaderProgress = 100;
    component.loaderText = '> SCAN COMPLETE';
    if (component.ui) {
        component.ui.scanPhase = null;
        component.ui.isRateLimited = false;
        component.ui.rateLimitRetrySeconds = null;
        component.ui.scanActiveItem = null;
    }
}
