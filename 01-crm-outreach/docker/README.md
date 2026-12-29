# Avvio con Docker

| File | A cosa serve |
|---|---|
| [`docker-compose.yml`](docker-compose.yml) | Avvia il portale e il Worker, con un volume condiviso per l'archivio |
| [`.env.example`](.env.example) | Elenco delle variabili da compilare in un file `.env`, che git ignora |
| [`app.sh`](app.sh) | Aggiorna il codice, ricostruisce le immagini e riavvia |

Prima serve la rete `docker network create geco-net`. Il login richiede un server OIDC esterno.
