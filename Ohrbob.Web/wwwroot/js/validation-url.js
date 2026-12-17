// jQuery Validate's built-in URL regex rejects valid self-hosted feed hosts
// (single-label names like "testcasts", localhost, and private IPs).
// Use the browser URL parser to match native type="url" validation instead.
if (window.jQuery && jQuery.validator) {
    jQuery.validator.methods.url = function (value, element) {
        if (this.optional(element)) return true;
        try {
            var url = new URL(value);
            return url.protocol === 'http:' || url.protocol === 'https:';
        } catch (e) {
            return false;
        }
    };
}
