using GECO.Corso.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.Corso.Infrastructure.Persistence.Configurations;

// Le chiavi Guid generate dal codice vogliono ValueGeneratedNever().

public class StudenteConfiguration : IEntityTypeConfiguration<Studente>
{
    public void Configure(EntityTypeBuilder<Studente> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Nome).HasMaxLength(200).IsRequired();
        b.Property(x => x.NoteAdmin).HasMaxLength(2000);
        b.Property(x => x.Piano).HasConversion<int>();
        b.Property(x => x.Stato).HasConversion<int>();
        b.HasIndex(x => x.Stato);
        b.HasMany(x => x.Moduli).WithOne().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class AccessoModuloConfiguration : IEntityTypeConfiguration<AccessoModulo>
{
    public void Configure(EntityTypeBuilder<AccessoModulo> b)
    {
        b.HasKey(x => new { x.StudenteId, x.ModuloId });
        b.HasOne<Modulo>().WithMany().HasForeignKey(x => x.ModuloId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ModuloConfiguration : IEntityTypeConfiguration<Modulo>
{
    public void Configure(EntityTypeBuilder<Modulo> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Codice).HasMaxLength(8).IsRequired();
        b.Property(x => x.Titolo).HasMaxLength(200).IsRequired();
        b.Property(x => x.Copertina).HasMaxLength(80);
        b.HasIndex(x => x.Codice).IsUnique();
        b.HasMany(x => x.Lezioni).WithOne(x => x.Modulo).HasForeignKey(x => x.ModuloId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LezioneConfiguration : IEntityTypeConfiguration<Lezione>
{
    public void Configure(EntityTypeBuilder<Lezione> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Numero).HasMaxLength(16).IsRequired();
        b.Property(x => x.Cartella).HasMaxLength(60).IsRequired();
        b.HasIndex(x => x.Cartella).IsUnique();
        b.Property(x => x.Titolo).HasMaxLength(200).IsRequired();
        b.Property(x => x.Descrizione).HasMaxLength(2000);
        b.Property(x => x.CartellaHls).HasMaxLength(100);
        b.Property(x => x.FileSottotitoli).HasMaxLength(100);
        b.Property(x => x.IdVideoEsterno).HasMaxLength(100);
        b.Property(x => x.ManifestHash).HasMaxLength(100);
        b.Property(x => x.PianoMinimo).HasConversion<int>();
        b.HasIndex(x => x.Numero).IsUnique();
        b.HasMany(x => x.Allegati).WithOne(x => x.Lezione).HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class AllegatoConfiguration : IEntityTypeConfiguration<Allegato>
{
    public void Configure(EntityTypeBuilder<Allegato> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.NomeVisualizzato).HasMaxLength(200).IsRequired();
        b.Property(x => x.NomeFileDownload).HasMaxLength(200).IsRequired();
        b.Property(x => x.PercorsoRelativo).HasMaxLength(300).IsRequired();
        b.HasIndex(x => new { x.LezioneId, x.PercorsoRelativo }).IsUnique();
    }
}

public class AvanzamentoConfiguration : IEntityTypeConfiguration<Avanzamento>
{
    public void Configure(EntityTypeBuilder<Avanzamento> b)
    {
        b.HasKey(x => new { x.StudenteId, x.LezioneId });
        b.HasOne<Studente>().WithMany().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.AggiornatoIl);
    }
}

public class EventoConfiguration : IEntityTypeConfiguration<Evento>
{
    public void Configure(EntityTypeBuilder<Evento> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Tipo).HasConversion<int>();
        b.Property(x => x.Dettaglio).HasMaxLength(200);
        b.HasIndex(x => x.Quando);
        b.HasIndex(x => new { x.StudenteId, x.Quando });
    }
}

public class PagamentoConfiguration : IEntityTypeConfiguration<Pagamento>
{
    public void Configure(EntityTypeBuilder<Pagamento> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.StripeSessionId).HasMaxLength(120).IsRequired();
        b.Property(x => x.StripePaymentIntentId).HasMaxLength(120);
        b.Property(x => x.Email).HasMaxLength(256).IsRequired();
        b.Property(x => x.Valuta).HasMaxLength(8).IsRequired();
        b.Property(x => x.Metodo).HasMaxLength(40);
        b.Property(x => x.Nota).HasMaxLength(500);
        b.Property(x => x.Piano).HasConversion<int>();
        b.Property(x => x.Tipo).HasConversion<int>().HasDefaultValue(TipoPagamento.Corso);
        b.Property(x => x.NotaSconto).HasMaxLength(200);
        b.Property(x => x.Intestatario).HasMaxLength(200);
        b.Property(x => x.PartitaIva).HasMaxLength(80);
        b.Property(x => x.Paese).HasMaxLength(2);
        b.Property(x => x.FatturaNumero).HasMaxLength(20);
        b.Property(x => x.FatturaErrore).HasMaxLength(500);
        b.Property(x => x.Stato).HasConversion<int>();
        b.HasIndex(x => x.StripeSessionId).IsUnique();
        b.HasIndex(x => x.StripePaymentIntentId);
        b.HasIndex(x => x.CreatoIl);
    }
}

public class TentativoPagamentoConfiguration : IEntityTypeConfiguration<TentativoPagamento>
{
    public void Configure(EntityTypeBuilder<TentativoPagamento> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Riferimento).HasMaxLength(160).IsRequired();
        b.Property(x => x.Tipo).HasConversion<int>();
        b.Property(x => x.Piano).HasConversion<int>();
        b.Property(x => x.StripeSessionId).HasMaxLength(120);
        b.Property(x => x.StripePaymentIntentId).HasMaxLength(120);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.Valuta).HasMaxLength(8).IsRequired();
        b.Property(x => x.Metodo).HasMaxLength(40);
        b.Property(x => x.Codice).HasMaxLength(80);
        b.Property(x => x.Motivo).HasMaxLength(300);
        b.HasIndex(x => x.Riferimento).IsUnique();
        b.HasIndex(x => x.AvvenutoIl);
        b.HasIndex(x => x.StripePaymentIntentId);
    }
}

public class AbbonamentoConfiguration :IEntityTypeConfiguration<Abbonamento>
{
    public void Configure(EntityTypeBuilder<Abbonamento> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.StripeSubscriptionId).HasMaxLength(120).IsRequired();
        b.Property(x => x.StripeCustomerId).HasMaxLength(120);
        b.Property(x => x.Email).HasMaxLength(256).IsRequired();
        b.Property(x => x.Valuta).HasMaxLength(8).IsRequired();
        b.Property(x => x.Nota).HasMaxLength(500);
        b.Property(x => x.Piano).HasConversion<int>();
        b.Property(x => x.Stato).HasConversion<int>();
        b.HasIndex(x => x.StripeSubscriptionId).IsUnique();
        b.HasIndex(x => x.StudenteId);
    }
}

public class StripeEventoConfiguration : IEntityTypeConfiguration<StripeEvento>
{
    public void Configure(EntityTypeBuilder<StripeEvento> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(120).ValueGeneratedNever();
        b.Property(x => x.Tipo).HasMaxLength(80).IsRequired();
    }
}

public class LavorazioneConfiguration : IEntityTypeConfiguration<Lavorazione>
{
    public void Configure(EntityTypeBuilder<Lavorazione> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.NomeFile).HasMaxLength(260).IsRequired();
        b.Property(x => x.Messaggio).HasMaxLength(1500);
        b.Property(x => x.Stato).HasConversion<int>();
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.Stato, x.CreataIl });
    }
}


public class SessioneVideoConfiguration : IEntityTypeConfiguration<SessioneVideo>
{
    public void Configure(EntityTypeBuilder<SessioneVideo> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Dispositivo).HasMaxLength(10).IsRequired();
        b.HasIndex(x => x.Inizio);
        b.HasIndex(x => new { x.LezioneId, x.StudenteId });
        b.HasIndex(x => new { x.StudenteId, x.Inizio });
        b.HasOne<Studente>().WithMany().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class VisioneBinConfiguration : IEntityTypeConfiguration<VisioneBin>
{
    public void Configure(EntityTypeBuilder<VisioneBin> b)
    {
        b.HasKey(x => new { x.StudenteId, x.LezioneId, x.Bin });
        b.HasIndex(x => new { x.LezioneId, x.Bin });
        b.HasOne<Studente>().WithMany().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SaltoBinConfiguration : IEntityTypeConfiguration<SaltoBin>
{
    public void Configure(EntityTypeBuilder<SaltoBin> b)
    {
        b.HasKey(x => new { x.LezioneId, x.Bin, x.Verso });
        b.Property(x => x.Verso).HasConversion<int>();
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ContatoreGiornalieroConfiguration : IEntityTypeConfiguration<ContatoreGiornaliero>
{
    public void Configure(EntityTypeBuilder<ContatoreGiornaliero> b)
    {
        b.HasKey(x => new { x.Giorno, x.Chiave });
        b.Property(x => x.Giorno).HasMaxLength(10);
        b.Property(x => x.Chiave).HasMaxLength(60);
    }
}

internal static class Json
{
    private static readonly System.Text.Json.JsonSerializerOptions Opzioni = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>Una lista salvata come testo JSON, confrontata per contenuto.</summary>
    public static void InJson<T>(this PropertyBuilder<List<T>> p)
        => p.HasConversion(
            v => System.Text.Json.JsonSerializer.Serialize(v, Opzioni),
            v => System.Text.Json.JsonSerializer.Deserialize<List<T>>(v, Opzioni) ?? new List<T>(),
            new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<T>>(
                (a, b) => System.Text.Json.JsonSerializer.Serialize(a, Opzioni) == System.Text.Json.JsonSerializer.Serialize(b, Opzioni),
                v => System.Text.Json.JsonSerializer.Serialize(v, Opzioni).GetHashCode(),
                v => v.ToList()));
}

public class DomandaTestConfiguration : IEntityTypeConfiguration<DomandaTest>
{
    public void Configure(EntityTypeBuilder<DomandaTest> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Opzioni).InJson();
        b.HasIndex(x => new { x.LezioneId, x.Ordine });
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ProvaTestConfiguration : IEntityTypeConfiguration<ProvaTest>
{
    public void Configure(EntityTypeBuilder<ProvaTest> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Risposte).InJson();
        b.Ignore(x => x.Percentuale);
        b.HasIndex(x => new { x.StudenteId, x.LezioneId });
        b.HasIndex(x => x.SvoltaIl);
        b.HasOne<Studente>().WithMany().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Lezione>().WithMany().HasForeignKey(x => x.LezioneId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class AttestatoConfiguration : IEntityTypeConfiguration<Attestato>
{
    public void Configure(EntityTypeBuilder<Attestato> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Codice).HasMaxLength(20).IsRequired();
        b.Property(x => x.Nome).HasMaxLength(200).IsRequired();
        b.Property(x => x.Piano).HasConversion<int>();
        b.Property(x => x.Competenze).InJson();
        b.HasIndex(x => x.Codice).IsUnique();
        b.HasIndex(x => new { x.StudenteId, x.Piano }).IsUnique();
        b.HasOne<Studente>().WithMany().HasForeignKey(x => x.StudenteId).OnDelete(DeleteBehavior.Cascade);
    }
}
