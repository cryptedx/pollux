using System.Text;
using System.Text.Json;

namespace Pollux.Core.Space;

/// <summary>
/// The part of a <see cref="SpaceScan"/> the Space Map page draws, as JSON. A scan can hold millions of files, so only
/// the largest <c>budget</c> nodes below the shown folder go out, chosen largest first; what a folder leaves out becomes
/// its rest (<c>r</c> bytes in <c>rc</c> items), drawn as one block and sent in detail when the user zooms in.
/// A node is <c>{"i":id,"n":name,"s":bytes}</c>, a folder adds <c>"c":[children, largest first]</c> and its rest.
/// Empty files and folders are left out: they take no area.
/// </summary>
public static class SpaceMapJson
{
    /// <summary>Nodes per message: enough to fill a large screen with blocks of a few pixels, small enough to post at once.</summary>
    public const int DefaultBudget = 60_000;

    /// <summary>The tree below <paramref name="top"/> alone, as one JSON object.</summary>
    public static string Write(SpaceScan scan, SpaceNode top, int budget = DefaultBudget) =>
        Build(w => WriteTree(w, scan, top, budget));

    /// <summary>
    /// The message that hands the page a tree: <c>{"type":<paramref name="type"/>,"path":…,"files":…,"unreadable":…,"onlineOnly":…,"hardLinks":…,"tree":{…}}</c>,
    /// written in one go so the tree is not escaped into a string inside the message.
    /// </summary>
    public static string Message(string type, SpaceScan scan, SpaceNode top, int budget = DefaultBudget)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(top);
        return Build(w =>
        {
            w.WriteStartObject();
            w.WriteString("type", type);
            w.WriteString("path", scan.PathOf(top));
            w.WriteNumber("files", scan.Count);
            w.WriteNumber("unreadable", scan.Unreadable);
            w.WriteNumber("onlineOnly", scan.OnlineOnlyFiles);
            w.WriteNumber("hardLinks", scan.ExtraHardLinks);
            w.WritePropertyName("tree");
            WriteTree(w, scan, top, budget);
            w.WriteEndObject();
        });
    }

    private static string Build(Action<Utf8JsonWriter> write)
    {
        using var ms = new MemoryStream();
        // Each folder level nests an object and an array; the writer's default of 1000 would stop at 500 levels.
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { MaxDepth = 1 << 16 }))
        {
            write(w);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteTree(Utf8JsonWriter w, SpaceScan scan, SpaceNode top, int budget)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(top);
        var included = Choose(scan, top, Math.Max(1, budget));
        var stack = new Stack<(List<SpaceNode> Children, int Next)>();
        Open(w, top, included, stack);
        while (stack.Count > 0)
        {
            var (children, next) = stack.Pop();
            if (next == children.Count)
            {
                w.WriteEndArray();
                w.WriteEndObject();
                continue;
            }

            stack.Push((children, next + 1));
            Open(w, children[next], included, stack);
        }
    }

    /// <summary>The nodes that go out: <paramref name="top"/>, then always the largest node whose parent is already in.</summary>
    private static HashSet<SpaceNode> Choose(SpaceScan scan, SpaceNode top, int budget)
    {
        var included = new HashSet<SpaceNode>(Math.Min(budget, scan.Count), ReferenceEqualityComparer.Instance) { top };
        var queue = new PriorityQueue<SpaceNode, long>();
        Enqueue(top);
        while (included.Count < budget && queue.TryDequeue(out var node, out _))
        {
            included.Add(node);
            Enqueue(node);
        }

        return included;

        void Enqueue(SpaceNode node)
        {
            if (node.Children is null) return;
            foreach (var child in node.Children)
            {
                if (child.Size > 0) queue.Enqueue(child, -child.Size);
            }
        }
    }

    /// <summary>Writes the start of <paramref name="node"/>; a folder with children to write leaves its array open on the stack.</summary>
    private static void Open(Utf8JsonWriter w, SpaceNode node, HashSet<SpaceNode> included, Stack<(List<SpaceNode>, int)> stack)
    {
        w.WriteStartObject();
        w.WriteNumber("i", node.Id);
        w.WriteString("n", node.Name);
        w.WriteNumber("s", node.Size);
        if (node.Children is null)
        {
            w.WriteEndObject();
            return;
        }

        w.WriteBoolean("d", true);
        var shown = new List<SpaceNode>();
        long rest = 0;
        var restCount = 0;
        foreach (var child in node.Children)
        {
            if (child.Size == 0) continue;
            if (included.Contains(child)) shown.Add(child);
            else
            {
                rest += child.Size;
                restCount++;
            }
        }

        if (restCount > 0)
        {
            w.WriteNumber("r", rest);
            w.WriteNumber("rc", restCount);
        }

        if (shown.Count == 0)
        {
            w.WriteEndObject();
            return;
        }

        w.WriteStartArray("c");
        stack.Push((shown, 0));
    }
}
