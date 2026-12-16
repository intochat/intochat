namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Validates <c>pin-vault</c> entry names matching upstream <c>valid_name</c>
/// (<c>^[A-Za-z0-9._-]+$</c>, starting with an ASCII letter or digit).
/// </summary>
public static class PinVaultEntryName
{
    public const int MaxLength = 128;

    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength)
        {
            return false;
        }

        if (name[0] == '.')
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
