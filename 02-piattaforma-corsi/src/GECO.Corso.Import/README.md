# GECO.Corso.Import

Strumento da riga di comando per preparare le lezioni su un PC e caricarle sul server. È alternativo al caricamento dal pannello web.

**Dipende da:** [Domain](../GECO.Corso.Domain/README.md). Richiede `ffmpeg` per convertire e `ssh`/`scp` per caricare.
**Lo usa:** [Infrastructure](../GECO.Corso.Infrastructure/README.md), che ne riusa la conversione.

Comandi: `convert` (converte), `upload` (carica e verifica i file con un'impronta sha256), `status` (confronta lo stato). Le opzioni sono in [Program.cs](Program.cs).

| File | Contenuto |
|---|---|
| [LessonFolderParser.cs](LessonFolderParser.cs) | Riconosce lezioni, sottotitoli e allegati dai nomi delle cartelle |
| [Converter.cs](Converter.cs) | Conversione di una lezione |
| [FfmpegArgsBuilder.cs](FfmpegArgsBuilder.cs) | Qualità video e parametri di `ffmpeg` |
| [SrtToVtt.cs](SrtToVtt.cs) | Sottotitoli nel formato letto dai browser |
| [Uploader.cs](Uploader.cs) | Caricamento e verifica |

Il formato prodotto è HLS: il video è diviso in piccoli segmenti a più qualità, così il lettore si adatta alla connessione.

Le cartelle predefinite in `Program.cs` si cambiano con le opzioni.
