window.gecoSidebar = {
    get: function () {
        var stored = localStorage.getItem('geco-crm-sidebar-collapsed');
        if (stored !== null) {
            return stored === 'true';
        }
        return window.innerWidth < 1100;
    },
    // AppSidebar e AppTopbar sono due "isole" InteractiveServer separate (sorelle, non
    // genitore/figlio): non possono scambiarsi EventCallback/parametri Blazor. Il collasso
    // attraversa il confine via localStorage + CustomEvent sul window.
    toggle: function () {
        var next = !this.get();
        localStorage.setItem('geco-crm-sidebar-collapsed', String(next));
        window.dispatchEvent(new CustomEvent('geco-sidebar-toggle', { detail: next }));
        return next;
    },
    subscribe: function (dotNetRef) {
        window.addEventListener('geco-sidebar-toggle', function (e) {
            dotNetRef.invokeMethodAsync('OnSidebarToggled', e.detail);
        });
    }
};
