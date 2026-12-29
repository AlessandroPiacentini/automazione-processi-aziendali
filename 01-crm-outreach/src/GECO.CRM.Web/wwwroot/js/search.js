window.gecoSearch = {
    bind: function (inputId) {
        document.addEventListener('keydown', function (e) {
            if (e.key !== '/') {
                return;
            }
            var active = document.activeElement;
            var tag = active ? active.tagName : '';
            if (tag === 'INPUT' || tag === 'TEXTAREA' || (active && active.isContentEditable)) {
                return;
            }
            var el = document.getElementById(inputId);
            if (el) {
                e.preventDefault();
                el.focus();
            }
        });
    }
};
