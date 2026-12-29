// F3.11 — Interfaccia dell'operatore. Vanilla JS, nessun framework, nessuna build (D-08:
// "evolvere l'interfaccia esistente" — stesso stile di App.IstruttoriaDemoWeb/wwwroot, host e API
// diversi). Parla SOLO con /api/v1 pubblica (mai un accesso diretto a repository/servizi interni).
import * as pdfjsLib from './lib/pdfjs/pdf.min.mjs';
pdfjsLib.GlobalWorkerOptions.workerSrc = './lib/pdfjs/pdf.worker.min.mjs';

const $ = s => document.querySelector(s);
const $$ = s => Array.from(document.querySelectorAll(s));

// --- Sessione (JWT in sessionStorage — POC, mai localStorage: la chiave sparisce con la scheda) ----
const Sessione = {
  get token() { return sessionStorage.getItem('accessToken'); },
  get ruolo() { return sessionStorage.getItem('ruolo'); },
  get utente() { return sessionStorage.getItem('utente'); },
  imposta(risposta, utente) {
    sessionStorage.setItem('accessToken', risposta.access_token);
    sessionStorage.setItem('ruolo', risposta.ruolo);
    sessionStorage.setItem('utente', utente);
  },
  pulisci() { sessionStorage.clear(); },
};

// --- Client API — un solo punto di chiamata, sempre /api/v1, sempre con Authorization se presente ---
async function api(percorso, opzioni = {}) {
  const intestazioni = Object.assign({}, opzioni.headers || {});
  if (Sessione.token) intestazioni['Authorization'] = 'Bearer ' + Sessione.token;
  if (opzioni.corpo !== undefined) intestazioni['Content-Type'] = 'application/json';
  const risposta = await fetch('/api/v1' + percorso, {
    method: opzioni.metodo || 'GET',
    headers: intestazioni,
    body: opzioni.corpo !== undefined ? JSON.stringify(opzioni.corpo) : opzioni.form,
  });
  if (risposta.status === 204) return null;
  const testo = await risposta.text();
  const dati = testo ? JSON.parse(testo) : null;
  if (!risposta.ok) {
    const messaggio = (dati && (dati.detail || dati.title)) || `Errore HTTP ${risposta.status}`;
    const errore = new Error(messaggio);
    errore.status = risposta.status;
    errore.corpo = dati;
    throw errore;
  }
  return dati;
}

function chiaveIdempotenza() { return crypto.randomUUID(); }

// --- Login -----------------------------------------------------------------------------------
$('#btnLogin').addEventListener('click', async () => {
  const utente = $('#loginUtente').value.trim();
  const password = $('#loginPassword').value;
  $('#loginErrore').classList.add('nascosto');
  try {
    const risposta = await api('/auth/accedi', { metodo: 'POST', corpo: { nome_utente: utente, password } });
    Sessione.imposta(risposta, utente);
    avviaApp();
  } catch (e) {
    $('#loginErrore').textContent = e.message;
    $('#loginErrore').classList.remove('nascosto');
  }
});

$('#loginPassword').addEventListener('keydown', e => { if (e.key === 'Enter') $('#btnLogin').click(); });

function mostraLogin() {
  $('#vistaLogin').classList.remove('nascosto');
  $('#vistaApp').classList.add('nascosto');
  $('#sessione').textContent = '';
}

function avviaApp() {
  $('#vistaLogin').classList.add('nascosto');
  $('#vistaApp').classList.remove('nascosto');
  $('#sessione').innerHTML = `${Sessione.utente} · <span class="badge neutro">${Sessione.ruolo}</span> <button id="btnEsci">Esci</button>`;
  $('#btnEsci').addEventListener('click', () => { Sessione.pulisci(); mostraLogin(); });
  applicaVisibilitaPerRuolo();
  caricaPratiche();
}

function applicaVisibilitaPerRuolo() {
  // docs/architettura/api-integrazione.md §4: revisore è sola lettura ovunque — i controlli di scrittura non
  // vengono nemmeno mostrati (l'API li rifiuterebbe comunque: doppia barriera, non solo estetica).
  const soloLettura = Sessione.ruolo === 'revisore' || Sessione.ruolo === 'amministratore-definizioni';
  $('#nuovaDefinizioneId').closest('.card').classList.toggle('nascosto', soloLettura);
}

// --- Tab -----------------------------------------------------------------------------------
$$('.tabs button').forEach(b => b.addEventListener('click', () => {
  $$('.tabs button').forEach(x => x.classList.remove('attivo'));
  b.classList.add('attivo');
  $('#tabPratiche').classList.toggle('nascosto', b.dataset.tab !== 'pratiche');
  $('#tabDefinizioni').classList.toggle('nascosto', b.dataset.tab !== 'definizioni');
}));

// --- Elenco pratiche ---------------------------------------------------------------------------
async function caricaPratiche() {
  const risposta = await api('/pratiche?limite=50');
  const corpo = $('#tabellaPratiche tbody');
  corpo.innerHTML = '';
  $('#praticheVuoto').classList.toggle('nascosto', risposta.pratiche.length > 0);
  for (const p of risposta.pratiche) {
    const riga = document.createElement('tr');
    riga.className = 'clic';
    riga.innerHTML = `<td>${p.id}</td><td>${p.riferimento_esterno ?? ''}</td><td>${p.variante}</td>
      <td><span class="badge neutro">${p.stato}</span></td><td>${p.data_istruttoria}</td><td>${new Date(p.creata_il).toLocaleString('it-IT')}</td>`;
    riga.addEventListener('click', () => apriPratica(p.id));
    corpo.appendChild(riga);
  }
}
$('#btnRicaricaPratiche').addEventListener('click', caricaPratiche);

$('#btnCreaPratica').addEventListener('click', async () => {
  const corpo = {
    definizione_id: $('#nuovaDefinizioneId').value.trim(),
    variante: $('#nuovaVariante').value.trim() || null,
    data_istruttoria: $('#nuovaData').value || null,
    riferimento_esterno: $('#nuovoRiferimento').value.trim() || null,
  };
  try {
    const pratica = await api('/pratiche', { metodo: 'POST', corpo, headers: { 'Idempotency-Key': chiaveIdempotenza() } });
    await caricaPratiche();
    apriPratica(pratica.id);
  } catch (e) {
    alert('Creazione pratica non riuscita: ' + e.message);
  }
});

// --- Dettaglio pratica ---------------------------------------------------------------------------
let praticaCorrente = null;
let esecuzioneCorrenteId = null;
let esitoApertoRegistrato = new Set();

async function apriPratica(id) {
  praticaCorrente = await api(`/pratiche/${id}`);
  $('#cardDettaglioPratica').classList.remove('nascosto');
  $('#dettaglioPraticaId').textContent = id;
  $('#dettaglioPraticaStato').textContent = praticaCorrente.stato;
  $('#dettaglioPraticaStato').className = 'badge neutro';
  await caricaDocumenti();
  $('#pipelineNodi').innerHTML = '';
  $('#areaEsito').innerHTML = '';
  $('#tabellaRegistro').classList.add('nascosto');
  apriFlussoEventi(id);
  if (praticaCorrente.stato === 'in-revisione' || praticaCorrente.stato === 'decisa') {
    try { await mostraEsito(id); } catch { /* nessuna istruttoria conclusa ancora — normale */ }
  }
}

async function caricaDocumenti() {
  const corpo = $('#tabellaDocumenti tbody');
  corpo.innerHTML = '';
  for (const d of praticaCorrente.documenti) {
    const riga = document.createElement('tr');
    riga.innerHTML = `<td>${d.id}</td><td>${d.tipo_documento_id}</td><td>${d.nome_file}</td><td>${d.stato}</td>`;
    corpo.appendChild(riga);
  }
}

$('#btnCarica').addEventListener('click', async () => {
  const file = $('#uploadFile').files[0];
  const tipo = $('#uploadTipo').value.trim();
  if (!file || !tipo) { alert('Servono un file e un tipo documento.'); return; }
  const form = new FormData();
  form.append('file', file);
  form.append('tipo_documento', tipo);
  try {
    await api(`/pratiche/${praticaCorrente.id}/documenti`, { metodo: 'POST', form, headers: { 'Idempotency-Key': chiaveIdempotenza() } });
    praticaCorrente = await api(`/pratiche/${praticaCorrente.id}`);
    await caricaDocumenti();
    $('#uploadFile').value = '';
  } catch (e) {
    alert('Caricamento non riuscito: ' + e.message);
  }
});

$('#btnAvviaIstruttoria').addEventListener('click', async () => {
  try {
    await api(`/pratiche/${praticaCorrente.id}/istruttorie`, { metodo: 'POST', headers: { 'Idempotency-Key': chiaveIdempotenza() } });
    $('#pipelineNodi').innerHTML = '';
    $('#areaEsito').innerHTML = '';
    // Bug reale trovato nel percorso di verifica manuale (F3.11): al primo apriPratica() lo stream
    // SSE si apre PRIMA che esista un'esecuzione — il backend lo chiude subito, per progetto
    // (IstruttorieEndpoints.cs: "nessuna esecuzione ancora avviata... stream vuoto che si chiude
    // subito"). Senza questa riapertura, l'avanzamento non appariva mai: stessa correzione già
    // presente sul percorso di ricalcolo (apriCorrezione, sotto).
    apriFlussoEventi(praticaCorrente.id);
  } catch (e) {
    alert('Avvio istruttoria non riuscito: ' + e.message);
  }
});

// --- Avanzamento — SSE ("stage"/"esito"/"fine", vocabolario REALE dell'host — vedi
// IstruttoriaWorker.TraduciEvento: non "passo"/"documento" come indicato altrove nella
// documentazione dell'API, corretta con questo WP, vedi docs/architettura/api-integrazione.md).
//
// NON si usa EventSource: il gruppo di route di /pratiche/{id}/eventi richiede autenticazione
// (RequireAuthorization a livello di gruppo, IstruttorieEndpoints.cs) e l'API standard EventSource
// non permette di impostare l'intestazione Authorization — un token in query string sarebbe
// un'alternativa comune ma peggiore (finisce nei log di accesso). Lettore SSE manuale su fetch +
// ReadableStream, stesso protocollo (righe "event:"/"data:", evento vuoto separa un blocco dal
// successivo) — dichiarato: nessuna riconnessione automatica da Last-Event-ID come farebbe
// EventSource nativo, non necessaria per la durata di un singolo avanzamento osservato dalla UI.
let controllerFlusso = null;

function apriFlussoEventi(praticaId) {
  if (controllerFlusso) controllerFlusso.abort();
  controllerFlusso = new AbortController();
  leggiFlussoEventi(praticaId, controllerFlusso.signal).catch(err => {
    if (err.name !== 'AbortError') console.error('flusso eventi interrotto', err);
  });
}

async function leggiFlussoEventi(praticaId, segnale) {
  const risposta = await fetch(`/api/v1/pratiche/${praticaId}/eventi`, {
    headers: { Authorization: 'Bearer ' + Sessione.token },
    signal: segnale,
  });
  if (!risposta.ok || !risposta.body) return;
  const lettore = risposta.body.getReader();
  const decodificatore = new TextDecoder();
  let buffer = '';
  while (true) {
    const { value, done } = await lettore.read();
    if (done) break;
    buffer += decodificatore.decode(value, { stream: true });
    let indice;
    while ((indice = buffer.indexOf('\n\n')) !== -1) {
      const blocco = buffer.slice(0, indice);
      buffer = buffer.slice(indice + 2);
      let tipo = 'message', dati = '';
      for (const riga of blocco.split('\n')) {
        if (riga.startsWith('event:')) tipo = riga.slice(6).trim();
        else if (riga.startsWith('data:')) dati += riga.slice(5).trim();
      }
      if (!dati) continue;
      await gestisciEventoFlusso(tipo, dati, praticaId);
    }
  }
}

async function gestisciEventoFlusso(tipo, dati, praticaId) {
  if (tipo === 'stage') {
    renderStage(JSON.parse(dati));
  } else if (tipo === 'esito') {
    $('#dettaglioPraticaStato').textContent = 'in-revisione';
  } else if (tipo === 'fine') {
    praticaCorrente = await api(`/pratiche/${praticaId}`);
    $('#dettaglioPraticaStato').textContent = praticaCorrente.stato;
    try { await mostraEsito(praticaId); } catch (err) { console.error(err); }
    if (controllerFlusso) controllerFlusso.abort();
  }
}

const NOMI_PASSO = {
  ingresso: 'Ingresso', estrazione: 'Estrazione', validatori: 'Validatori', confronti: 'Confronti',
  aml: 'AML/PEP', giudice: 'Coerenza', 'calcoli-completezza': 'Calcoli', decisione: 'Decisione', emissione: 'Emissione',
};

function renderStage(payload) {
  let nodo = $(`.nodo[data-capacita="${CSS.escape(payload.capacita)}"]`);
  if (!nodo) {
    nodo = document.createElement('span');
    nodo.className = 'nodo';
    nodo.dataset.capacita = payload.capacita;
    $('#pipelineNodi').appendChild(nodo);
  }
  const stato = payload.stato === 'work' ? 'work' : payload.stato;
  nodo.className = 'nodo ' + stato;
  nodo.textContent = (NOMI_PASSO[payload.capacita] || payload.capacita) + (stato !== 'work' ? ` — ${stato}` : '…');
  if (payload.dettaglio) nodo.title = payload.dettaglio;
}

// --- Esito con cause (F3.6) -----------------------------------------------------------------------
async function mostraEsito(praticaId) {
  const busta = await api(`/pratiche/${praticaId}/esito`);
  esecuzioneCorrenteId = busta.esecuzione.id;

  // F3.11 (06-misurazione-poc.md §3.6): "esito.aperto" alla PRIMA apertura di questa schermata per
  // questa esecuzione — una sola volta per esecuzione, lato client (il server accetta comunque più
  // chiamate, ogni apertura è un fatto vero).
  const chiaveAperto = `${praticaId}:${busta.esecuzione.id}`;
  if (!esitoApertoRegistrato.has(chiaveAperto)) {
    esitoApertoRegistrato.add(chiaveAperto);
    api(`/pratiche/${praticaId}/esito/aperto`, { metodo: 'POST' }).catch(() => { /* telemetria, mai bloccante */ });
  }

  const area = $('#areaEsito');
  const classeBadge = { proposta_di_delibera: 'verde', bloccato: 'rosso', calcolo_sfavorevole: 'rosso', errore_tecnico: 'rosso' }[busta.esito.classe] || 'ambra';

  const renderCause = (titolo, elenco) => elenco.length === 0 ? '' : `
    <h2>${titolo}</h2>
    <ul>${elenco.map(c => `<li><strong>${c.codice}</strong>: ${c.messaggio}</li>`).join('')}</ul>`;

  area.innerHTML = `
    <h2>Esito — esecuzione ${busta.esecuzione.numero} (${busta.esecuzione.tipo})</h2>
    <p><span class="badge ${classeBadge}">${busta.esito.classe}</span> <strong>${busta.esito.titolo}</strong></p>
    <p>${busta.esito.motivazione}</p>
    ${renderCause('Cause', busta.esito.cause)}
    ${renderCause('Segnalazioni', busta.esito.segnalazioni)}
    ${renderCause('Informazioni', busta.esito.informazioni)}
    <h2>Documenti e campi</h2>
    <div id="areaDocumentiCampi"></div>
    <h2>Correzioni</h2>
    <div id="areaCorrezioni"></div>
    <div class="riga" style="margin-top:10px">
      <button class="primario nascosto" id="btnApriDecisione">Decidi</button>
    </div>`;

  renderDocumentiCampi(busta);
  await renderCorrezioni(praticaId);

  // Decisione ammessa solo da in-revisione e solo per istruttore/approvatore (docs/architettura/api-integrazione.md §4)
  const puoDecidere = praticaCorrente.stato === 'in-revisione' && (Sessione.ruolo === 'istruttore' || Sessione.ruolo === 'approvatore');
  const btnDecidi = $('#btnApriDecisione');
  btnDecidi.classList.toggle('nascosto', !puoDecidere);
  btnDecidi.addEventListener('click', () => $('#dialogoDecisione').showModal());
}

function renderDocumentiCampi(busta) {
  const area = $('#areaDocumentiCampi');
  area.innerHTML = '';
  for (const doc of busta.documenti) {
    const box = document.createElement('div');
    box.style.marginBottom = '14px';
    const campiHtml = doc.campi.map(c => `
      <div class="campo ${c.stato}">
        <span class="nome">${c.nome}</span>
        <span class="valore${c.riquadro || c.pagina ? ' clic' : ''}" data-doc="${doc.id}" data-campo="${c.nome}">${c.valore ?? '—'}</span>
        <span class="badge ${c.stato}">${c.stato}</span>
        <button class="secondario btnCorreggi" data-doc="${doc.id}" data-campo="${c.nome}" data-valore="${c.valore ?? ''}">Correggi</button>
      </div>`).join('');
    box.innerHTML = `<h3 style="margin:6px 0">${doc.tipo} — ${doc.nome_file} <span class="badge neutro">${doc.stato_lettura}</span></h3>${campiHtml}`;
    area.appendChild(box);
  }
  $$('.valore.clic').forEach(el => el.addEventListener('click', () => apriDocumento(el.dataset.doc, el.dataset.campo, busta)));
  $$('.btnCorreggi').forEach(el => el.addEventListener('click', () => apriCorrezione(el.dataset.doc, el.dataset.campo, el.dataset.valore)));
}

async function renderCorrezioni(praticaId) {
  const elenco = await api(`/pratiche/${praticaId}/correzioni`);
  const area = $('#areaCorrezioni');
  if (elenco.length === 0) { area.innerHTML = '<p class="muto">Nessuna correzione registrata.</p>'; return; }
  area.innerHTML = `<table><thead><tr><th>Documento</th><th>Campo</th><th>Originale</th><th>Corretto</th><th>Autore</th><th>Data</th><th>Motivazione</th></tr></thead>
    <tbody>${elenco.map(c => `<tr><td>${c.documento_id ?? ''}</td><td>${c.nome_campo}</td><td>${c.valore_originale ?? ''}</td><td>${c.valore_corretto}</td><td>${c.autore}</td><td>${new Date(c.data).toLocaleString('it-IT')}</td><td>${c.motivazione}</td></tr>`).join('')}</tbody></table>`;
}

// --- Correzione con motivazione (F3.3) -----------------------------------------------------------
function apriCorrezione(documentoId, campo, valoreAttuale) {
  $('#correzioneDocumento').textContent = documentoId;
  $('#correzioneCampo').textContent = campo;
  $('#correzioneValore').value = valoreAttuale || '';
  $('#correzioneMotivazione').value = '';
  $('#correzioneErrore').classList.add('nascosto');
  $('#dialogoCorrezione').showModal();
  $('#btnInviaCorrezione').onclick = async () => {
    try {
      await api(`/pratiche/${praticaCorrente.id}/correzioni`, {
        metodo: 'POST',
        corpo: { documento_id: documentoId, campo, valore: $('#correzioneValore').value, motivazione: $('#correzioneMotivazione').value },
      });
      $('#dialogoCorrezione').close();
      $('#pipelineNodi').innerHTML = '';
      praticaCorrente = await api(`/pratiche/${praticaCorrente.id}`);
      $('#dettaglioPraticaStato').textContent = praticaCorrente.stato;
      apriFlussoEventi(praticaCorrente.id); // il ricalcolo riparte in coda — segui il nuovo avanzamento
    } catch (e) {
      $('#correzioneErrore').textContent = e.message;
      $('#correzioneErrore').classList.remove('nascosto');
    }
  };
}
$('#btnChiudiCorrezione').addEventListener('click', () => $('#dialogoCorrezione').close());

// --- Decisione (F3.4) -----------------------------------------------------------------------------
$('#btnChiudiDecisione').addEventListener('click', () => $('#dialogoDecisione').close());
$('#btnInviaDecisione').addEventListener('click', async () => {
  $('#decisioneErrore').classList.add('nascosto');
  try {
    await api(`/pratiche/${praticaCorrente.id}/decisioni`, {
      metodo: 'POST',
      corpo: { esito: $('#decisioneEsito').value, motivazione: $('#decisioneMotivazione').value || null },
    });
    $('#dialogoDecisione').close();
    praticaCorrente = await api(`/pratiche/${praticaCorrente.id}`);
    $('#dettaglioPraticaStato').textContent = praticaCorrente.stato;
    $('#btnApriDecisione').classList.add('nascosto');
  } catch (e) {
    $('#decisioneErrore').textContent = e.message;
    $('#decisioneErrore').classList.remove('nascosto');
  }
});

// --- Registro (F3.5) -----------------------------------------------------------------------------
$('#btnCaricaRegistro').addEventListener('click', async () => {
  const registro = await api(`/pratiche/${praticaCorrente.id}/registro`);
  $('#registroIntegrita').innerHTML = `<span class="badge ${registro.integrita_verificata ? 'pass' : 'block'}">${registro.integrita_verificata ? 'integrità verificata' : 'INTEGRITÀ NON VERIFICATA'}</span>`;
  const corpo = $('#tabellaRegistro tbody');
  corpo.innerHTML = registro.voci.map(v => `<tr><td>${new Date(v.data).toLocaleString('it-IT')}</td><td>${v.autore}</td><td>${v.azione}</td><td>${v.bersaglio}</td><td>${v.esito}</td></tr>`).join('');
  $('#tabellaRegistro').classList.remove('nascosto');
});

// --- Documento con evidenziazione del riquadro (pdf.js) --------------------------------------------
async function apriDocumento(documentoId, nomeCampo, busta) {
  const doc = busta.documenti.find(d => d.id === documentoId);
  const campo = doc?.campi.find(c => c.nome === nomeCampo);
  $('#documentoTitolo').textContent = `${doc?.tipo ?? documentoId} — ${nomeCampo}`;
  const wrap = $('#viewerCanvasWrap');
  wrap.innerHTML = '';
  if (!doc || doc.formato_non_leggibile) { /* nessun caso oggi, difesa in profondità */ }
  if (!campo || !campo.pagina) {
    $('#documentoNota').textContent = 'Nessuna pagina/riquadro disponibile per questo campo (es. scansione o campo di sistema, D4).';
    $('#dialogoDocumento').showModal();
    return;
  }
  $('#documentoNota').textContent = campo.testo_originale ? `Testo originale nel documento: "${campo.testo_originale}"` : '';
  $('#dialogoDocumento').showModal();
  try {
    const risposta = await fetch(`/api/v1/pratiche/${praticaCorrente.id}/documenti/${documentoId}/contenuto`, {
      headers: { Authorization: 'Bearer ' + Sessione.token },
    });
    if (!risposta.ok) throw new Error('contenuto non disponibile');
    const bytes = await risposta.arrayBuffer();
    const pdf = await pdfjsLib.getDocument({ data: bytes }).promise;
    const numeroPagina = Math.min(Math.max(1, campo.pagina), pdf.numPages);
    const pagina = await pdf.getPage(numeroPagina);
    const scala = Math.min(2, 760 / pagina.getViewport({ scale: 1 }).width);
    const viewport = pagina.getViewport({ scale: Math.max(scala, 0.5) });
    const canvas = document.createElement('canvas');
    canvas.width = viewport.width; canvas.height = viewport.height;
    wrap.appendChild(canvas);
    await pagina.render({ canvasContext: canvas.getContext('2d'), viewport }).promise;
    if (campo.riquadro) {
      const hi = document.createElement('div');
      hi.className = 'viewerhi';
      hi.style.left = (campo.riquadro.x * viewport.width) + 'px';
      hi.style.top = (campo.riquadro.y * viewport.height) + 'px';
      hi.style.width = (campo.riquadro.w * viewport.width) + 'px';
      hi.style.height = (campo.riquadro.h * viewport.height) + 'px';
      wrap.appendChild(hi);
    }
  } catch (e) {
    wrap.innerHTML = `<p class="errore">Impossibile mostrare il documento: ${e.message} — probabilmente non è un PDF (foto/scansione, D4: nessun riquadro disponibile per quel formato in questa versione).</p>`;
  }
}
$('#btnChiudiDocumento').addEventListener('click', () => $('#dialogoDocumento').close());

// --- Definizioni in sola lettura ---------------------------------------------------------
$('#btnCaricaDefinizione').addEventListener('click', async () => {
  try {
    const def = await api(`/definizioni/${$('#definizioneId').value.trim()}`);
    $('#definizioneJson').textContent = JSON.stringify(def, null, 2);
  } catch (e) {
    $('#definizioneJson').textContent = 'Errore: ' + e.message;
  }
});

// --- Avvio ---------------------------------------------------------------------------------------
if (Sessione.token) avviaApp(); else mostraLogin();
