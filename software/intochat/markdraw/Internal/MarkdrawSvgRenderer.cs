using System.Globalization;
using System.Net;
using System.Text;

namespace IntoChat.Software.Markdraw.Internal;

internal static class MarkdrawSvgRenderer
{
    public static byte[] RenderUtf8(MarkdrawCanvasState state)
    {
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1000 600\">");
        foreach (var edge in state.Edges)
        {
            var from = state.Nodes.FirstOrDefault(n => string.Equals(n.Id, edge.FromNodeId, StringComparison.Ordinal));
            var to = state.Nodes.FirstOrDefault(n => string.Equals(n.Id, edge.ToNodeId, StringComparison.Ordinal));
            if (from is null || to is null)
            {
                continue;
            }

            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "<line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"#334155\" stroke-width=\"2\" />",
                from.X,
                from.Y,
                to.X,
                to.Y);

            if (!string.IsNullOrWhiteSpace(edge.Label))
            {
                var mx = (from.X + to.X) / 2.0;
                var my = (from.Y + to.Y) / 2.0;
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<text x=\"{0}\" y=\"{1}\" font-size=\"12\">{2}</text>",
                    mx,
                    my,
                    WebUtility.HtmlEncode(edge.Label));
            }
        }

        foreach (var node in state.Nodes)
        {
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "<g data-node=\"{0}\"><rect x=\"{1}\" y=\"{2}\" width=\"120\" height=\"48\" rx=\"8\" fill=\"#0f172a\" /><text x=\"{3}\" y=\"{4}\" fill=\"#f8fafc\" font-size=\"14\">{5}</text></g>",
                WebUtility.HtmlEncode(node.Id),
                node.X - 60,
                node.Y - 24,
                node.X - 48,
                node.Y + 4,
                WebUtility.HtmlEncode(node.Label));
        }

        sb.Append("</svg>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
