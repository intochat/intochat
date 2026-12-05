using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class IntoChatOSResource(string name) : Resource(name)
{
    private IntoChatOSBuilder? _composition;

    public IntoChatOSBuilder Composition
    {
        get => _composition ?? throw new InvalidOperationException(
            $"IntoChatOSResource '{Name}' has no composition attached. Create it via builder.AddIntoChatOS(...) or builder.AddIntoChatOSBrain(...).");
        internal set => _composition = value ?? throw new ArgumentNullException(nameof(value));
    }
}
