namespace MoodNewsGrid.Infrastructure.Data;

public sealed class LlmDailyUsage
{
    public DateOnly UtcDay { get; set; }
    public int Attempts { get; set; }
}
