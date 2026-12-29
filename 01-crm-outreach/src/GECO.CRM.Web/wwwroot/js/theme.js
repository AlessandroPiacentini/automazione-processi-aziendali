window.gecoTheme = {
    // 'auto' = nessun attributo esplicito: tokens.css segue @media (prefers-color-scheme) da solo.
    apply: function (mode) {
        var html = document.documentElement;
        localStorage.setItem('geco-crm-theme', mode);
        if (mode === 'auto') {
            html.removeAttribute('data-theme');
            html.setAttribute('data-bs-theme', window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
        } else {
            html.setAttribute('data-theme', mode);
            html.setAttribute('data-bs-theme', mode);
        }
    },
    current: function () {
        return localStorage.getItem('geco-crm-theme') || 'auto';
    },
    toggle: function () {
        var resolved = document.documentElement.getAttribute('data-theme')
            || (window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
        var next = resolved === 'dark' ? 'light' : 'dark';
        this.apply(next);
        return next;
    }
};
