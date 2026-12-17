using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace IntoChat.OS.Modules.Devices.Link;

internal readonly record struct GeneratedEnrollment(EnrollRequest Request, byte[] Spki, byte[] Pkcs8)
{
    public string Thumbprint => DeviceKeys.Thumbprint(Spki);
}

internal static class DeviceKeyEnrollment
{
    public static GeneratedEnrollment Create(Code code, string machineId, string deviceName)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = key.ExportSubjectPublicKeyInfo();
        var pkcs8 = key.ExportPkcs8PrivateKey();
        var request = new EnrollRequest(
            code.Value,
            Base64Url.EncodeToString(spki),
            machineId,
            deviceName,
            RuntimeInformation.OSDescription);
        return new GeneratedEnrollment(request, spki, pkcs8);
    }

    public static string? ComputeThumbprint(byte[]? pkcs8)
    {
        if (pkcs8 is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(pkcs8, out _);
            return DeviceKeys.Thumbprint(key.ExportSubjectPublicKeyInfo());
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
