# Messa in linea

- [`compose.yaml`](compose.yaml): il servizio e i suoi volumi.
- [`.env.example`](.env.example): le variabili da compilare in un file `.env`, che git ignora.

Le chiavi Stripe reali sono rifiutate all'avvio finché `STRIPE_ALLOW_LIVE` non è `true`: evita incassi veri per errore durante le prove.
