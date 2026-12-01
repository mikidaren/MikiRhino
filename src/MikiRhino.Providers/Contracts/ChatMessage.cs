namespace MikiRhino.Providers.Contracts;

public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatContentPart> Content);
