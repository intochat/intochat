namespace DigitalBrain.Log;

/// <summary>
/// A bounded, single-line identifier stripped of control characters (CR/LF/etc.)
/// so untrusted edge inputs cannot forge or inject log entries.
/// </summary>
public readonly record struct SafeIdentifier
{
    public string Value { get; }

    private SafeIdentifier(string value) => Value = value;

    public static SafeIdentifier Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return new SafeIdentifier(string.Empty);
        }

        var hasControl = false;
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
            {
                hasControl = true;
                break;
            }
        }

        if (!hasControl)
        {
            return new SafeIdentifier(value);
        }

        var buffer = new char[value.Length];
        var length = 0;
        foreach (var ch in value)
        {
            if (!char.IsControl(ch))
            {
                buffer[length++] = ch;
            }
        }

        return new SafeIdentifier(new string(buffer, 0, length));
    }

    public override string ToString() => Value;
}
