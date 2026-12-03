namespace GeoAlign.Core;

public static class ControlPointMatching
{
    /// <summary>Find duplicate IDs that occur in both datasets. Only unique matches are valid.</summary>
    public static string? FindAmbiguousId(IEnumerable<NamedPoint> source, IEnumerable<NamedPoint> reference)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var sourceCounts = source.GroupBy(p => p.Id, comparer).ToDictionary(g => g.Key, g => g.Count(), comparer);
        var referenceCounts = reference.GroupBy(p => p.Id, comparer).ToDictionary(g => g.Key, g => g.Count(), comparer);
        foreach (var (id, count) in sourceCounts)
            if (referenceCounts.TryGetValue(id, out var referenceCount) && (count != 1 || referenceCount != 1))
                return id;
        return null;
    }
}
