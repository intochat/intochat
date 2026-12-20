namespace IntoChat.SystemLifecycle.Domain;

public sealed class UefiSecureBootKeyEnroller
{
    public const string IntoChatPkSubject = "CN=IntoChat Sovereign OS Platform Key (PK)";
    public const string IntoChatKekSubject = "CN=IntoChat Sovereign OS Key Exchange Key (KEK)";
    public const string IntoChatUkiDbSubject = "CN=IntoChat Sovereign OS UKI Signer (db)";
    public const string MicrosoftUefiOptionRomCaSubject = "CN=Microsoft Corporation UEFI CA 2011 (Option ROM Compatibility)";

    public sealed record SecureBootEnrollmentReceipt(bool EnrolledCustomPk, string[] EnrolledDbCertificates, bool PreservedOptionRomDisplaySafety);

    public SecureBootEnrollmentReceipt BuildDbEnrollmentPlan(
        bool setupModeAvailable, bool discreteGpuOptionRomPresent, bool allowOptionRomCaWhenNeeded = true)
    {
        if (!setupModeAvailable)
        {
            throw new InvalidOperationException("UEFI firmware is not in Secure Boot Setup Mode. Clear PK in UEFI setup or disable custom PK enrollment.");
        }

        if (discreteGpuOptionRomPresent && !allowOptionRomCaWhenNeeded)
        {
            throw new InvalidOperationException("SAFETY REFUSAL: Discrete PCIe GPU Option ROM detected; enrolling custom PK without UEFI Option ROM CA in db risks black-screen video bricking.");
        }

        string[] dbCerts = discreteGpuOptionRomPresent ? [IntoChatUkiDbSubject, MicrosoftUefiOptionRomCaSubject] : [IntoChatUkiDbSubject];
        return new SecureBootEnrollmentReceipt(true, dbCerts, true);
    }
}

public sealed class PortablePartitionExpander
{
    public sealed record ExpansionResult(bool Expanded, long NewCapacityBytes, bool SealedWithMotherboardTpm2);

    public ExpansionResult ExpandAndInitializePortableStateIfNeeded(
        long totalUsbDiskBytes, long reservedSystemBytes, bool alreadyInitializedLuks2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalUsbDiskBytes, reservedSystemBytes);
        var stateBytes = totalUsbDiskBytes - reservedSystemBytes;
        return new ExpansionResult(!alreadyInitializedLuks2, stateBytes, SealedWithMotherboardTpm2: false);
    }
}
