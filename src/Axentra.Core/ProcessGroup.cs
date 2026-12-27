namespace Axentra.Core;

/// <summary>Los procesos de un mismo programa. Los navegadores y muchas apps se reparten en varios.</summary>
/// <param name="Whole">El más antiguo, con lo que gastan entre todos.</param>
public sealed record ProcessGroup(string Key, ProcessSample Whole, IReadOnlyList<ProcessSample> Members)
{
    public static IReadOnlyList<ProcessGroup> Of(IEnumerable<ProcessSample> samples) =>
        [.. samples.GroupBy(s => s.Path ?? $"?{s.Name}", StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var members = g.OrderBy(p => p.Created).ToList();
            return new ProcessGroup(g.Key.ToUpperInvariant(), members.Count == 1 ? members[0] : members[0] with
            {
                CpuPercent = Sum(members, p => p.CpuPercent), BytesPerSecond = Sum(members, p => p.BytesPerSecond),
                MemoryBytes = members.Sum(p => p.MemoryBytes), Threads = members.Sum(p => p.Threads), IsProtected = members.Any(p => p.IsProtected),
            }, members);
        })];

    private static double? Sum(List<ProcessSample> members, Func<ProcessSample, double?> value) => members.All(m => value(m) is null) ? null : members.Sum(value);
}
