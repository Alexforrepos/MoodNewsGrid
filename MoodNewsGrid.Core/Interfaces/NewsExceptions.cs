namespace MoodNewsGrid.Core.Interfaces;

public sealed class LlmUnavailableException(string message) : Exception(message);
