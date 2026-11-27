/**
 * Compares two version strings following SemVer 2.0 precedence, handling leading 'v' prefixes,
 * surrounding whitespace, 1- to 4-part versions (e.g. "1.0.0.0" === "1.0.0"), and pre-release tags
 * (e.g. "1.0.0-beta.1" < "1.0.0"). Build metadata (+...) is ignored.
 * @param {string|null|undefined} a
 * @param {string|null|undefined} b
 * @returns {number} Negative if a < b, 0 if equivalent, positive if a > b.
 */
export function compareSemVer(a, b) {
    const parse = (raw) => {
        const clean = String(raw || '').trim().replace(/^[vV]/, '');
        if (!clean) return { core: [0, 0, 0, 0], pre: [] };
        const withoutBuild = clean.split('+')[0];
        const dashIdx = withoutBuild.indexOf('-');
        const coreStr = dashIdx === -1 ? withoutBuild : withoutBuild.slice(0, dashIdx);
        const preStr = dashIdx === -1 ? '' : withoutBuild.slice(dashIdx + 1);
        const parts = coreStr.split('.').map(p => parseInt(p, 10));
        return {
            core: [
                Number.isNaN(parts[0]) ? 0 : parts[0],
                Number.isNaN(parts[1]) ? 0 : parts[1],
                Number.isNaN(parts[2]) ? 0 : parts[2],
                Number.isNaN(parts[3]) ? 0 : parts[3]
            ],
            pre: preStr ? preStr.split('.') : []
        };
    };

    const pa = parse(a);
    const pb = parse(b);
    for (let i = 0; i < 4; i++) {
        if (pa.core[i] !== pb.core[i]) return pa.core[i] - pb.core[i];
    }

    if (pa.pre.length === 0 && pb.pre.length === 0) return 0;
    if (pa.pre.length === 0) return 1;
    if (pb.pre.length === 0) return -1;

    const len = Math.max(pa.pre.length, pb.pre.length);
    for (let i = 0; i < len; i++) {
        if (i >= pa.pre.length) return -1;
        if (i >= pb.pre.length) return 1;
        const ia = pa.pre[i];
        const ib = pb.pre[i];
        const aNum = /^\d+$/.test(ia);
        const bNum = /^\d+$/.test(ib);
        if (aNum && bNum) {
            const diff = parseInt(ia, 10) - parseInt(ib, 10);
            if (diff !== 0) return diff;
        } else if (aNum !== bNum) {
            return aNum ? -1 : 1;
        } else if (ia !== ib) {
            return ia < ib ? -1 : 1;
        }
    }
    return 0;
}

/**
 * Logs a message to the browser console.
 * @param {string} message - The message to log.
 * @param {'error'|'warn'|''} [type=''] - Optional log severity level (`'error'`, `'warn'`, or `''` for standard log).
 * @example logToConsole('Scan complete')
 */
export function logToConsole(message, type = '') {
    if (type === 'error') {
        console.error(message);
    } else if (type === 'warn') {
        console.warn(message);
    } else {
        console.log(message);
    }
}
