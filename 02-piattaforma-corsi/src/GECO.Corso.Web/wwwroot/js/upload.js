// Caricamento di file dal pannello admin (video, sottotitoli, allegati).
// I file vanno con XMLHttpRequest direttamente a /admin/api/...: i video pesano gigabyte e non devono passare da SignalR.
// Ogni "passo" è un campo file (anche più file) e un indirizzo; si eseguono in ordine e si riporta l'avanzamento a Blazor.
window.corsoUpload = (function () {
  'use strict';

  function mb(n) { return (n / 1048576).toFixed(n > 1048576 * 100 ? 0 : 1); }

  function avvia(ref, chiave, passi) {
    var file = [];
    passi.forEach(function (p) {
      var input = document.getElementById(p.inputId);
      if (input && input.files) Array.prototype.forEach.call(input.files, function (f) { file.push({ f: f, url: p.url, input: input }); });
    });
    if (file.length === 0) { ref.invokeMethodAsync('Fine', chiave, false, 'Scegli prima un file.'); return; }

    var i = 0;
    function prossimo() {
      if (i >= file.length) {
        passi.forEach(function (p) { var el = document.getElementById(p.inputId); if (el) el.value = ''; });
        ref.invokeMethodAsync('Fine', chiave, true, '');
        return;
      }
      var voce = file[i++];
      var xhr = new XMLHttpRequest();
      xhr.open('POST', voce.url);
      xhr.setRequestHeader('X-Corso-Upload', '1');
      xhr.setRequestHeader('X-File-Name', encodeURIComponent(voce.f.name));
      xhr.upload.onprogress = function (e) {
        if (!e.lengthComputable) return;
        var pct = Math.round((e.loaded * 100) / e.total);
        var quale = file.length > 1 ? ' (' + i + ' di ' + file.length + ')' : '';
        ref.invokeMethodAsync('Avanzamento', chiave, 'Caricamento ' + pct + '%' + quale + ', ' + mb(e.loaded) + ' di ' + mb(e.total) + ' MB');
      };
      xhr.onload = function () {
        if (xhr.status >= 200 && xhr.status < 300) { prossimo(); return; }
        var msg = 'Caricamento non riuscito (' + xhr.status + ').';
        if (xhr.status === 413) msg = 'Il file è troppo grande per il server.';
        try { msg = JSON.parse(xhr.responseText).errore || msg; } catch (e) { /* risposta non JSON */ }
        ref.invokeMethodAsync('Fine', chiave, false, msg);
      };
      xhr.onerror = function () { ref.invokeMethodAsync('Fine', chiave, false, 'La connessione si è interrotta durante il caricamento. Riprova.'); };
      xhr.send(voce.f);
    }
    ref.invokeMethodAsync('Avanzamento', chiave, 'Caricamento 0%');
    prossimo();
  }

  return { avvia: avvia };
})();
