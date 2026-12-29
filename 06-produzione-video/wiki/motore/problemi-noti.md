# Problemi noti

## Audio e tagli
| Problema | Causa | Soluzione |
|---|---|---|
| Ultima sillaba mozzata | whisper chiude le parole qualche decimo prima | La fine segue la voce fino al silenzio vero |
| Rientra l'inizio della parola dopo | Due parole attaccate | Tenere la frase intera, o fissare il punto con `fissi_out` |
| Errori e borbottii rimasti | whisper non trascrive ciò che è detto piano | Cercare voce nelle pause lunghe; v3 la segnala come `voce_non_trascritta` |
| Un taglio breve rientra | L'estensione dei bordi lo riassorbe | `tagli_fissi` in `tagli.json`: si applicano per ultimi |
| Si toglie "taglia" e sparisce una frase buona | whisper su un file lungo mette la parola nel posto sbagliato | Trascrizione a pezzi sui silenzi |
| Il controllo segnala parole che non esistono | Errore della ritrascrizione | Il controllo riascolta senza suggerimenti prima di bloccare |
| Pezzo di respiro udibile dopo un taglio | L'arrotondamento al fotogramma cade nel respiro | Il fotogramma si sceglie fuori dai respiri |
| Audio in ritardo di circa 30 ms | Filtri audio | `render_audio` misura il ritardo e lo toglie |

## Video
| Problema | Causa | Soluzione |
|---|---|---|
| Immagine slavata | Ripresa in HDR | Conversione in SDR (`filtro_hdr`) |
| Qualità più bassa dell'originale | Doppia codifica | File intermedio senza perdita |
| ffmpeg "Cannot allocate memory" | Espressione con oltre 100 termini in fila | `unione()` la costruisce ad albero |
| "The filename or extension is too long" | Riga di comando oltre il limite di Windows | Il filtro si passa da file |
| Schermo in anticipo | La registrazione parte dopo la camera | `fps=30:start_time=0` dopo lo scarto |
| Schermo in ritardo da un certo punto | Registrazione con un tratto in più | Confrontare i due audio a finestre lungo tutta la durata |
| File di 0 byte | Decodifica hardware non disponibile | Togliere `-hwaccel auto` |
