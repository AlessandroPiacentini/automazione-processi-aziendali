// Copia negli appunti. Parte direttamente dal clic (non dal server): i browser, e Safari in particolare,
// accettano la copia solo se avviene mentre dura il tocco dell'utente. Se l'accesso agli appunti è bloccato,
// si usa il metodo vecchio con un campo nascosto.
(function () {
  'use strict';

  function alternativa(testo) {
    var a = document.createElement('textarea');
    a.value = testo;
    a.setAttribute('readonly', '');
    a.style.cssText = 'position:fixed;top:0;left:0;opacity:0;font-size:16px'; // 16 px: iOS non ingrandisce la pagina
    document.body.appendChild(a);
    a.focus();
    a.select();
    a.setSelectionRange(0, testo.length);
    var ok = false;
    try { ok = document.execCommand('copy'); } catch (e) { ok = false; }
    document.body.removeChild(a);
    return ok;
  }

  document.addEventListener('click', function (e) {
    var b = e.target.closest ? e.target.closest('[data-copia]') : null;
    if (!b) return;
    var testo = b.getAttribute('data-copia') || '';
    var conferma = b.getAttribute('data-copia-ok') || 'Copiato.';
    var esito = document.querySelector('[data-copia-esito]');

    function fine(ok) {
      if (esito) esito.textContent = ok ? conferma : 'Non riesco a copiare: tieni premuto sul testo e copialo a mano.';
    }

    if (navigator.clipboard && window.isSecureContext) {
      navigator.clipboard.writeText(testo).then(function () { fine(true); }, function () { fine(alternativa(testo)); });
    } else {
      fine(alternativa(testo));
    }
  });
})();
