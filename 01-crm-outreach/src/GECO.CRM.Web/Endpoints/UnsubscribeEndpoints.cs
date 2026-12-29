using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Web.Endpoints;

/// <summary>
/// Link di disiscrizione GDPR nel footer di ogni email — deve funzionare per chi lo clicca
/// SENZA essere loggato nel portale: esplicitamente fuori dalla FallbackPolicy OIDC.
/// Idempotente: cliccarlo due volte non è un errore.
/// </summary>
public static class UnsubscribeEndpoints
{
    public static IEndpointRouteBuilder MapUnsubscribeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/unsubscribe/{contactId:guid}", Unsubscribe)
            .WithName("Unsubscribe")
            .WithTags("Unsubscribe")
            .AllowAnonymous();

        return app;
    }

    private static async Task<IResult> Unsubscribe(
        Guid contactId,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var contact = await repository.GetByIdAsync(contactId, includeActivities: false, cancellationToken);
        if (contact is null)
        {
            return Results.NotFound();
        }

        if (!contact.Unsubscribed)
        {
            contact.Unsubscribe();
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Results.Content(
            "<!DOCTYPE html><html lang=\"it\"><meta charset=\"utf-8\"><body style=\"font-family:sans-serif;max-width:32rem;margin:4rem auto;text-align:center;\">" +
            "<h1>Iscrizione annullata</h1><p>Non riceverai più comunicazioni da GE.CO. Group.</p></body></html>",
            "text/html");
    }
}
