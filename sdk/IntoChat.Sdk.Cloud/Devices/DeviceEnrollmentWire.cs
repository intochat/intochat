using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using System.Security.Cryptography;

namespace IntoChat.Sdk.Cloud.Devices;

public sealed record EnrolledDevice(string MachineId, string Name, string KeyThumbprint, DateTimeOffset EnrolledAt, bool Revoked = false);

public enum EnrollmentResult { Accepted = 0, Repeat = 1, Expired = 2, Rejected = 3 }

public sealed record EnrollmentOutcome(EnrollmentResult Result, string Brain = "", string Account = "", string DeviceName = "")
{
    public static EnrollmentOutcome Rejected { get; } = new(EnrollmentResult.Rejected);
    public static EnrollmentOutcome Expired { get; } = new(EnrollmentResult.Expired);
}

public static class DeviceKeys
{
    public static string Thumbprint(ReadOnlySpan<byte> subjectPublicKeyInfo)
        => Convert.ToBase64String(SHA256.HashData(subjectPublicKeyInfo)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class DeviceUnavailableException(string reason) : Exception(reason);
