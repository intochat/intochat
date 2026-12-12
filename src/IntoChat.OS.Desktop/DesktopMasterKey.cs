using DigitalBrain.Runtime.Orleans;

// The launcher's master key. MachineKeyFile owns the file: its format, the one mint and the rule that an existing key is never replaced.
// The launcher adds only what its own earlier versions left behind: legacy homes and the old master-key.dpapi name.
internal static class DesktopMasterKey
{
    public static string LoadOrCreate(DesktopLayout layout, IMachineKeyProtector? protector = null, string? localAppDataPath = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        protector ??= MachineKeyProtectors.ForCurrentPlatform();
        _ = DesktopBootstrap.MigrateLegacyHome(layout, localAppDataPath);
        AdoptLegacyKeyFile(layout, protector);
        return MachineKeyFile.LoadOrMint(layout.MasterKeyPath, layout.StateDirectory, protector, () => PrepareFolder(layout.MasterKeyPath));
    }

    public static string? Read(string keyPath, IMachineKeyProtector? protector = null)
        => MachineKeyFile.Read(keyPath, protector ?? MachineKeyProtectors.ForCurrentPlatform());

    public static void Restore(string keyPath, string key, IMachineKeyProtector? protector = null)
        => MachineKeyFile.Create(keyPath, key, protector ?? MachineKeyProtectors.ForCurrentPlatform(), () => PrepareFolder(keyPath));

    // An older launcher kept the key in <Home>/master-key.dpapi. Once it opens, a complete copy of its bytes is moved in as master.key
    // where none exists; the old file stays as it is. Losing a race to another start leaves that start's file, which the load then reads.
    private static void AdoptLegacyKeyFile(DesktopLayout layout, IMachineKeyProtector protector)
    {
        if (File.Exists(layout.MasterKeyPath) || !File.Exists(layout.LegacyMasterKeyPath)) { return; }
        _ = MachineKeyFile.Read(layout.LegacyMasterKeyPath, protector);
        PrepareFolder(layout.MasterKeyPath);
        _ = MachineKeyFile.CopyNew(layout.LegacyMasterKeyPath, layout.MasterKeyPath);
    }

    private static void PrepareFolder(string keyPath)
    {
        var fullKeyPath = Path.GetFullPath(keyPath);
        if (File.Exists(fullKeyPath)) { return; }
        var folder = Path.GetDirectoryName(fullKeyPath)!;
        Directory.CreateDirectory(folder);
        if (File.Exists(fullKeyPath)) { return; }
        DesktopBootstrap.RestrictDirectoryToCurrentUser(folder);
    }
}
