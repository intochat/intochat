namespace IntoChat.Software.IntoChat.Calculator;

[SoftwarePackage("intochat", "calculator", "1.0.0")]
public sealed class CalculatorPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "calculator"), "1.0.0")
    {
        Title = "Calculator",
        Description = "Reference declarative IntoChat.UI calculator screen and deterministic DigitalBrain signal handler.",
        Category = global::IntoChat.Sdk.Wire.SoftwareCategory.App,
        Delivery = global::IntoChat.Sdk.Wire.SoftwareDeliveryKind.WasiModule,
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Scripts = ["scripts/calculator.cs"],
    };
}
