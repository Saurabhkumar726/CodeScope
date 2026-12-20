using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.Application.Services;

public static class DependencyCycleDetector
{
    public static IReadOnlyList<IReadOnlyList<string>> FindCycles(IEnumerable<DependencyRecord> edges)
    {
        var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var edge in edges)
        {
            if (edge.Kind is not (DependencyKind.ProjectReference or DependencyKind.AssemblyReference))
                continue;

            if (!adjacency.TryGetValue(edge.SourceName, out var list))
            {
                list = [];
                adjacency[edge.SourceName] = list;
            }
            if (!list.Contains(edge.TargetName, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(edge.TargetName);
            }
        }

        var cycles = new List<IReadOnlyList<string>>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();
        var seenSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in adjacency.Keys)
        {
            if (!visited.Contains(node))
            {
                Dfs(node, adjacency, visited, onStack, path, cycles, seenSignatures);
            }
        }

        return cycles;
    }

    private static void Dfs(
        string node,
        Dictionary<string, List<string>> adjacency,
        HashSet<string> visited,
        HashSet<string> onStack,
        List<string> path,
        List<IReadOnlyList<string>> cycles,
        HashSet<string> seenSignatures)
    {
        visited.Add(node);
        onStack.Add(node);
        path.Add(node);

        if (adjacency.TryGetValue(node, out var neighbors))
        {
            foreach (var next in neighbors)
            {
                if (!visited.Contains(next))
                {
                    Dfs(next, adjacency, visited, onStack, path, cycles, seenSignatures);
                }
                else if (onStack.Contains(next))
                {
                    var idx = path.FindIndex(p => string.Equals(p, next, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        var cycle = path.Skip(idx).Append(next).ToList();
                        var sig = string.Join("->", cycle.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                        if (seenSignatures.Add(sig))
                        {
                            cycles.Add(cycle);
                        }
                    }
                }
            }
        }

        path.RemoveAt(path.Count - 1);
        onStack.Remove(node);
    }
}
