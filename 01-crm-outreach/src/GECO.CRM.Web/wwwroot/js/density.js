window.gecoDensity = {
    get: function () {
        return localStorage.getItem('geco-crm-density') || 'compact';
    },
    set: function (value) {
        localStorage.setItem('geco-crm-density', value);
    }
};
