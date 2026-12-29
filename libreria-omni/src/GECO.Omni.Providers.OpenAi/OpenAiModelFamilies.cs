namespace GECO.Omni.Providers.OpenAi;

/// <summary>Quali famiglie di modelli OpenAI hanno regole diverse sui parametri della richiesta.</summary>
public static class OpenAiModelFamilies
{
    /// <summary>
    /// <c>true</c> per i modelli di ragionamento, che rispondono <c>400</c> se la richiesta porta <c>temperature</c>: la serie <c>o</c> (<c>o3</c>, <c>o4-mini</c>…) e la famiglia <c>gpt-5*</c>. Le varianti <c>chat</c> di GPT-5
    /// (<c>gpt-5-chat-latest</c>, <c>gpt-5.1-chat-latest</c>…) non ragionano e la accettano. Visto con la chiave di un progetto: <c>gpt-5</c> e <c>gpt-5-mini</c> fallivano tutte le chiamate perché il client mandava <c>temperature = 0</c>
    /// e riconosceva solo la serie <c>o</c>.
    /// </summary>
    public static bool RejectsTemperature(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
            return false;
        var m = model.Trim();
        if (m.Length >= 2 && (m[0] is 'o' or 'O') && char.IsDigit(m[1]))
            return true;
        return m.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase) && !m.Contains("chat", StringComparison.OrdinalIgnoreCase);
    }
}
