using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Devices;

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
