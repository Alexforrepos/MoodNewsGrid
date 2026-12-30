namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Bounded per-process gates. One running web instance is the supported live deployment.</summary>
public sealed class NewsOperationGate
{
    private readonly SemaphoreSlim[] generation = Enumerable.Range(0, 32)
        .Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    public SemaphoreSlim Refresh { get; } = new(1, 1);
    public SemaphoreSlim For(Guid id, int mood) =>
        generation[(int)((uint)HashCode.Combine(id, mood) % (uint)generation.Length)];
}
