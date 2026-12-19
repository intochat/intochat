namespace DigitalBrain.Units;

public sealed class UnitRefusedException : Exception
{
    public BuildRef Build { get; }

    public string Disallowed { get; }

    public UnitRefusedException(BuildRef build, string disallowed)
        : base($"Build '{build.SourceKey}' ({build.Hash}) was refused: '{disallowed}' is not allowed.")
    {
        Build = build;
        Disallowed = disallowed;
    }
}
