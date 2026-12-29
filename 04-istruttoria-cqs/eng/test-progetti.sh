#!/bin/bash
# Test non-Integration di OGNI progetto di tests/, uno alla volta (F1.7). Usato dalla pipeline e in locale.
# Uso: eng/test-progetti.sh <cartella-repo> <cartella-risultati>
# Variabili: GECO_ESCLUSI  progetti da non eseguire (separati da virgola, senza prefisso GECO.Omni.)      [default: Cqs.Certification.Tests, non ermetico; Cqs.Server.PlaywrightTests, richiede i browser Playwright installati E GECO.Omni.Cqs.Server già compilato in Release come processo standalone (F3.11) — non solo --no-build di se stesso]
#            GECO_ZERO_OK  progetti che legittimamente eseguono ZERO test con il filtro (tutti Integration) [default: nessuno]
#            GECO_TIMEOUT  secondi per progetto [default 900]
# Esito: 0 = tutti verdi; 1 = un progetto ha test falliti o e' andato in timeout, oppure ha eseguito zero test senza essere in GECO_ZERO_OK.
# Richiede che la soluzione sia gia' compilata in Release (usa --no-build). Scrive un .trx per progetto in <cartella-risultati>/trx.
REPO="${1:-.}"; OUT="${2:-artifacts/test}"
ESCL=",${GECO_ESCLUSI-Cqs.Certification.Tests,Cqs.Server.PlaywrightTests},"; ZERO_OK=",${GECO_ZERO_OK-},"; TMO="${GECO_TIMEOUT:-900}"
OUT="$(mkdir -p "$OUT/trx" && cd "$OUT" && pwd)"; cd "$REPO" || exit 1
: > "$OUT/riepilogo.txt"
progetti=0; verdi=0; problemi=""
for d in tests/GECO.Omni.*.Tests; do
  [ -d "$d" ] || continue
  P="$(basename "$d" | sed 's/^GECO\.Omni\.//')"
  case "$ESCL" in *",$P,"*) echo "$P | ESCLUSO" >> "$OUT/riepilogo.txt"; continue ;; esac
  progetti=$((progetti+1))
  timeout "$TMO" dotnet test "$d" --no-build -c Release --filter "Category!=Integration&Category!=Smoke" \
    --logger "trx;LogFileName=$P.trx" --results-directory "$OUT/trx" --nologo -v q > "$OUT/$P.txt" 2>&1
  codice=$?
  riga="$(grep -E 'Passed!|Failed!' "$OUT/$P.txt" | tail -1)"
  if [ "$codice" -eq 124 ]; then riga="TIMEOUT ${TMO}s"; problemi="$problemi $P(timeout)"
  elif [ -z "$riga" ]; then
    riga="0 TEST ESEGUITI (exit=$codice)"
    case "$ZERO_OK" in *",$P,"*) ;; *) problemi="$problemi $P(zero-test)" ;; esac
  else
    p_="$(echo "$riga" | sed -E 's/.*Passed:[ ]+([0-9]+).*/\1/')"; f_="$(echo "$riga" | sed -E 's/.*Failed:[ ]+([0-9]+),.*/\1/')"
    verdi=$((verdi+p_)); [ "$f_" -gt 0 ] && problemi="$problemi $P(${f_}-falliti)"
  fi
  echo "$P | $riga" >> "$OUT/riepilogo.txt"
done
echo "progetti: $progetti | test verdi: $verdi | problemi:${problemi:- nessuno}"
[ -z "$problemi" ]
