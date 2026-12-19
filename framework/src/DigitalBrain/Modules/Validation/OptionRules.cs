using System.Text;
using DigitalBrain.Rules;

namespace DigitalBrain.Modules.Validation;


public sealed record Required(string Path, object? Value) : Rule($"required:{Path}")
{
    public override bool Broken => Value is null || Value is string text && string.IsNullOrWhiteSpace(text);

    public override string Message => "A value is required.";

    public override string ToString() => $"Required {{ Name = {Name}, Path = {Path} }}";
}

public sealed record StringLength(string Path, string? Value, int Minimum, int Maximum) : Rule($"length:{Path}")
{
    public override bool Broken
    {
        get
        {
            Bounds.Check(Minimum, Maximum);
            if (Value is null) { return false; }
            var length = Value.EnumerateRunes().Count();
            return length < Minimum || length > Maximum;
        }
    }

    public override string Message => $"Use between {Minimum} and {Maximum} characters.";

    public override string ToString() => $"StringLength {{ Name = {Name}, Path = {Path}, Minimum = {Minimum}, Maximum = {Maximum} }}";
}

public sealed record Utf8Length(string Path, string? Value, int MaximumBytes) : Rule($"utf8_bytes:{Path}")
{
    public override bool Broken
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(MaximumBytes);
            return Value is not null && Encoding.UTF8.GetByteCount(Value) > MaximumBytes;
        }
    }

    public override string Message => $"Use at most {MaximumBytes} UTF-8 bytes.";

    public override string ToString() => $"Utf8Length {{ Name = {Name}, Path = {Path}, MaximumBytes = {MaximumBytes} }}";
}

public sealed record ArrayLength<T>(string Path, T[]? Value, int Minimum, int Maximum) : Rule($"length:{Path}")
{
    public override bool Broken
    {
        get
        {
            Bounds.Check(Minimum, Maximum);
            return Value is not null && (Value.Length < Minimum || Value.Length > Maximum);
        }
    }

    public override string Message => $"Use between {Minimum} and {Maximum} items.";

    public override string ToString() => $"ArrayLength {{ Name = {Name}, Path = {Path}, Minimum = {Minimum}, Maximum = {Maximum} }}";
}

public sealed record NumberRange(string Path, decimal Value, decimal Minimum, decimal Maximum) : Rule($"range:{Path}")
{
    public override bool Broken
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(Maximum, Minimum);
            return Value < Minimum || Value > Maximum;
        }
    }

    public override string Message => $"Use a value between {Minimum} and {Maximum}.";

    public override string ToString() => $"NumberRange {{ Name = {Name}, Path = {Path}, Minimum = {Minimum}, Maximum = {Maximum} }}";
}

public sealed record HttpUri(string Path, Uri? Value) : Rule($"uri:{Path}")
{
    public override bool Broken => Value is not null && (!Value.IsAbsoluteUri || Value.Scheme is not ("http" or "https"));

    public override string Message => "Use an absolute HTTP or HTTPS URI.";

    public override string ToString() => $"HttpUri {{ Name = {Name}, Path = {Path} }}";
}

internal static class Bounds
{
    internal static void Check(int minimum, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimum);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximum, minimum);
    }
}
