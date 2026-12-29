using System.Text.Json.Serialization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;

namespace IntoChat.Sdk.Cloud.Devices;

[JsonSerializable(typeof(RuntimeId))]
[JsonSerializable(typeof(InstallProgress))]
[JsonSerializable(typeof(Install))]
[JsonSerializable(typeof(InstallChanged))]
[JsonSerializable(typeof(Hardware))]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(EnrolledDevice))]
[JsonSerializable(typeof(EnrolledDevice[]))]
[JsonSerializable(typeof(EnrollmentOutcome))]
[JsonSerializable(typeof(EnrollmentResult))]
[JsonSerializable(typeof(ComputeConsentMode))]
[JsonSerializable(typeof(ClientDevicePlatform))]
[JsonSerializable(typeof(ComputeNodeStatus))]
[JsonSerializable(typeof(ComputeExecutionTarget))]
[JsonSerializable(typeof(ComputeCapabilityAdvertisement))]
[JsonSerializable(typeof(ConnectedComputeNode))]
[JsonSerializable(typeof(ConnectedComputeNode[]))]
[JsonSerializable(typeof(ComputeRouteDecision))]
[JsonSerializable(typeof(ConnectedSandboxRequest))]
[JsonSerializable(typeof(ConnectedSandboxResponse))]
public sealed partial class DevicesJson : JsonSerializerContext;
