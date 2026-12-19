namespace IntoChat.OS.Host.Custody.PinVault;

public static class PinVaultEntryName
{
    public const int MaxLength = 128;

    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength || name[0] == '.')
        {
            return false;
        }

        foreach (var ch in name)
        {
            var valid = (ch is >= 'A' and <= 'Z')
                || (ch is >= 'a' and <= 'z')
                || (ch is >= '0' and <= '9')
                || ch is '.' or '_' or '-';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }
}
