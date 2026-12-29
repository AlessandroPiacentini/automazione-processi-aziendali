using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Seed una-tantum (ma ri-eseguibile senza duplicare) dallo stato attuale della campagna legacy:
/// <c>seed-contacts.json</c> (contatti già normalizzati, fonte primaria) + <c>sent-log.csv</c>
/// (storico invii del mail-sender CSV-based). I file non sono inclusi nel repository.
/// </summary>
public class DataImporter(
    CrmDbContext dbContext,
    IContactRepository contactRepository,
    IUnitOfWork unitOfWork,
    ILogger<DataImporter> logger)
{
    private const string ContactsFileName = "seed-contacts.json";
    private const string SentLogFileName = "sent-log.csv";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Dictionary<string, string> ActivityTypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Risposta"] = nameof(ActivityType.EmailRisposta)
    };

    private static readonly Dictionary<string, string> ActivityActorAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sistema"] = nameof(ActivityActor.Worker),
        // Nello storico importato le risposte sono state registrate a mano da Alessandro:
        // l'azione "nel CRM" è sua, non del prospect.
        ["Prospect"] = nameof(ActivityActor.Utente)
    };

    private static readonly Dictionary<string, string> ActivityChannelAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Telefono"] = nameof(ActivityChannel.Phone)
    };

    public async Task<ImportResult> ImportAsync(string seedDirectory, CancellationToken cancellationToken = default)
    {
        var contactsPath = Path.Combine(seedDirectory, ContactsFileName);
        var sentLogPath = Path.Combine(seedDirectory, SentLogFileName);

        var warnings = new List<string>();
        int created = 0, updated = 0, skipped = 0, activitiesInserted = 0, activitiesDuplicate = 0;
        int sentLogProcessed = 0, sentLogNoMatch = 0, sentLogNotSent = 0;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Precarica le chiavi di dedup di TUTTE le activity già persistite (sia quelle nate dal
            // JSON che quelle nate dal sent-log condividono la stessa forma di chiave), così una
            // ri-esecuzione non duplica nulla.
            var existingActivityKeys = await LoadExistingActivityKeysAsync(cancellationToken);

            if (File.Exists(contactsPath))
            {
                var json = await File.ReadAllTextAsync(contactsPath, cancellationToken);
                var seedFile = JsonSerializer.Deserialize<SeedContactsFile>(json, JsonOptions)
                    ?? throw new InvalidOperationException($"Impossibile deserializzare {contactsPath}.");

                foreach (var dto in seedFile.Contacts)
                {
                    try
                    {
                        var (contact, wasCreated) = await UpsertContactAsync(dto, warnings, cancellationToken);
                        if (wasCreated) created++; else updated++;

                        var activityDtos = dto.Activities;
                        if (!string.IsNullOrWhiteSpace(dto.Notes))
                        {
                            activityDtos = [.. activityDtos, new SeedActivityDto { Type = "Nota", Actor = "Utente", Text = dto.Notes }];
                        }

                        var (inserted, duplicate) = ImportContactActivities(contact, activityDtos, existingActivityKeys, dto.FullName, warnings);
                        activitiesInserted += inserted;
                        activitiesDuplicate += duplicate;
                    }
                    catch (InvalidOperationException ex)
                    {
                        skipped++;
                        warnings.Add($"Contatto saltato: {ex.Message}");
                        logger.LogWarning(ex, "Contatto saltato durante import seed");
                    }
                }

                logger.LogInformation(
                    "Import contatti da {Path}: {Total} nel file, {Created} creati, {Updated} aggiornati, {Skipped} saltati",
                    contactsPath, seedFile.Contacts.Count, created, updated, skipped);
            }
            else
            {
                warnings.Add($"File contatti non trovato: {contactsPath} — nessun contatto importato.");
                logger.LogWarning("File contatti non trovato: {Path}", contactsPath);
            }

            // Flush: il passo sent-log deve poter trovare via query i contatti appena importati.
            await unitOfWork.SaveChangesAsync(cancellationToken);

            if (File.Exists(sentLogPath))
            {
                var sentLogResult = await ImportSentLogAsync(sentLogPath, existingActivityKeys, warnings, cancellationToken);
                sentLogProcessed = sentLogResult.Processed;
                sentLogNoMatch = sentLogResult.NoMatch;
                sentLogNotSent = sentLogResult.NotSent;
                activitiesInserted += sentLogResult.Inserted;
                activitiesDuplicate += sentLogResult.Duplicate;

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            else
            {
                warnings.Add($"File sent-log non trovato: {sentLogPath} — nessuno storico invii importato.");
                logger.LogWarning("File sent-log non trovato: {Path}", sentLogPath);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        var result = new ImportResult(
            created, updated, skipped,
            activitiesInserted, activitiesDuplicate,
            sentLogProcessed, sentLogNoMatch, sentLogNotSent,
            warnings);

        logger.LogInformation(
            "Import completato: {Created} creati, {Updated} aggiornati, {Skipped} saltati, {ActivitiesInserted} activity inserite ({ActivitiesDuplicate} duplicate saltate), sent-log {SentLogProcessed} righe processate ({SentLogNoMatch} senza match, {SentLogNotSent} non Sent)",
            created, updated, skipped, activitiesInserted, activitiesDuplicate, sentLogProcessed, sentLogNoMatch, sentLogNotSent);

        return result;
    }

    private async Task<(Contact Contact, bool WasCreated)> UpsertContactAsync(SeedContactDto dto, List<string> warnings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.FullName))
        {
            throw new InvalidOperationException("Voce del seed senza fullName — non importabile.");
        }

        var emailKey = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim().ToLowerInvariant();

        var existing = emailKey is not null
            ? await contactRepository.FindByEmailAsync(emailKey, ct)
            : await contactRepository.FindByFullNameAndCompanyAsync(dto.FullName, dto.Company, ct);

        var emailStatus = ParseEnumOrDefault<EmailStatus>(dto.EmailStatus, "emailStatus", dto.FullName, warnings);
        EmailSource? emailSource = string.IsNullOrWhiteSpace(dto.EmailSource)
            ? null
            : ParseEnumOrDefault<EmailSource>(dto.EmailSource, "emailSource", dto.FullName, warnings);
        var source = ParseEnumOrDefault<ContactSource>(dto.Source, "source", dto.FullName, warnings);
        var linkedInStatus = ParseEnumOrDefault<LinkedInStatus>(dto.LinkedInStatus, "linkedInStatus", dto.FullName, warnings);
        var stage = ParseEnumOrDefault<Stage>(dto.Stage, "stage", dto.FullName, warnings);

        Contact contact;
        bool wasCreated;
        if (existing is null)
        {
            contact = Contact.Create(dto.Company, dto.FullName, dto.Role, segment: null, source);
            await contactRepository.AddAsync(contact, ct);
            wasCreated = true;
        }
        else
        {
            contact = existing;
            contact.Company = dto.Company;
            contact.FullName = dto.FullName;
            contact.Role = dto.Role;
            contact.Source = source;
            wasCreated = false;
        }

        contact.Phone = dto.Phone;
        contact.TemplateVariant = dto.TemplateVariant;
        contact.ApplyImportedState(dto.Email, emailStatus, emailSource, stage, linkedInStatus, dto.DmSent, dto.DmSentDate);

        return (contact, wasCreated);
    }

    private (int Inserted, int Duplicate) ImportContactActivities(
        Contact contact,
        IReadOnlyList<SeedActivityDto> activityDtos,
        HashSet<string> existingKeys,
        string contactLabel,
        List<string> warnings)
    {
        int inserted = 0, duplicate = 0;

        foreach (var dto in activityDtos)
        {
            var typeToken = ApplyAlias(dto.Type, ActivityTypeAliases);
            var actorToken = ApplyAlias(dto.Actor, ActivityActorAliases);
            var channelToken = ApplyAlias(dto.Channel, ActivityChannelAliases);

            var type = ParseEnumOrDefault<ActivityType>(typeToken, "activity.type", contactLabel, warnings);
            var actor = ParseEnumOrDefault<ActivityActor>(actorToken, "activity.actor", contactLabel, warnings);
            var channel = ParseEnumOrDefault<ActivityChannel>(channelToken, "activity.channel", contactLabel, warnings);
            // Un'activity senza data non è databile con precisione: usiamo un sentinel fisso e
            // deterministico (non DateTime.UtcNow) per non rompere l'idempotenza tra ri-esecuzioni.
            var timestamp = dto.Date ?? DateTime.UnixEpoch;

            var key = BuildActivityDedupKey(contact.Id, type, timestamp, dto.Text);
            if (!existingKeys.Add(key))
            {
                duplicate++;
                continue;
            }

            dbContext.Activities.Add(Activity.Create(contact.Id, type, channel, actor, dto.Text, timestamp));
            inserted++;
        }

        return (inserted, duplicate);
    }

    private async Task<(int Processed, int NoMatch, int NotSent, int Inserted, int Duplicate)> ImportSentLogAsync(
        string path,
        HashSet<string> existingKeys,
        List<string> warnings,
        CancellationToken ct)
    {
        int processed = 0, noMatch = 0, notSent = 0, inserted = 0, duplicate = 0;

        using var reader = new StreamReader(path);
        await reader.ReadLineAsync(ct); // header: Email,TemplateFile,Status,SentAtUtc,Error

        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            // Formato piatto senza escaping/virgolette (verificato sul file reale) — split diretto sufficiente.
            var fields = line.Split(',');
            if (fields.Length < 4)
            {
                warnings.Add($"sent-log: riga malformata ignorata: '{line}'");
                continue;
            }

            var email = fields[0].Trim();
            var templateFile = fields[1].Trim();
            var status = fields[2].Trim();
            var sentAtRaw = fields[3].Trim();

            if (!string.Equals(status, "Sent", StringComparison.OrdinalIgnoreCase))
            {
                notSent++;
                continue;
            }

            processed++;

            if (!DateTime.TryParse(sentAtRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var sentAt))
            {
                warnings.Add($"sent-log: data non valida '{sentAtRaw}' per '{email}' — riga saltata.");
                continue;
            }

            var contact = await contactRepository.FindByEmailAsync(email, ct);
            if (contact is null)
            {
                noMatch++;
                warnings.Add($"sent-log: email '{email}' non trovata tra i contatti importati — riga saltata (nessun contatto fantasma creato).");
                continue;
            }

            var key = BuildActivityDedupKey(contact.Id, ActivityType.EmailInviata, sentAt, templateFile);
            if (!existingKeys.Add(key))
            {
                duplicate++;
                continue;
            }

            dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, templateFile, sentAt));
            inserted++;
        }

        logger.LogInformation(
            "Import sent-log da {Path}: {Processed} righe Sent, {NoMatch} senza contatto, {NotSent} non Sent, {Inserted} activity inserite, {Duplicate} duplicate",
            path, processed, noMatch, notSent, inserted, duplicate);

        return (processed, noMatch, notSent, inserted, duplicate);
    }

    private async Task<HashSet<string>> LoadExistingActivityKeysAsync(CancellationToken ct)
    {
        var existing = await dbContext.Activities
            .Select(a => new { a.ContactId, a.Type, a.Timestamp, a.Text })
            .ToListAsync(ct);

        return existing
            .Select(a => BuildActivityDedupKey(a.ContactId, a.Type, a.Timestamp, a.Text))
            .ToHashSet();
    }

    private static string BuildActivityDedupKey(Guid contactId, ActivityType type, DateTime timestamp, string? text)
    {
        var textHash = string.IsNullOrEmpty(text) ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return $"{contactId:N}|{type}|{timestamp.Ticks}|{textHash}";
    }

    private static string ApplyAlias(string? token, IReadOnlyDictionary<string, string> aliases) =>
        token is not null && aliases.TryGetValue(token, out var mapped) ? mapped : token ?? string.Empty;

    private static TEnum ParseEnumOrDefault<TEnum>(string? token, string fieldName, string contactLabel, List<string> warnings)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return default;
        }

        if (Enum.TryParse<TEnum>(token.Trim(), ignoreCase: true, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        warnings.Add($"[{contactLabel}] valore sconosciuto '{token}' per {fieldName}, uso default {default(TEnum)}.");
        return default;
    }
}
