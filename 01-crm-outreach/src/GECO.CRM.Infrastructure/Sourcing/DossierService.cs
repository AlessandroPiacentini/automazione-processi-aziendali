using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;

namespace GECO.CRM.Infrastructure.Sourcing;

/// <summary>
/// Se il
/// dossier appena salvato ha <see cref="Dossier.InvalidatesThesis"/>, il servizio applicativo (non
/// l'entità, che non conosce Escalation/Azienda) apre automaticamente un'Escalation TesiInvalidata e
/// scarta l'Azienda con un motivo che cita il dossier — mai InLavorazione, che significherebbe
/// l'opposto di ciò che è appena successo.
/// Un dossier Completo su un contatto non ancora a
/// Risposto (o oltre, nel funnel) è rifiutato quando il playbook del verticale lo richiede.
/// </summary>
public class DossierService(
    IDossierRepository dossierRepository, IAziendaRepository aziendaRepository, IContactRepository contactRepository,
    IPlaybookRepository playbookRepository, IEscalationRepository escalationRepository, IUnitOfWork unitOfWork)
{
    /// <summary>Stage che implicano che il contatto ha già risposto in passato — non solo Risposto in senso stretto, anche i passi successivi del funnel che lo presuppongono. Interpretazione dichiarata: i criteri di accettazione testano solo Nuovo (rifiutato) e Risposto (accettato).</summary>
    private static readonly Stage[] StagesImplyingAlreadyReplied = [Stage.Risposto, Stage.CallFissata, Stage.Vinto];

    public async Task<Dossier> SaveDossierAsync(
        Guid aziendaId, Guid? contactId, DossierDepth depth, string contentJson, string sourcesJson, double confidence, bool invalidatesThesis,
        CancellationToken cancellationToken = default)
    {
        var azienda = await aziendaRepository.GetByIdAsync(aziendaId, cancellationToken)
            ?? throw new InvalidOperationException($"Azienda {aziendaId} non trovata.");

        if (depth == DossierDepth.Completo && contactId is not null)
        {
            var contact = await contactRepository.GetByIdAsync(contactId.Value, includeActivities: false, cancellationToken)
                ?? throw new InvalidOperationException($"Contatto {contactId} non trovato.");

            if (!StagesImplyingAlreadyReplied.Contains(contact.Stage))
            {
                var activePlaybook = await playbookRepository.GetActivePlaybookAsync(azienda.VerticalId, cancellationToken);
                if (PlaybookValidator.RequiresRispostaForDossierCompleto(activePlaybook?.ContentJson))
                {
                    throw new InvalidOperationException(
                        $"Dossier Completo rifiutato: il contatto è ancora in stage {contact.Stage} (non ha ancora risposto). " +
                        "La ricerca approfondita costa e va fatta solo dopo un segnale di interesse reale — cambia depth a Medio/Leggero, oppure attendi una risposta.");
                }
            }
        }

        var existing = await dossierRepository.GetActiveAsync(aziendaId, contactId, cancellationToken);
        var dossier = existing is null
            ? Dossier.Create(aziendaId, contactId, depth, contentJson, sourcesJson, confidence, invalidatesThesis)
            : existing.CreateNextVersion(depth, contentJson, sourcesJson, confidence, invalidatesThesis);

        await dossierRepository.AddAsync(dossier, cancellationToken);

        if (invalidatesThesis)
        {
            var escalation = Escalation.Create(
                EscalationType.TesiInvalidata, EscalationSeverity.Decisione,
                $"Il dossier v{dossier.Version} su '{azienda.Name}' invalida la tesi su cui si basa l'outreach.",
                $"Azienda {azienda.Id}. Confidenza dossier: {dossier.Confidence:P0}.",
                "Verificare il dossier e decidere se l'azienda va davvero esclusa dal verticale o se la tesi va corretta invece di scartata.",
                contactId: contactId, verticalId: azienda.VerticalId);
            await escalationRepository.AddAsync(escalation, cancellationToken);

            azienda.Discard($"Tesi invalidata dal dossier v{dossier.Version} (confidenza {dossier.Confidence:P0}) — vedi escalation {escalation.Id}.");
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return dossier;
    }
}
