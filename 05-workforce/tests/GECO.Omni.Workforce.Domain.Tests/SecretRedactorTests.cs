using Xunit;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class SecretRedactorTests
{
    [Theory]
    [InlineData("Authorization: Bearer abcdef1234567890xyz", "abcdef1234567890xyz")]
    [InlineData("password=Sup3rSegreta!", "Sup3rSegreta")]
    [InlineData("api_key: \"k-12345678\"", "k-12345678")]
    [InlineData("la chiave sk-ant-api03-AbCdEfGhIjKlMnOp è questa", "AbCdEfGhIjKlMnOp")]
    [InlineData("token ghp_0123456789abcdefghijABCDEFGHIJ", "ghp_0123456789")]
    [InlineData("bot 123456789:AAH-abcdefghijklmnopqrstuvwxyz0123456 ok", "AAH-abcdef")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dBjftJeZ4CVPmB92K27uhbUJU1p1r", "eyJhbGci")]
    [InlineData("IBAN CH93 0076 2011 6238 5295 7 per il bonifico", "0076 2011 6238")]
    [InlineData("IBAN IT60X0542811101000000123456 grazie", "X0542811101000000123456")]
    [InlineData("carta 4111 1111 1111 1111 scade", "4111 1111 1111 1111")]
    public void Un_segreto_noto_non_sopravvive(string input, string secret)
    {
        var output = SecretRedactor.Redact(input);
        Assert.DoesNotContain(secret, output, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.Mask, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sposta la call di giovedì alle 15:00")]
    [InlineData("Ordine 4111 1111 1111 1112 non è una carta (Luhn)")]
    [InlineData("Rif. AB12 CDEF GHIJ KLMN OPQR")]
    [InlineData("calendar.move_with_guests richiesto da ops.calendario")]
    [InlineData("")]
    public void Il_testo_normale_non_cambia(string input) =>
        Assert.Equal(input, SecretRedactor.Redact(input));

    [Fact]
    public void Null_diventa_vuoto() => Assert.Equal(string.Empty, SecretRedactor.Redact((string?)null));

    [Fact]
    public void Un_blocco_di_chiave_privata_e_redatto_per_intero()
    {
        var text = "ecco\n-----BEGIN RSA PRIVATE KEY-----\nMIIBOgIBAAJBAKj34GkxFhD90vcNLYLInFEX6Ppy1tPf9Cnzj4p4WGeKLs1Pt8Qu\n-----END RSA PRIVATE KEY-----\nfine";
        var output = SecretRedactor.Redact(text);
        Assert.DoesNotContain("MIIBOgIBAAJB", output, StringComparison.Ordinal);
        Assert.Contains("fine", output, StringComparison.Ordinal);
    }

    [Fact]
    public void In_json_le_chiavi_sensibili_sono_redatte_a_qualsiasi_profondita_e_il_resto_resta()
    {
        using var doc = JsonDocument.Parse("""
            {"titolo":"Call","auth":{"password":"hunter2hunter2","note":"ok"},"lista":[{"token":"abc"},{"x":"password=Segreta123"}],"n":5,"b":true,"z":null}
            """);

        var redacted = SecretRedactor.Redact(doc.RootElement).GetRawText();

        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("Segreta123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("\"abc\"", redacted, StringComparison.Ordinal);
        Assert.Contains("\"titolo\":\"Call\"", redacted, StringComparison.Ordinal);
        Assert.Contains("\"n\":5", redacted, StringComparison.Ordinal);
        Assert.Contains("\"b\":true", redacted, StringComparison.Ordinal);
        Assert.Contains("\"z\":null", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void La_redazione_e_idempotente()
    {
        var once = SecretRedactor.Redact("password=Sup3rSegreta! e IBAN CH93 0076 2011 6238 5295 7");
        Assert.Equal(once, SecretRedactor.Redact(once));
    }
}
