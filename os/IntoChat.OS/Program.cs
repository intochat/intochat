using IntoChat.OS.Supervisor;

var isPid1 = args.Any(static a => string.Equals(a, "--pid1", StringComparison.OrdinalIgnoreCase));
var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");

await using var os = new OperatingSystemHost(new OperatingSystemBootOptions(home, IsPid1BareMetal: isPid1));

if (args.Contains("--status", StringComparer.OrdinalIgnoreCase))
{
    var doc = os.LockStore.Read();
    Console.WriteLine($"IntoChat.OS Supervisor (PID1={isPid1}, ActiveSoftware={doc.Entries.Count})");
    foreach (var entry in doc.Entries.Values.OrderBy(static e => e.FullName, StringComparer.Ordinal))
    {
        Console.WriteLine($"  {entry.FullName,-28} {entry.ActiveRevision,-16} {entry.MerkleRootCid}");
    }

    return 0;
}

return 0;
