using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MDir.Features.Markdown;

/// <summary>
/// Zero-dependency, script-free SVG renderer for common Mermaid diagrams (<c>flowchart</c>/<c>graph</c> and
/// <c>sequenceDiagram</c>), benchmarked from M-md's Mermaid preview (<c>src/ui/enhance.ts</c>). Unsupported
/// diagram syntaxes degrade cleanly to a styled Mermaid source preview block.
/// </summary>
internal static partial class MarkdownMermaid
{
    internal sealed record Palette(string Surface, string NodeBg, string NodeBorder, string Text, string Muted, string Edge, string Accent);

    public static string Render(string source, Palette palette)
    {
        string trimmed = source.Trim();
        if (trimmed.Length == 0)
            return Fallback(source);

        string firstLine = trimmed.Split('\n', 2)[0].Trim();
        if (FlowHeaderRegex().IsMatch(firstLine) && TryRenderFlowchart(trimmed, palette) is { } flowSvg)
            return $"<div class=\"mermaid-diagram\">{flowSvg}</div>\n";

        if (firstLine.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase) && TryRenderSequence(trimmed, palette) is { } seqSvg)
            return $"<div class=\"mermaid-diagram\">{seqSvg}</div>\n";

        return Fallback(source);
    }

    private static string Fallback(string source) =>
        $"<div class=\"code-block mermaid-fallback\"><div class=\"code-head\"><span class=\"code-lang\">mermaid</span></div><pre><code>{WebUtility.HtmlEncode(source)}</code></pre></div>\n";

    // ---- Flowchart / Graph ----------------------------------------------------------------------------------------

    private enum NodeShape { Rect, Rounded, Stadium, Diamond, Circle }

    private sealed class FlowNode(string id, string label, NodeShape shape)
    {
        public string Id { get; } = id;
        public string Label { get; set; } = label;
        public NodeShape Shape { get; set; } = shape;
        public int Layer { get; set; }
        public int Order { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    private sealed record FlowEdge(string From, string To, string Label, bool Dashed, bool Thick);

    private static string? TryRenderFlowchart(string source, Palette p)
    {
        string[] lines = source.Split('\n');
        Match header = FlowHeaderRegex().Match(lines[0].Trim());
        if (!header.Success)
            return null;

        string dir = header.Groups[2].Value.ToUpperInvariant();
        bool horizontal = dir is "LR" or "RL";
        bool reversed = dir is "RL" or "BT";

        var nodes = new Dictionary<string, FlowNode>(StringComparer.Ordinal);
        var nodeOrder = new List<FlowNode>();
        var edges = new List<FlowEdge>();

        FlowNode GetOrAdd(string id, string? label = null, NodeShape? shape = null)
        {
            if (!nodes.TryGetValue(id, out FlowNode? node))
            {
                node = new FlowNode(id, label ?? id, shape ?? NodeShape.Rect);
                nodes[id] = node;
                nodeOrder.Add(node);
            }
            else
            {
                if (label is not null && node.Label == node.Id)
                    node.Label = label;
                if (shape is not null && node.Shape == NodeShape.Rect)
                    node.Shape = shape.Value;
            }

            return node;
        }

        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal)
                || line.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("class ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("style ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("subgraph ", StringComparison.OrdinalIgnoreCase)
                || line.Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            line = line.TrimEnd(';');
            Match edgeMatch = FlowEdgeRegex().Match(line);
            if (edgeMatch.Success)
            {
                // Support chained edges: A --> B --> C
                int pos = 0;
                FlowNode? prev = null;
                while (pos < line.Length)
                {
                    Match m = FlowEdgeRegex().Match(line, pos);
                    if (!m.Success)
                        break;

                    string leftPart = line[pos..m.Index].Trim();
                    if (leftPart.Length > 0)
                        prev = ParseNodeToken(leftPart, GetOrAdd);

                    string op = m.Groups[1].Value;
                    string edgeLabel = Unquote(m.Groups[2].Value.Trim());
                    int after = m.Index + m.Length;
                    Match nextEdge = FlowEdgeRegex().Match(line, after);
                    string rightPart = (nextEdge.Success ? line[after..nextEdge.Index] : line[after..]).Trim();
                    FlowNode? right = ParseNodeToken(rightPart, GetOrAdd);
                    if (prev is not null && right is not null)
                    {
                        edges.Add(new FlowEdge(
                            prev.Id,
                            right.Id,
                            edgeLabel,
                            Dashed: op.Contains('.'),
                            Thick: op.Contains('=')));
                        prev = right;
                    }

                    pos = nextEdge.Success ? nextEdge.Index : line.Length;
                }
            }
            else
            {
                ParseNodeToken(line, GetOrAdd);
            }
        }

        if (nodeOrder.Count == 0 || nodeOrder.Count > 40)
            return null;

        // Topological layering (longest-path BFS with cycle guard).
        var outgoing = nodeOrder.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        var indegree = nodeOrder.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        foreach (FlowEdge e in edges)
        {
            if (e.From == e.To)
                continue;
            outgoing[e.From].Add(e.To);
            indegree[e.To]++;
        }

        var queue = new Queue<string>();
        foreach (FlowNode node in nodeOrder)
        {
            if (indegree[node.Id] == 0)
                queue.Enqueue(node.Id);
        }

        if (queue.Count == 0)
            queue.Enqueue(nodeOrder[0].Id);

        var visits = new Dictionary<string, int>(StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            string u = queue.Dequeue();
            int nextLayer = nodes[u].Layer + 1;
            foreach (string v in outgoing[u])
            {
                if (nodes[v].Layer < nextLayer && visits.GetValueOrDefault(v) < nodeOrder.Count)
                {
                    nodes[v].Layer = nextLayer;
                    visits[v] = visits.GetValueOrDefault(v) + 1;
                    queue.Enqueue(v);
                }
            }
        }

        int maxLayer = nodeOrder.Max(n => n.Layer);
        if (reversed)
        {
            foreach (FlowNode node in nodeOrder)
                node.Layer = maxLayer - node.Layer;
        }

        // Size nodes based on Korean/ASCII text width.
        foreach (FlowNode node in nodeOrder)
        {
            double textW = EstimateTextWidth(node.Label);
            node.W = Math.Clamp(textW + 32, 86, 260);
            node.H = node.Shape == NodeShape.Diamond ? 52 : 40;
        }

        var layers = nodeOrder.GroupBy(n => n.Layer).OrderBy(g => g.Key).ToList();
        const double pad = 20;
        const double gapMain = 56;
        const double gapCross = 24;

        double totalW, totalH;
        if (horizontal)
        {
            double x = pad;
            double maxColH = 0;
            var colHeights = new List<double>();
            foreach (var layer in layers)
            {
                double h = layer.Sum(n => n.H) + Math.Max(0, layer.Count() - 1) * gapCross;
                colHeights.Add(h);
                maxColH = Math.Max(maxColH, h);
            }

            for (int li = 0; li < layers.Count; li++)
            {
                var items = layers[li].ToList();
                double colW = items.Max(n => n.W);
                double y = pad + (maxColH - colHeights[li]) / 2.0;
                foreach (FlowNode node in items)
                {
                    node.X = x + (colW - node.W) / 2.0;
                    node.Y = y;
                    y += node.H + gapCross;
                }

                x += colW + gapMain;
            }

            totalW = x - gapMain + pad;
            totalH = maxColH + pad * 2;
        }
        else
        {
            double y = pad;
            double maxRowW = 0;
            var rowWidths = new List<double>();
            foreach (var layer in layers)
            {
                double w = layer.Sum(n => n.W) + Math.Max(0, layer.Count() - 1) * gapCross;
                rowWidths.Add(w);
                maxRowW = Math.Max(maxRowW, w);
            }

            for (int li = 0; li < layers.Count; li++)
            {
                var items = layers[li].ToList();
                double rowH = items.Max(n => n.H);
                double x = pad + (maxRowW - rowWidths[li]) / 2.0;
                foreach (FlowNode node in items)
                {
                    node.X = x;
                    node.Y = y + (rowH - node.H) / 2.0;
                    x += node.W + gapCross;
                }

                y += rowH + gapMain;
            }

            totalW = maxRowW + pad * 2;
            totalH = y - gapMain + pad;
        }

        string markerId = "mmd-arr";
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(totalW)}\" height=\"{N(totalH)}\" viewBox=\"0 0 {N(totalW)} {N(totalH)}\" role=\"img\" aria-label=\"Mermaid flowchart\">");
        svg.Append($"<defs><marker id=\"{markerId}\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M 0 1 L 10 5 L 0 9 z\" fill=\"{p.Edge}\"/></marker></defs>");

        // Draw edges first
        foreach (FlowEdge e in edges)
        {
            FlowNode a = nodes[e.From];
            FlowNode b = nodes[e.To];
            (double x1, double y1, double x2, double y2) = ConnectPoints(a, b, horizontal);
            string dash = e.Dashed ? " stroke-dasharray=\"5,4\"" : string.Empty;
            string strokeW = e.Thick ? "2.4" : "1.5";
            double mx = (x1 + x2) / 2.0;
            double my = (y1 + y2) / 2.0;

            string path = horizontal
                ? string.Create(CultureInfo.InvariantCulture, $"M {N(x1)} {N(y1)} C {N(mx)} {N(y1)}, {N(mx)} {N(y2)}, {N(x2)} {N(y2)}")
                : string.Create(CultureInfo.InvariantCulture, $"M {N(x1)} {N(y1)} C {N(x1)} {N(my)}, {N(x2)} {N(my)}, {N(x2)} {N(y2)}");

            svg.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{p.Edge}\" stroke-width=\"{strokeW}\"{dash} marker-end=\"url(#{markerId})\"/>");
            if (e.Label.Length > 0)
            {
                double lw = EstimateTextWidth(e.Label) + 12;
                svg.Append(CultureInfo.InvariantCulture,
                    $"<rect x=\"{N(mx - lw / 2)}\" y=\"{N(my - 10)}\" width=\"{N(lw)}\" height=\"20\" rx=\"4\" fill=\"{p.Surface}\"/>");
                svg.Append(CultureInfo.InvariantCulture,
                    $"<text x=\"{N(mx)}\" y=\"{N(my + 4)}\" text-anchor=\"middle\" font-size=\"11\" fill=\"{p.Muted}\">{WebUtility.HtmlEncode(e.Label)}</text>");
            }
        }

        // Draw nodes
        foreach (FlowNode node in nodeOrder)
        {
            double cx = node.X + node.W / 2.0;
            double cy = node.Y + node.H / 2.0;
            switch (node.Shape)
            {
                case NodeShape.Diamond:
                    svg.Append(CultureInfo.InvariantCulture,
                        $"<polygon points=\"{N(cx)},{N(node.Y)} {N(node.X + node.W)},{N(cy)} {N(cx)},{N(node.Y + node.H)} {N(node.X)},{N(cy)}\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
                    break;
                case NodeShape.Stadium:
                    svg.Append(CultureInfo.InvariantCulture,
                        $"<rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.W)}\" height=\"{N(node.H)}\" rx=\"{N(node.H / 2)}\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
                    break;
                case NodeShape.Circle:
                    double r = Math.Max(node.W, node.H) / 2.0;
                    svg.Append(CultureInfo.InvariantCulture,
                        $"<ellipse cx=\"{N(cx)}\" cy=\"{N(cy)}\" rx=\"{N(node.W / 2)}\" ry=\"{N(node.H / 2)}\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
                    break;
                case NodeShape.Rounded:
                    svg.Append(CultureInfo.InvariantCulture,
                        $"<rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.W)}\" height=\"{N(node.H)}\" rx=\"10\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
                    break;
                default:
                    svg.Append(CultureInfo.InvariantCulture,
                        $"<rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.W)}\" height=\"{N(node.H)}\" rx=\"6\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
                    break;
            }

            svg.Append(CultureInfo.InvariantCulture,
                $"<text x=\"{N(cx)}\" y=\"{N(cy + 4.5)}\" text-anchor=\"middle\" font-size=\"13\" font-weight=\"500\" fill=\"{p.Text}\">{WebUtility.HtmlEncode(node.Label)}</text>");
        }

        svg.Append("</svg>");
        return svg.ToString();
    }

    private static (double X1, double Y1, double X2, double Y2) ConnectPoints(FlowNode a, FlowNode b, bool horizontal)
    {
        if (horizontal)
        {
            if (b.X >= a.X)
                return (a.X + a.W, a.Y + a.H / 2, b.X, b.Y + b.H / 2);
            return (a.X, a.Y + a.H / 2, b.X + b.W, b.Y + b.H / 2);
        }

        if (b.Y >= a.Y)
            return (a.X + a.W / 2, a.Y + a.H, b.X + b.W / 2, b.Y);
        return (a.X + a.W / 2, a.Y, b.X + b.W / 2, b.Y + b.H);
    }

    private static FlowNode? ParseNodeToken(string token, Func<string, string?, NodeShape?, FlowNode> getOrAdd)
    {
        token = token.Trim();
        if (token.Length == 0)
            return null;

        Match m = NodeTokenRegex().Match(token);
        if (!m.Success)
            return null;

        string id = m.Groups[1].Value;
        string rest = m.Groups[2].Value.Trim();
        if (rest.Length == 0)
            return getOrAdd(id, null, null);

        NodeShape shape = NodeShape.Rect;
        string inner = rest;
        if (rest.StartsWith("([", StringComparison.Ordinal) && rest.EndsWith("])", StringComparison.Ordinal))
        {
            shape = NodeShape.Stadium;
            inner = rest[2..^2];
        }
        else if (rest.StartsWith("((", StringComparison.Ordinal) && rest.EndsWith("))", StringComparison.Ordinal))
        {
            shape = NodeShape.Circle;
            inner = rest[2..^2];
        }
        else if (rest.StartsWith('[') && rest.EndsWith(']'))
        {
            shape = NodeShape.Rect;
            inner = rest[1..^1];
        }
        else if (rest.StartsWith('(') && rest.EndsWith(')'))
        {
            shape = NodeShape.Rounded;
            inner = rest[1..^1];
        }
        else if (rest.StartsWith('{') && rest.EndsWith('}'))
        {
            shape = NodeShape.Diamond;
            inner = rest[1..^1];
        }

        return getOrAdd(id, Unquote(inner.Trim()), shape);
    }

    // ---- Sequence Diagram -----------------------------------------------------------------------------------------

    private sealed record SeqMsg(string From, string To, string Text, bool Dashed);

    private static string? TryRenderSequence(string source, Palette p)
    {
        var participants = new List<string>();
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var messages = new List<SeqMsg>();

        void EnsureParticipant(string id, string? label = null)
        {
            if (!labels.ContainsKey(id))
            {
                participants.Add(id);
                labels[id] = label ?? id;
            }
            else if (label is not null)
            {
                labels[id] = label;
            }
        }

        string[] lines = source.Split('\n');
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
                continue;

            Match pm = SeqParticipantRegex().Match(line);
            if (pm.Success)
            {
                string id = pm.Groups[1].Value.Trim();
                string alias = pm.Groups[2].Success ? pm.Groups[2].Value.Trim() : id;
                EnsureParticipant(id, alias);
                continue;
            }

            Match mm = SeqMessageRegex().Match(line);
            if (mm.Success)
            {
                string from = mm.Groups[1].Value.Trim();
                string arrow = mm.Groups[2].Value;
                string to = mm.Groups[3].Value.Trim();
                string msg = mm.Groups[4].Value.Trim();
                EnsureParticipant(from);
                EnsureParticipant(to);
                messages.Add(new SeqMsg(from, to, msg, arrow.StartsWith("--", StringComparison.Ordinal)));
            }
        }

        if (participants.Count == 0 || messages.Count == 0 || participants.Count > 12)
            return null;

        const double pad = 20;
        const double boxH = 34;
        const double colGap = 150;
        const double rowH = 44;

        double totalW = Math.Max(220, (participants.Count - 1) * colGap + 150 + pad * 2);
        double topY = pad;
        double lineStartY = topY + boxH;
        double lineEndY = lineStartY + 24 + messages.Count * rowH + 16;
        double totalH = lineEndY + pad;

        var xMap = new Dictionary<string, double>(StringComparer.Ordinal);
        for (int i = 0; i < participants.Count; i++)
            xMap[participants[i]] = pad + 75 + i * colGap;

        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(totalW)}\" height=\"{N(totalH)}\" viewBox=\"0 0 {N(totalW)} {N(totalH)}\" role=\"img\" aria-label=\"Mermaid sequence diagram\">");
        svg.Append($"<defs><marker id=\"mmd-seq\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\"><path d=\"M 0 1 L 10 5 L 0 9 z\" fill=\"{p.Edge}\"/></marker></defs>");

        foreach (string id in participants)
        {
            double cx = xMap[id];
            double bw = Math.Clamp(EstimateTextWidth(labels[id]) + 28, 86, 140);
            svg.Append(CultureInfo.InvariantCulture,
                $"<line x1=\"{N(cx)}\" y1=\"{N(lineStartY)}\" x2=\"{N(cx)}\" y2=\"{N(lineEndY)}\" stroke=\"{p.NodeBorder}\" stroke-dasharray=\"4,4\" stroke-width=\"1.2\"/>");
            svg.Append(CultureInfo.InvariantCulture,
                $"<rect x=\"{N(cx - bw / 2)}\" y=\"{N(topY)}\" width=\"{N(bw)}\" height=\"{N(boxH)}\" rx=\"6\" fill=\"{p.NodeBg}\" stroke=\"{p.NodeBorder}\" stroke-width=\"1.5\"/>");
            svg.Append(CultureInfo.InvariantCulture,
                $"<text x=\"{N(cx)}\" y=\"{N(topY + 21)}\" text-anchor=\"middle\" font-size=\"12.5\" font-weight=\"600\" fill=\"{p.Text}\">{WebUtility.HtmlEncode(labels[id])}</text>");
        }

        double y = lineStartY + 34;
        foreach (SeqMsg m in messages)
        {
            double x1 = xMap[m.From];
            double x2 = xMap[m.To];
            string dash = m.Dashed ? " stroke-dasharray=\"5,4\"" : string.Empty;
            if (Math.Abs(x1 - x2) < 1)
            {
                svg.Append(CultureInfo.InvariantCulture,
                    $"<path d=\"M {N(x1)} {N(y)} L {N(x1 + 36)} {N(y)} L {N(x1 + 36)} {N(y + 18)} L {N(x1)} {N(y + 18)}\" fill=\"none\" stroke=\"{p.Edge}\" stroke-width=\"1.5\"{dash} marker-end=\"url(#mmd-seq)\"/>");
                svg.Append(CultureInfo.InvariantCulture,
                    $"<text x=\"{N(x1 + 42)}\" y=\"{N(y + 13)}\" font-size=\"12\" fill=\"{p.Text}\">{WebUtility.HtmlEncode(m.Text)}</text>");
            }
            else
            {
                svg.Append(CultureInfo.InvariantCulture,
                    $"<line x1=\"{N(x1)}\" y1=\"{N(y)}\" x2=\"{N(x2)}\" y2=\"{N(y)}\" stroke=\"{p.Edge}\" stroke-width=\"1.5\"{dash} marker-end=\"url(#mmd-seq)\"/>");
                svg.Append(CultureInfo.InvariantCulture,
                    $"<text x=\"{N((x1 + x2) / 2)}\" y=\"{N(y - 6)}\" text-anchor=\"middle\" font-size=\"12\" fill=\"{p.Text}\">{WebUtility.HtmlEncode(m.Text)}</text>");
            }

            y += rowH;
        }

        svg.Append("</svg>");
        return svg.ToString();
    }

    private static string Unquote(string s)
    {
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
            return s[1..^1];
        return s;
    }

    private static double EstimateTextWidth(string text)
    {
        double w = 0;
        foreach (char c in text)
            w += c > 0x7F ? 13.0 : 7.6;
        return w;
    }

    private static string N(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(flowchart|graph)\s+(TD|TB|LR|RL|BT)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FlowHeaderRegex();

    [GeneratedRegex(@"\s*(--+>|-\.+->|==+>|--+)(?:\|([^|]*)\|)?\s*")]
    private static partial Regex FlowEdgeRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_가-힣-]+)\s*(.*)$")]
    private static partial Regex NodeTokenRegex();

    [GeneratedRegex(@"^(?:participant|actor)\s+([^\s]+)(?:\s+as\s+(.+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex SeqParticipantRegex();

    [GeneratedRegex(@"^([^-]+?)\s*(-->>|->>|-->|->)\s*([^:]+?)\s*:\s*(.*)$")]
    private static partial Regex SeqMessageRegex();
}
