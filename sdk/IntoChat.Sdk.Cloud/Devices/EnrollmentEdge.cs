using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Cloud.Devices;

public static class EnrollmentEdge
{
    public const string Redeem = "/devices/enrollment/redeem";
    public const string RedeemOperation = "devices.enrollment.redeem";
    public const string Mint = "/devices/enrollment/mint";
    public const string MintOperation = "devices.enrollment.mint";
    public const string List = "/brains/{brainId}/devices/enrollment";
    public const string ListOperation = "devices.enrollment.list";
    public const string Live = "/brains/{brainId}/devices/enrollment/live";
    public const string LiveOperation = "devices.enrollment.live";
    public const int MaxBodyBytes = 8 * 1024;

    public static string ListFor(string brainId) => "/brains/" + Uri.EscapeDataString(brainId) + "/devices/enrollment";
    public static string LiveFor(string brainId, string machineId, string thumbprint)
        => ListFor(brainId) + "/live?machine=" + Uri.EscapeDataString(machineId) + "&thumbprint=" + Uri.EscapeDataString(thumbprint);
}

public sealed record RedeemRequest(string Code, string MachineId, string KeyThumbprint, string MachineName);

public sealed record RedeemResponse(string Result, string Brain, string Account, string DeviceName)
{
    public static RedeemResponse From(EnrollmentOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return new(outcome.Result.ToString().ToLowerInvariant(), outcome.Brain, outcome.Account, outcome.DeviceName);
    }

    public EnrollmentOutcome ToOutcome()
        => Enum.TryParse<EnrollmentResult>(Result, ignoreCase: true, out var result) && Enum.IsDefined(result)
            ? new EnrollmentOutcome(result, Brain, Account, DeviceName)
            : EnrollmentOutcome.Rejected;
}

public sealed record MintRequest(string BrainId);
public sealed record MintResponse(string Code, DateTimeOffset ExpiresAt);
public sealed record LiveResponse(bool Live);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MintRequest))]
[JsonSerializable(typeof(MintResponse))]
[JsonSerializable(typeof(RedeemRequest))]
[JsonSerializable(typeof(RedeemResponse))]
[JsonSerializable(typeof(LiveResponse))]
[JsonSerializable(typeof(EnrolledDevice[]))]
public sealed partial class EnrollmentEdgeJson : JsonSerializerContext;
