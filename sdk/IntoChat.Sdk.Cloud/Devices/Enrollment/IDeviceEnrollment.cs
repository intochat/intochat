using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Routing;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Cloud.Devices.Enrollment;

[NeuronAlias("devices.enrollment"), DefaultNeuronType("devices.enrollment")]
public interface IDeviceEnrollment
{
    static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(5);
    static string Key(string brain) => $"{brain}/device-enrollment";

    Task<Code> Mint();
    Task<EnrolledDevice[]> List();
    Task Revoke(string machineId);
    [Internal] Task<EnrollmentOutcome> Redeem(string codeHash, string machineId, string keyThumbprint, string machineName);
    [Internal] Task<bool> IsLive(string machineId, string keyThumbprint);
}

public interface IDeviceEnrollmentRedeemer
{
    Task<EnrollmentOutcome> Redeem(string code, string machineId, string machineKeyThumbprint, string machineName);
}
