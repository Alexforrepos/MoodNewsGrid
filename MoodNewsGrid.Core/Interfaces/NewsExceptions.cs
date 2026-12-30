namespace MoodNewsGrid.Core.Interfaces;

public sealed class NewsFetchUnavailableException : Exception
{
    public NewsFetchUnavailableException() : base("Все источники временно недоступны.") { }
}

public sealed class LlmUnavailableException(string message) : Exception(message);
