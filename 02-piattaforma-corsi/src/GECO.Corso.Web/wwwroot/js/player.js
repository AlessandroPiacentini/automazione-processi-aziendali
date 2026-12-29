// Player del corso: HLS (hls.js, oppure HLS nativo su Safari/iOS), qualità, velocità,
// ripresa dalla posizione salvata e invio dell'avanzamento al server.
(function () {
  'use strict';

  var PING_MS = 15000;

  function post(url, body, csrf) {
    return fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrf || '' },
      body: body ? JSON.stringify(body) : null,
      credentials: 'same-origin',
      keepalive: true
    });
  }

  function setupComplete() {
    var btn = document.querySelector('[data-complete]');
    if (!btn) return;
    btn.addEventListener('click', function () {
      btn.disabled = true;
      post('/api/lezioni/' + btn.getAttribute('data-lezione') + '/completa', null, btn.getAttribute('data-csrf'))
        .then(function (r) { btn.textContent = r.ok ? 'Lezione completata ✓' : 'Non riuscito, riprova'; btn.disabled = r.ok; })
        .catch(function () { btn.textContent = 'Non riuscito, riprova'; btn.disabled = false; });
    });
  }

  function setupPlayer() {
    var video = document.querySelector('video[data-player]');
    if (!video) return;

    var src = video.getAttribute('data-src');
    var lezione = video.getAttribute('data-lezione');
    var csrf = video.getAttribute('data-csrf');
    var start = parseInt(video.getAttribute('data-start') || '0', 10);
    var vtt = video.getAttribute('data-vtt');
    var msg = document.querySelector('[data-msg]');
    var speed = document.querySelector('[data-speed]');
    var quality = document.querySelector('[data-quality]');
    var hls = null;
    var lastSent = -1;

    function showMessage(text, withReload) {
      if (!msg) return;
      msg.textContent = text + ' ';
      if (withReload) {
        var b = document.createElement('button');
        b.type = 'button'; b.className = 'btn small'; b.textContent = 'Ricarica';
        b.addEventListener('click', function () { window.location.reload(); });
        msg.appendChild(b);
      }
    }

    function send() {
      var t = Math.floor(video.currentTime || 0);
      if (t === lastSent) return;
      lastSent = t;
      post('/api/avanzamento', { lezioneId: lezione, posizione: t }, csrf).catch(function () {});
    }

    // I sottotitoli si aggiungono DOPO che hls.js ha preso in carico il video: hls.js, appena si collega,
    // svuota i cue di tutte le tracce di testo già presenti (anche di un <track> scritto nell'HTML).
    var subsAdded = false;
    function addSubtitles() {
      if (subsAdded || !vtt) return;
      subsAdded = true;
      var t = document.createElement('track');
      t.kind = 'subtitles'; t.srclang = 'it'; t.label = 'Italiano'; t.default = true;
      t.setAttribute('src', vtt);
      video.appendChild(t);
      t.track.mode = 'showing';
    }

    var seeked = false;
    function resume() {
      if (seeked) return;
      seeked = true;
      if (start > 0) { try { video.currentTime = start; } catch (e) { /* ignora */ } }
    }
    video.addEventListener('loadedmetadata', resume);

    if (window.Hls && window.Hls.isSupported()) {
      hls = new window.Hls({ enableWorker: true });
      hls.loadSource(src);
      hls.attachMedia(video);
      hls.on(window.Hls.Events.MANIFEST_PARSED, function () {
        addSubtitles();
        if (!quality) return;
        hls.levels.forEach(function (lv, i) {
          var o = document.createElement('option');
          o.value = String(i); o.textContent = lv.height + 'p';
          quality.appendChild(o);
        });
      });
      hls.on(window.Hls.Events.ERROR, function (ev, data) {
        if (!data.fatal) return;
        var code = data.response && data.response.code;
        if (code === 403 || code === 401) showMessage('Sessione video scaduta.', true);
        else if (data.type === window.Hls.ErrorTypes.NETWORK_ERROR) hls.startLoad();
        else if (data.type === window.Hls.ErrorTypes.MEDIA_ERROR) hls.recoverMediaError();
        else showMessage('Impossibile riprodurre il video.', true);
      });
      if (quality) quality.addEventListener('change', function () { hls.currentLevel = parseInt(quality.value, 10); });
    } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
      video.src = src; // Safari / iOS: HLS nativo
      addSubtitles();
      if (quality) quality.disabled = true;
      video.addEventListener('error', function () { showMessage('Sessione video scaduta o video non disponibile.', true); });
    } else {
      showMessage('Il tuo browser non supporta questo video.', false);
    }

    if (speed) speed.addEventListener('change', function () { video.playbackRate = parseFloat(speed.value); });

    // ---- telemetria: come si guarda il video. Si manda solo cio' che e' cambiato dall'invio precedente.
    // Intervalli = pezzi di video realmente riprodotti (i salti in avanti non contano come visti).
    var T = { id: uuid(), seq: 0, iv: [], cur: null, salti: [], pause: 0, stalli: 0, secStallo: 0, errori: 0, secVel: 0, secTot: 0, last: null, prev: 0, giocato: false, stallo: null };
    var telTimer = null;
    function uuid() {
      if (window.crypto && crypto.randomUUID) return crypto.randomUUID();
      var h = '0123456789abcdef', o = '';
      for (var i = 0; i < 36; i++) o += (i === 8 || i === 13 || i === 18 || i === 23) ? '-' : h[Math.floor(Math.random() * 16)];
      return o;
    }
    function dispositivo() {
      var ua = navigator.userAgent || '';
      if (/iPad|Tablet/i.test(ua) || (/Macintosh/i.test(ua) && navigator.maxTouchPoints > 1)) return 'tablet';
      if (/Mobi|Android|iPhone/i.test(ua)) return /Android/i.test(ua) && !/Mobile/i.test(ua) ? 'tablet' : 'mobile';
      return 'desktop';
    }
    function altezza() {
      try { if (hls && hls.currentLevel >= 0 && hls.levels[hls.currentLevel]) return hls.levels[hls.currentLevel].height; } catch (e) { /* ignora */ }
      return video.videoHeight || null;
    }
    function r1(n) { return Math.round(n * 10) / 10; }

    video.addEventListener('timeupdate', function () {
      var t = video.currentTime || 0;
      if (!video.seeking) T.prev = t;
      if (video.paused || video.seeking) { T.last = null; T.cur = null; return; }
      if (T.last !== null) {
        var d = t - T.last, rate = video.playbackRate || 1;
        if (d > 0 && d <= 2.5 * rate + 0.5) {
          if (T.cur && Math.abs(T.cur[1] - T.last) < 0.05) T.cur[1] = t;
          else { T.cur = [T.last, t]; T.iv.push(T.cur); }
          T.secTot += d; T.secVel += d * rate;
        } else { T.cur = null; }
      }
      T.last = t;
    });
    video.addEventListener('playing', function () {
      T.giocato = true;
      if (T.stallo !== null) { T.stalli++; T.secStallo += (Date.now() - T.stallo) / 1000; T.stallo = null; }
    });
    video.addEventListener('waiting', function () { if (T.giocato && !video.seeking && !video.paused && T.stallo === null) T.stallo = Date.now(); });
    video.addEventListener('seeking', function () {
      T.last = null; T.cur = null; T.stallo = null;
      if (!T.giocato) return;                                   // il salto iniziale alla posizione salvata non e' una scelta dello studente
      var da = T.prev, a = video.currentTime || 0;
      if (Math.abs(a - da) >= 2) T.salti.push([r1(da), r1(a)]);
    });
    video.addEventListener('pause', function () { if (!video.ended && T.giocato) T.pause++; flush(false); });
    video.addEventListener('ended', function () { flush(true); });
    video.addEventListener('error', function () { T.errori++; });
    if (hls) hls.on(window.Hls.Events.ERROR, function (ev, data) { if (data && data.fatal) T.errori++; });

    function vuoto(finita) { return !T.iv.length && !T.salti.length && !T.pause && !T.stalli && !T.errori && !finita; }
    function flush(finita) {
      if (vuoto(finita)) return;
      var body = {
        sessione: T.id, lezioneId: lezione, seq: T.seq + 1,
        intervalli: T.iv.map(function (r) { return [r1(r[0]), r1(r[1])]; }), salti: T.salti,
        pause: T.pause, stalli: T.stalli, secondiStallo: r1(T.secStallo), errori: T.errori,
        velocita: T.secTot > 0 ? T.secVel / T.secTot : (video.playbackRate || 1),
        altezza: altezza(), dispositivo: dispositivo(), posizione: Math.floor(video.currentTime || 0), finita: !!finita
      };
      var salvato = { iv: T.iv, salti: T.salti, pause: T.pause, stalli: T.stalli, secStallo: T.secStallo, errori: T.errori, secVel: T.secVel, secTot: T.secTot };
      T.seq++; T.iv = []; T.cur = null; T.salti = []; T.pause = 0; T.stalli = 0; T.secStallo = 0; T.errori = 0; T.secVel = 0; T.secTot = 0;
      function ripristina() {   // invio non riuscito: le novita' non si perdono, partono con il prossimo
        T.iv = salvato.iv.concat(T.iv); T.salti = salvato.salti.concat(T.salti); T.pause += salvato.pause; T.stalli += salvato.stalli;
        T.secStallo += salvato.secStallo; T.errori += salvato.errori; T.secVel += salvato.secVel; T.secTot += salvato.secTot;
        T.cur = null;
      }
      post('/api/telemetria', body, csrf).then(function (r) { if (!r.ok && r.status >= 500) ripristina(); }).catch(ripristina);
    }
    video.addEventListener('play', function () { if (!telTimer) telTimer = setInterval(function () { flush(false); }, PING_MS); });
    video.addEventListener('pause', function () { if (telTimer) { clearInterval(telTimer); telTimer = null; } });
    video.addEventListener('ended', function () { if (telTimer) { clearInterval(telTimer); telTimer = null; } });
    document.addEventListener('visibilitychange', function () { if (document.visibilityState === 'hidden') flush(false); });
    window.addEventListener('pagehide', function () { flush(false); });

    var timer = null;
    video.addEventListener('play', function () { if (!timer) timer = setInterval(send, PING_MS); });
    video.addEventListener('pause', function () { send(); if (timer) { clearInterval(timer); timer = null; } });
    video.addEventListener('ended', function () { send(); if (timer) { clearInterval(timer); timer = null; } });
    document.addEventListener('visibilitychange', function () { if (document.visibilityState === 'hidden') send(); });
  }

  setupComplete();
  setupPlayer();
})();
