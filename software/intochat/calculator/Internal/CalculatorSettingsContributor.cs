using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;

namespace IntoChat.Software.Calculator.Internal;

internal sealed class CalculatorSettingsContributor : ISettingsContributor<CalculatorOptions>
{
    public CalculatorOptions DefaultValue { get; } = new();

    public SettingsSchema DescribeSettings() => new(
        CalculatorSoftware.PackageId,
        "Calculator",
        "calculate",
        [
            new SettingField("MaxTapeEntries", "Max Tape Entries", "number", "Maximum number of history entries retained on the tape."),
            new SettingField("SignificantDigits", "Significant Digits", "number", "Significant digits used to format evaluated results."),
        ]);
}
