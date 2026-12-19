namespace DigitalBrain.Runtime.Synapses;

internal static class SerializedTypeNames
{
    public static IReadOnlyList<(string Name, string Outer, string? Assembly)> Parse(string serialized)
    {
        ArgumentNullException.ThrowIfNull(serialized);
        var names = new List<(string, string, string?)>();
        var at = 0;
        Read(serialized, ref at, names, nested: false);
        return names;
    }

    private static void Read(string s, ref int at, List<(string, string, string?)> names, bool nested)
    {
        var raw = ReadRawName(s, ref at);
        var index = names.Count;
        names.Add(("", "", null));

        ReadGenericArguments(s, ref at, names);
        SkipArrayPointerByRefSuffixes(s, ref at);
        var assembly = ReadAssemblyName(s, ref at, nested);

        var parts = raw.Split('+').Select(Plain).ToArray();
        names[index] = (string.Join('.', parts), parts[0], assembly);
    }

    private static string ReadRawName(string s, ref int at)
    {
        var start = at;
        while (at < s.Length && s[at] is not ('[' or ']' or ',' or '*' or '&'))
        {
            at++;
        }

        return s[start..at].Trim();
    }

    private static void ReadGenericArguments(string s, ref int at, List<(string, string, string?)> names)
    {
        if (at + 1 >= s.Length || s[at] != '[' || s[at + 1] is ']' or ',')
        {
            return;
        }

        at++;
        while (at < s.Length && s[at] != ']')
        {
            ReadGenericArgument(s, ref at, names);
            if (at < s.Length && s[at] == ',')
            {
                at++;
            }
        }

        at++;
    }

    private static void ReadGenericArgument(string s, ref int at, List<(string, string, string?)> names)
    {
        if (s[at] == '[')
        {
            at++;
            Read(s, ref at, names, nested: true);
            if (at < s.Length && s[at] == ']')
            {
                at++;
            }
        }
        else
        {
            Read(s, ref at, names, nested: true);
        }
    }

    private static void SkipArrayPointerByRefSuffixes(string s, ref int at)
    {
        while (at < s.Length && (s[at] is '*' or '&' || (s[at] == '[' && at + 1 < s.Length && s[at + 1] is ']' or ',')))
        {
            if (s[at] == '[')
            {
                while (at < s.Length && s[at] != ']')
                {
                    at++;
                }
            }

            at++;
        }
    }

    private static string? ReadAssemblyName(string s, ref int at, bool nested)
    {
        if (at >= s.Length || s[at] != ',')
        {
            return null;
        }

        at++;
        var from = at;
        while (at < s.Length && (!nested || s[at] != ']'))
        {
            at++;
        }

        return s[from..at].Split(',')[0].Trim();
    }

    private static string Plain(string part)
    {
        var tick = part.IndexOf('`', StringComparison.Ordinal);
        return tick < 0 ? part : part[..tick];
    }
}
