namespace GECO.Omni.Memory;

/// <summary>
/// A single message from an agent conversation, used as input to <see cref="IMemoryConsolidator"/>.
/// This is a self-contained representation independent of any specific provider SDK.
/// </summary>
/// <param name="Role">Message role: <c>"user"</c>, <c>"assistant"</c>, or <c>"developer"</c>.</param>
/// <param name="Text">Textual content of the message.</param>
public sealed record MemoryConversationMessage(string Role, string Text);
