using System.Text.Json.Serialization;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;

namespace IntoChat.Software.Settings.Notifications;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(NotificationListResponse))]
[JsonSerializable(typeof(NotificationRequest))]
[JsonSerializable(typeof(NotificationReceipt))]
[JsonSerializable(typeof(NotificationItem[]))]
[JsonSerializable(typeof(CompanionConfig))]
[JsonSerializable(typeof(CompanionChanged))]
[JsonSerializable(typeof(SettingsShellState))]
[JsonSerializable(typeof(GeneralSettingsState))]
[JsonSerializable(typeof(AiProvidersState))]
[JsonSerializable(typeof(ConnectionsScreenState))]
[JsonSerializable(typeof(AppearanceScreenState))]
[JsonSerializable(typeof(OnboardingState))]
[JsonSerializable(typeof(OnboardingGoStep))]
[JsonSerializable(typeof(OnboardingStepMascot))]
[JsonSerializable(typeof(OnboardingSelectMascot))]
[JsonSerializable(typeof(OnboardingSetCompanionName))]
[JsonSerializable(typeof(OnboardingSetOwnerName))]
[JsonSerializable(typeof(OnboardingSelectMode))]
[JsonSerializable(typeof(OnboardingToggleCustomizeModels))]
[JsonSerializable(typeof(OnboardingToggleFloatingCompanion))]
[JsonSerializable(typeof(OnboardingRejectAgreements))]
[JsonSerializable(typeof(OnboardingFinish))]
[JsonSerializable(typeof(OnboardingSkip))]
internal sealed partial class InfrastructureJsonContext : JsonSerializerContext;
