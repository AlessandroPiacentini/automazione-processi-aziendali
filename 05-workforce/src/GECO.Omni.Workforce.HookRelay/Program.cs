using GECO.Omni.Workforce.HookRelay;

// Ogni eccezione non prevista blocca la tool call: un relay che si rompe non deve mai lasciarla passare.
try
{
    using var stdin = Console.OpenStandardInput();
    return await Relay.RunAsync(args, stdin, Console.Out, Console.Error);
}
catch (Exception ex)
{
    Console.Error.Write("GECO.Workforce: tool call bloccata — errore del relay (" + ex.GetType().Name + ")");
    return Relay.Block;
}
