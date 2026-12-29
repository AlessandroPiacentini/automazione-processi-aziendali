#!/usr/bin/env bash
# Compila tutte le soluzioni e lancia i test. Uso: bash strumenti/verifica.sh
# Esclusi: test che chiamano un modello AI vero (Certification, Category=Integration/Smoke) o un browser (Playwright).
cd "$(dirname "$0")/.." || exit 1
esito=0
for s in 01-crm-outreach/GECO.CRM.slnx 02-piattaforma-corsi/GECO.Corso.slnx 04-istruttoria-cqs/GECO.Omni.Cqs.slnx 05-workforce/GECO.Omni.Workforce.slnx; do
  echo "Compilo $s"
  dotnet build "$s" -c Release -v q --nologo -clp:ErrorsOnly || exit 1
done
prova() {
  uscita="$(dotnet test "$1" --no-build -c Release --nologo -v q --filter 'Category!=Integration&Category!=Smoke' 2>&1)"
  codice=$?
  echo "$(basename "$1") | $(echo "$uscita" | grep -E 'Passed!|Failed!' | tail -1)"
  [ $codice -eq 0 ] || echo "$uscita" | grep 'FAIL'
  return $codice
}
export -f prova
ls -d 0[1245]-*/tests/*Tests | grep -vE 'Certification|Playwright' | xargs -P 4 -I{} bash -c 'prova {}' || esito=1
(cd 03-sales-copilot && python -m pytest tests -q -p no:cacheprovider) || esito=1
(cd 06-produzione-video && python -m pytest tests -q -p no:cacheprovider) || esito=1
[ $esito -eq 0 ] && echo "Tutto verde." || echo "Ci sono test falliti."
exit $esito
