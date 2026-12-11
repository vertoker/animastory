using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AnimaStory;

internal static class HistoryGraph
{
    internal sealed record Row(ProjectAction Action, int Lane, int Color, int Width, Edge[] Edges);
    internal sealed record Edge(int Lane, int Other, int Color, bool Top);

    public static string Heads(IReadOnlyList<ProjectAction> entries)
    {
        var parents = Parents(entries);
        var referenced = parents.Values.SelectMany(ids => ids).ToHashSet();
        return string.Join(',', entries.Where(entry => !referenced.Contains(entry.Id)).Select(entry => entry.Id)
            .Order().Select(id => id.ToString("N")));
    }

    public static Row[] Build(IReadOnlyList<ProjectAction> entries)
    {
        var parentNodes = Parents(entries);
        var children = entries.ToDictionary(entry => entry.Id, _ => 0);
        var nodes = entries.ToDictionary(entry => entry.Id);
        foreach (var parents in parentNodes.Values)
            foreach (var parent in parents) children[parent]++;

        var ready = new PriorityQueue<Guid, (long, Guid)>();
        foreach (var (id, count) in children)
            if (count == 0) ready.Enqueue(id, (-nodes[id].Time.UtcTicks, id));

        var active = new List<(Guid Id, int Color)>();
        var rows = new List<Row>(entries.Count);
        var color = 0;
        while (ready.TryDequeue(out var id, out _))
        {
            var before = active.ToArray();
            var lane = active.FindIndex(node => node.Id == id);
            if (lane < 0)
            {
                lane = active.Count;
                active.Add((id, color++));
            }
            var own = active[lane].Color;
            active.RemoveAt(lane);
            foreach (var parent in parentNodes[id])
            {
                if (active.All(node => node.Id != parent))
                {
                    var index = Math.Min(lane, active.Count);
                    active.Insert(index, (parent, parent == parentNodes[id][0] ? own : color++));
                }
                if (--children[parent] == 0) ready.Enqueue(parent, (-nodes[parent].Time.UtcTicks, parent));
            }

            var edges = new List<Edge>();
            for (var index = 0; index < before.Length; index++)
            {
                var previous = before[index];
                var target = previous.Id == id ? lane : active.FindIndex(node => node.Id == previous.Id);
                if (target >= 0)
                {
                    edges.Add(new Edge(index, previous.Id == id ? lane : index, previous.Color, Top: true));
                    if (previous.Id != id) edges.Add(new Edge(index, target, previous.Color, Top: false));
                }
            }
            foreach (var parent in parentNodes[id])
            {
                var target = active.FindIndex(node => node.Id == parent);
                edges.Add(new Edge(lane, target, active[target].Color, Top: false));
            }
            var width = Math.Max(lane + 1, Math.Max(before.Length, active.Count));
            rows.Add(new Row(nodes[id], lane, own, width, edges.ToArray()));
        }

        if (rows.Count < entries.Count)
        {
            var shown = rows.Select(row => row.Action.Id).ToHashSet();
            rows.AddRange(entries.Where(entry => !shown.Contains(entry.Id)).Select(entry => new Row(entry, 0, 0, 1, [])));
        }
        var graphWidth = rows.Select(row => row.Width).DefaultIfEmpty(1).Max();
        return rows.Select(row => row with { Width = graphWidth }).ToArray();
    }

    private static Dictionary<Guid, Guid[]> Parents(IReadOnlyList<ProjectAction> entries)
    {
        var known = entries.Select(entry => entry.Id).ToHashSet();
        var parents = new Dictionary<Guid, Guid[]>(entries.Count);
        Guid? previous = null;
        foreach (var entry in entries.Reverse())
        {
            if (entry.ParentIds is null)
            {
                parents[entry.Id] = previous is Guid id ? [id] : [];
                previous = entry.Id;
                continue;
            }
            var explicitParents = new HashSet<Guid>();
            foreach (var portion in entry.ParentIds.Split(','))
                if (Guid.TryParseExact(portion, "N", out var parent) && parent != entry.Id && known.Contains(parent))
                    explicitParents.Add(parent);
            parents[entry.Id] = explicitParents.Order().ToArray();
        }
        return parents;
    }
}

internal sealed class HistoryGraphCell(HistoryGraph.Row row) : Control
{
    private static readonly IBrush[] Branches =
    [
        EditorTheme.Accent, Brush.Parse("#78A9FF"), Brush.Parse("#F1C21B"), Brush.Parse("#BE95FF")
    ];
    private static readonly IPen[] Pens = Branches.Select(brush => new Pen(brush, 1.4)).ToArray();
    private static double X(int lane) => 6 + Math.Min(lane, 4) * 7;

    protected override Size MeasureOverride(Size availableSize) => new(X(row.Width - 1) + 7, 32);

    public override void Render(DrawingContext context)
    {
        var middle = Bounds.Height / 2;
        foreach (var edge in row.Edges)
        {
            var pen = Pens[edge.Color % Pens.Length];
            var center = new Point(X(edge.Top ? edge.Other : edge.Lane), middle);
            var outer = new Point(X(edge.Top ? edge.Lane : edge.Other), edge.Top ? 0 : Bounds.Height);
            context.DrawLine(pen, center, outer);
        }
        context.DrawEllipse(Branches[row.Color % Branches.Length], null, new Point(X(row.Lane), middle), 3.2, 3.2);
    }

}
