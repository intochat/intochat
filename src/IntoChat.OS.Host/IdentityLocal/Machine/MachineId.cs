using System.Text;

namespace DigitalBrain.Identity.Local.Machine;

public sealed class MachineId
{
    private const int ReadMaxAttempts = 128;
    private const int InvalidContentMaxAttempts = 32;

    private readonly Lazy<string> _value;

    public MachineId(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        var path = Path.GetFullPath(file);
        _value = new(() => ReadOrCreate(path));
    }

    public string Value => _value.Value;

    private static string ReadOrCreate(string file)
    {
        if (File.Exists(file)) { return Read(file); }
        if (Path.GetDirectoryName(file) is { Length: > 0 } directory) { System.IO.Directory.CreateDirectory(directory); }
        var id = Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = OperatingSystem.IsWindows() ? FileShare.None : FileShare.ReadWrite,
        };
        if (!OperatingSystem.IsWindows()) { options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; }
        try
        {
            using var stream = new FileStream(file, options);
            stream.Write(Encoding.UTF8.GetBytes(id));
            return id;
        }
        catch (IOException) when (File.Exists(file)) { return Read(file); }
    }

    private static string Read(string file)
    {
        var invalidAttempts = 0;
        var spin = new SpinWait();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var text = File.ReadAllText(file).Trim();
                if (Guid.TryParseExact(text, "N", out _)) { return text; }
                invalidAttempts++;
                if (invalidAttempts >= InvalidContentMaxAttempts || attempt >= ReadMaxAttempts)
                {
                    throw new InvalidDataException($"'{file}' does not hold a machine id.");
                }
            }
            catch (IOException) when (attempt < ReadMaxAttempts)
            {
                spin.SpinOnce();
                continue;
            }
            spin.SpinOnce();
        }
    }
}
