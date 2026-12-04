using StarTours.Domain;

namespace StarTours.Infrastructure;

/// <summary>Shares one immutable universe snapshot across request-scoped pilot stores.</summary>
public sealed class UniverseCache
{
    private Universe? snapshot;
    public Universe? Snapshot { get => Volatile.Read(ref snapshot); set => Volatile.Write(ref snapshot, value); }
}
