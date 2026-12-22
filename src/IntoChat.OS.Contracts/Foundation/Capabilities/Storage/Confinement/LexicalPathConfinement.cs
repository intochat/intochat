namespace DigitalBrain.Capabilities.Storage.Confinement;

internal static class LexicalPathConfinement
{
    public static StringComparison Comparison(PathFlavor flavor) => flavor == PathFlavor.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static StringComparison DenyComparison(PathFlavor flavor) => flavor == PathFlavor.Windows || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static char Sep(PathFlavor flavor) => flavor == PathFlavor.Windows ? '\\' : '/';
    public static char Alt(PathFlavor flavor) => flavor == PathFlavor.Windows ? '/' : '\\';

    public static void RejectExtended(string path, PathFlavor flavor)
    {
        if (flavor != PathFlavor.Windows) { return; }
        var text = path.Replace('/', '\\');
        if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            throw new ConfinementDenied(ConfinementReason.Device);
        }
    }

    public static string[] Relative(string full, string root, PathFlavor flavor)
    {
        var compare = Comparison(flavor);
        var sep = Sep(flavor);
        var path = TrimSep(full.Replace(Alt(flavor), sep), flavor);
        var basePath = TrimSep(root.Replace(Alt(flavor), sep), flavor);
        if (string.Equals(path, basePath, compare)) { return []; }
        var prefix = basePath.EndsWith(sep) ? basePath : basePath + sep;
        return path.StartsWith(prefix, compare) ? path[prefix.Length..].Split(sep, StringSplitOptions.RemoveEmptyEntries) : [];
    }

    public static void RejectSegment(string segment, PathFlavor flavor)
    {
        if (flavor != PathFlavor.Windows) { return; }
        if (segment.Contains(':')) { throw new ConfinementDenied(ConfinementReason.Ads); }
        var trimmed = segment.TrimEnd(' ', '.');
        if (trimmed.Length == 0) { throw new ConfinementDenied(ConfinementReason.Name); }
        if (IsDevice(trimmed)) { throw new ConfinementDenied(ConfinementReason.Device); }
        if (IsShort(trimmed)) { throw new ConfinementDenied(ConfinementReason.Name); }
    }

    private static bool IsDevice(string segment)
    {
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var name = dot >= 0 ? segment[..dot] : segment;
        return name.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && name[3] is >= '1' and <= '9');
    }

    private static bool IsShort(string segment)
    {
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var name = dot >= 0 ? segment[..dot] : segment;
        var tilde = name.LastIndexOf('~');
        return tilde is > 0 and <= 6 && name.Length == tilde + 2 && name[tilde + 1] is >= '0' and <= '9';
    }

    public static string Lexical(string root, string input, PathFlavor flavor)
    {
        var sep = Sep(flavor);
        var text = input.Replace(Alt(flavor), sep);
        var rooted = flavor == PathFlavor.Windows ? text.StartsWith(@"\\", StringComparison.Ordinal) || (text.Length >= 2 && text[1] == ':') : text.StartsWith('/');
        var combined = rooted ? text : (root.EndsWith(sep) ? root + text.TrimStart(sep) : root + sep + text.TrimStart(sep));
        if (flavor == PathFlavor.Windows && combined.StartsWith(@"\\", StringComparison.Ordinal)) { return LexicalUnc(combined); }
        if (flavor == PathFlavor.Windows && combined.Length >= 2 && combined[1] == ':') { return LexicalDrive(combined); }
        return LexicalUnix(combined);
    }

    private static string LexicalDrive(string combined)
    {
        var drive = char.ToUpperInvariant(combined[0]) + ":\\";
        var parts = new List<string>();
        foreach (var part in (combined.Length > 3 ? combined[3..] : "").Split('\\', StringSplitOptions.RemoveEmptyEntries)) { Push(parts, part); }
        return parts.Count == 0 ? drive : drive + string.Join('\\', parts);
    }

    private static string LexicalUnc(string combined)
    {
        var bits = combined.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (bits.Length < 2) { throw new ConfinementDenied(ConfinementReason.Unc); }
        var parts = new List<string>();
        for (var i = 2; i < bits.Length; i++) { Push(parts, bits[i]); }
        var prefix = @"\\" + bits[0] + @"\" + bits[1];
        return parts.Count == 0 ? prefix : prefix + @"\" + string.Join('\\', parts);
    }

    private static string LexicalUnix(string combined)
    {
        var parts = new List<string>();
        foreach (var part in combined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") { continue; }
            if (part == "..")
            {
                if (parts.Count == 0) { throw new ConfinementDenied(ConfinementReason.Outside); }
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return "/" + string.Join('/', parts);
    }

    private static void Push(List<string> parts, string part)
    {
        var spaced = part.TrimEnd(' ');
        if (spaced == ".") { return; }
        if (spaced == "..")
        {
            if (parts.Count == 0) { throw new ConfinementDenied(ConfinementReason.Outside); }
            parts.RemoveAt(parts.Count - 1);
            return;
        }
        var name = spaced.TrimEnd('.');
        if (name.Length > 0 && name != ".") { parts.Add(name); }
    }

    public static string NormRoot(string root, PathFlavor flavor)
        => flavor == PathConfinement.Current ? PathConfinement.Normalize(root) : TrimSep(root.Replace(Alt(flavor), Sep(flavor)), flavor);

    public static string SafeNorm(string path)
    {
        try { return PathConfinement.Normalize(path); }
        catch (ArgumentException) { return path; }
        catch (NotSupportedException) { return path; }
    }

    public static string TrimSep(string path, PathFlavor flavor)
    {
        if (flavor == PathFlavor.Windows && path.Length == 3 && path[1] == ':' && path[2] == '\\') { return path; }
        if (flavor == PathFlavor.Unix && path == "/") { return path; }
        return path.TrimEnd(Sep(flavor));
    }

    public static IEnumerable<string> SegmentsOf(string full, PathFlavor flavor)
    {
        var sep = Sep(flavor);
        var text = full.Replace(Alt(flavor), sep);
        if (flavor == PathFlavor.Windows && text.Length >= 2 && text[1] == ':') { text = text.Length > 2 ? text[2..] : ""; }
        else if (flavor == PathFlavor.Windows && text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return text.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(2);
        }
        return text.Split(sep, StringSplitOptions.RemoveEmptyEntries);
    }
}
