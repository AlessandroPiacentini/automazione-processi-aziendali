using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain;

public enum StatoAccesso
{
    Accessibile = 1,
    /// <summary>La lezione esiste ma richiede un piano superiore (si mostra col lucchetto).</summary>
    Bloccata = 2,
    /// <summary>Nel suo piano, ma si apre con le prossime rate (pagamento a rate con sblocco progressivo).</summary>
    InAttesaRate = 4,
    /// <summary>Lezione non pubblicata o studente sospeso: non si mostra nulla.</summary>
    NonDisponibile = 3,
}

/// <summary>
/// Regola unica di accesso: attivo e pubblicata e rango(piano) >= rango(pianoMinimo).
/// Pura e senza dipendenze: tutti i controlli lato server passano da qui.
/// </summary>
public static class AccessPolicy
{
    public static bool PuoVedere(StatoStudente stato, Piano piano, bool pubblicata, Piano pianoMinimo)
        => stato == StatoStudente.Attivo && pubblicata && (int)piano >= (int)pianoMinimo;

    public static StatoAccesso Valuta(StatoStudente stato, Piano piano, bool pubblicata, Piano pianoMinimo)
    {
        if (stato != StatoStudente.Attivo || !pubblicata) return StatoAccesso.NonDisponibile;
        return (int)piano >= (int)pianoMinimo ? StatoAccesso.Accessibile : StatoAccesso.Bloccata;
    }

    /// <summary>Come <see cref="Valuta(StatoStudente, Piano, bool, Piano)"/>, ma una lezione accessibile oltre il limite delle rate pagate resta in attesa.</summary>
    public static StatoAccesso Valuta(StatoStudente stato, Piano piano, bool pubblicata, Piano pianoMinimo, bool oltreLimiteRate)
    {
        var s = Valuta(stato, piano, pubblicata, pianoMinimo);
        return s == StatoAccesso.Accessibile && oltreLimiteRate ? StatoAccesso.InAttesaRate : s;
    }

    /// <summary>
    /// Come sopra, con i moduli scelti dall'admin: un modulo concesso si apre per intero (senza limiti di piano o di rate);
    /// chi ha solo i moduli scelti non ha nient'altro.
    /// </summary>
    public static StatoAccesso Valuta(StatoStudente stato, Piano piano, bool pubblicata, Piano pianoMinimo, bool oltreLimiteRate, bool moduloConcesso, bool soloModuli)
    {
        if (stato != StatoStudente.Attivo || !pubblicata) return StatoAccesso.NonDisponibile;
        if (moduloConcesso) return StatoAccesso.Accessibile;
        return soloModuli ? StatoAccesso.NonDisponibile : Valuta(stato, piano, pubblicata, pianoMinimo, oltreLimiteRate);
    }

    /// <summary>
    /// Quante unità (le lezioni del piano, in ordine) sono aperte con i pagamenti fatti: la quota pagata del totale, arrotondata per eccesso,
    /// così già con la prima rata se ne apre qualcuna. Anticipo e rate contano allo stesso modo. Legate ai pagamenti, non al calendario:
    /// se un mese salta, lo sblocco si ferma lì.
    /// </summary>
    public static int UnitaSbloccate(int totaleUnita, long anticipoCentesimi, long rataCentesimi, int ratePagate, int rateTotali)
    {
        if (totaleUnita <= 0) return 0;
        var totale = anticipoCentesimi + rataCentesimi * rateTotali;
        if (totale <= 0 || ratePagate >= rateTotali) return totaleUnita;
        var pagato = anticipoCentesimi + rataCentesimi * Math.Max(ratePagate, 0);
        return (int)Math.Clamp(Math.Ceiling((double)totaleUnita * pagato / totale), 0, totaleUnita);
    }

    /// <summary>Quanto è stato pagato finora di un piano a rate (anticipo più le rate incassate).</summary>
    public static long PagatoFinora(long anticipoCentesimi, long rataCentesimi, int ratePagate)
        => anticipoCentesimi + rataCentesimi * Math.Max(ratePagate, 0);
}
