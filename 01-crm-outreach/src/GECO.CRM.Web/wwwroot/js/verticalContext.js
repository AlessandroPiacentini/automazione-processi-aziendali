window.gecoVerticalContext = {
    // Solo persistenza (localStorage), letta da AppTopbar al primo render per ripristinare la
    // selezione dopo un reload/nuova tab. La propagazione live tra isole mentre il circuito è vivo
    // passa dal servizio Scoped VerticalContext (C#), non da qui — vedi VerticalContext.cs.
    get: function () {
        return localStorage.getItem('geco-crm-selected-vertical') || '';
    },
    set: function (key) {
        localStorage.setItem('geco-crm-selected-vertical', key || '');
    }
};
