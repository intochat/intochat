using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Preferences;

/// <summary>
/// Detects Windows MSIX packaged identity using <c>GetCurrentPackageFullName</c>
/// (per <c>eShopOnWinUI</c>: <c>APPMODEL_ERROR_NO_PACKAGE == 15700L</c>).
/// </summary>
public static partial class RuntimeHelper
{
    public const long AppModelErrorNoPackage = 15700L;

    public static bool IsMSIX
    {
        get
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                var length = 0;
                return GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetCurrentPackageFullName", SetLastError = false)]
    private static partial int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);
}
