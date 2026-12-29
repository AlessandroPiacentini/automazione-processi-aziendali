# Rete di sicurezza cross-documento — netto su foto degradata

Punto debole di R3: gli importi non hanno un checksum, solo l'accordo cross-documento può
catturare un errore di cifra "plausibile". Misurato su `busta-paga-privata-forte.jpg`
(severità più alta dello spike) contro il valore vero (già estratto da un certificato di
stipendio simulato).

- Netto vero (ground truth): `1650.00`
- Netto letto dalla foto degradata: `1650.00`
- Discordante: False
- Intercettato dal disaccordo cross-documento: False
- Sospensione richiesta (HIL): False

**Esito**: Nessuna discrepanza in questo run: la foto degradata è risultata comunque leggibile correttamente sul netto — il meccanismo non è stato esercitato da questo caso specifico.