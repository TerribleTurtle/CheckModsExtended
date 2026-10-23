/**
 * Escapes HTML characters in a string to prevent XSS.
 * @example escapeHtml('<div>"Hello" & ''World''</div>') // returns '&lt;div&gt;&quot;Hello&quot; &amp; &#039;World&#039;&lt;/div&gt;'
 */
export function escapeHtml(unsafe) {
    if (unsafe == null) return '';
    return unsafe
         .toString()
         .replace(/&/g, "&amp;")
         .replace(/</g, "&lt;")
         .replace(/>/g, "&gt;")
         .replace(/"/g, "&quot;")
         .replace(/'/g, "&#039;");
}

/**
 * Logs a message to the browser console.
 * @param {string} message - The message to log.
 * @param {string} [type=''] - Optional log type (e.g., 'error', 'success', 'warn').
 * @example logToConsole('Scan complete', 'success')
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
