window.gecoKeys = {
    _escHandler: null,
    bindEscape: function (dotNetRef) {
        this.unbindEscape();
        this._escHandler = function (e) {
            if (e.key === 'Escape') {
                dotNetRef.invokeMethodAsync('HandleEscape');
            }
        };
        document.addEventListener('keydown', this._escHandler);
    },
    unbindEscape: function () {
        if (this._escHandler) {
            document.removeEventListener('keydown', this._escHandler);
            this._escHandler = null;
        }
    }
};
