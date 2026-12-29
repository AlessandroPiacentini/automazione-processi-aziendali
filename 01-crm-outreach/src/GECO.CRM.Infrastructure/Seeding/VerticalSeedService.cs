using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Seed una-tantum idempotente del verticale "cqs": crea un Playbook v1 di esempio
/// (profilo cliente, angoli, obiezioni, tetti). Rieseguibile senza effetto: se "cqs" esiste
/// già, non tocca niente.
/// </summary>
public class VerticalSeedService(IVerticalRepository verticalRepository, IPlaybookRepository playbookRepository, IUnitOfWork unitOfWork, ILogger<VerticalSeedService> logger)
{
    private const string CqsPlaybookContentJson = """
        {
          "icp": {
            "inclusioni": [
              "aziende del settore scelto"
            ],
            "esclusioni": [
              "aziende fuori settore"
            ],
            "segnali_positivi": [
              "segnale di interesse di esempio"
            ],
            "segnali_negativi": [
              "già cliente"
            ]
          },
          "fonti": [
            {
              "nome": "Sito aziendale",
              "url_pattern": "dominio aziendale",
              "come_si_naviga": "pagina contatti",
              "costo": "basso",
              "affidabilita": 3
            },
            {
              "nome": "Elenco di settore",
              "url_pattern": "elenco pubblico",
              "come_si_naviga": "ricerca per settore",
              "costo": "basso",
              "affidabilita": 3
            }
          ],
          "ruoli_bersaglio": [
            {
              "titolo": "Responsabile di funzione",
              "priorita": 1,
              "come_si_riconosce": "titolo esplicito",
              "chi_decide_davvero": true
            }
          ],
          "angoli": [
            {
              "id": "angolo-esempio-1",
              "tesi": "tesi di esempio",
              "prova": "prova di esempio",
              "quando_usarlo": "da compilare",
              "performance": "da compilare con i dati di AnalyticsService"
            },
            {
              "id": "angolo-esempio-2",
              "tesi": "seconda tesi di esempio",
              "prova": "prova di esempio",
              "quando_usarlo": "da compilare",
              "performance": "da compilare con i dati di AnalyticsService"
            }
          ],
          "obiezioni": [
            {
              "obiezione": "obiezione di esempio",
              "risposta_campione": "risposta di esempio",
              "esiti_registrati": "da compilare"
            }
          ],
          "glossario": [
            "CQS = Cessione del Quinto",
            "pratica = fascicolo di una singola cessione",
            "rete = agenti/mediatori che portano le pratiche"
          ],
          "vincoli_normativi": [
            "nessuna promessa su tempi di erogazione",
            "nessuna promessa su tassi o condizioni economiche"
          ],
          "soglie": {
            "cap_giornaliero": 25,
            "punteggio_minimo_fit": 50,
            "finestra_follow_up_giorni": 14
          },
          "constitution_ref": "regole di contatto aziendali"
        }
        """;

    public async Task<VerticalSeedResult> SeedCqsAsync(CancellationToken cancellationToken = default)
    {
        var existing = await verticalRepository.GetByKeyAsync("cqs", cancellationToken);
        if (existing is not null)
        {
            logger.LogInformation("Seed verticali: 'cqs' esiste già ({VerticalId}), nessuna modifica.", existing.Id);
            return new VerticalSeedResult(existing.Id, Created: false);
        }

        var vertical = Vertical.Create("cqs", "Cessione del Quinto");
        var playbook = Playbook.Create(
            vertical.Id,
            CqsPlaybookContentJson,
            changeReason: "Ricostruzione v1 da un playbook di esempio",
            createdBy: "Analyst");

        vertical.Activate(playbook);

        await verticalRepository.AddAsync(vertical, cancellationToken);
        await playbookRepository.AddAsync(playbook, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seed verticali: creato 'cqs' ({VerticalId}) con Playbook v1 ({PlaybookId}).", vertical.Id, playbook.Id);
        return new VerticalSeedResult(vertical.Id, Created: true);
    }
}

public record VerticalSeedResult(Guid VerticalId, bool Created);
