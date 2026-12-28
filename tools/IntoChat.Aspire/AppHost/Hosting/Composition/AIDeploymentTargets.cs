using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Aspire.Hosting;

public sealed class DeviceDeployment
{
    private readonly Dictionary<string, string> _attached = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ModelCard> _prefetchCards = [];

    internal bool OllamaEnabled { get; private set; } = true;
    internal string? OllamaEndpoint { get; private set; }
    internal bool FoundryLocalEnabled { get; private set; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    internal bool LlamaCppEnabled { get; private set; } = true;
    internal IReadOnlyDictionary<string, string> Attached => _attached;
    internal RoleBindings RoleBindings { get; } = new();
    internal IReadOnlyList<ModelCard> PrefetchCards => _prefetchCards;

    public DeviceDeployment Ollama(Uri? endpoint = null)
    {
        if (endpoint is not null)
        {
            ValidateHttpUri(endpoint, nameof(endpoint));
            OllamaEndpoint = endpoint.OriginalString;
        }

        OllamaEnabled = true;
        return this;
    }

    public DeviceDeployment FoundryLocal()
    {
        FoundryLocalEnabled = true;
        return this;
    }

    public DeviceDeployment LlamaCpp(bool enabled = true)
    {
        LlamaCppEnabled = enabled;
        return this;
    }

    public DeviceDeployment Attach(string name, Uri url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(url);
        ValidateHttpUri(url, nameof(url));
        _attached[name.Trim()] = url.OriginalString;
        return this;
    }

    public DeviceDeployment Roles(Action<RoleBindings> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(RoleBindings);
        foreach (var (role, card) in RoleBindings.Bindings)
        {
            if (card.Where != Where.Device)
            {
                throw new ArgumentException($"Model '{card.Id.Value}' cannot fill Device role {role}: it runs in {card.Where}, not Device.", nameof(configure));
            }
        }

        return this;
    }

    public DeviceDeployment Prefetch(params ModelCard[] cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        foreach (var card in cards)
        {
            ArgumentNullException.ThrowIfNull(card);
            if (card.Where != Where.Device)
            {
                throw new ArgumentException($"Model '{card.Id.Value}' cannot be prefetched on a device: it runs in {card.Where}, not Device.", nameof(cards));
            }

            _prefetchCards.Add(card);
        }

        return this;
    }

    private static void ValidateHttpUri(Uri uri, string paramName)
    {
        if (!uri.IsAbsoluteUri
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException($"'{uri}' must be an absolute HTTP(S) URI without credentials.", paramName);
        }
    }
}

public sealed class CloudDeployment
{
    internal bool AzureFoundryEnabled { get; private set; }
    internal string? AzureFoundryEndpoint { get; private set; }
    internal RoleBindings RoleBindings { get; } = new();

    public CloudDeployment AzureFoundry(Uri? endpoint = null)
    {
        if (endpoint is not null)
        {
            if (!endpoint.IsAbsoluteUri
                || (!string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    && !(string.Equals(endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && endpoint.IsLoopback))
                || !string.IsNullOrEmpty(endpoint.UserInfo)
                || !string.IsNullOrEmpty(endpoint.Query)
                || !string.IsNullOrEmpty(endpoint.Fragment))
            {
                throw new ArgumentException($"'{endpoint}' must be an absolute HTTPS URI (or loopback HTTP) without credentials, query strings, or fragments.", nameof(endpoint));
            }

            AzureFoundryEndpoint = endpoint.OriginalString;
        }

        AzureFoundryEnabled = true;
        return this;
    }

    public CloudDeployment AzureFoundry(string? endpoint)
        => string.IsNullOrWhiteSpace(endpoint) ? AzureFoundry((Uri?)null) : AzureFoundry(new Uri(endpoint.Trim(), UriKind.Absolute));

    public CloudDeployment Roles(Action<RoleBindings> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(RoleBindings);
        foreach (var (role, card) in RoleBindings.Bindings)
        {
            if (card.Where == Where.Device)
            {
                throw new ArgumentException($"Model '{card.Id.Value}' cannot fill Cloud role {role}: it runs on {card.Where}, not Cloud.", nameof(configure));
            }
        }

        return this;
    }
}

public sealed class RoleBindings
{
    private readonly Dictionary<ModelRole, ModelCard> _bindings = [];

    internal IReadOnlyDictionary<ModelRole, ModelCard> Bindings => _bindings;

    public RoleBindings Light(ModelCard card) => Bind(ModelRole.Light, card);
    public RoleBindings Medium(ModelCard card) => Bind(ModelRole.Medium, card);
    public RoleBindings Hard(ModelCard card) => Bind(ModelRole.Hard, card);
    public RoleBindings Vision(ModelCard card) => Bind(ModelRole.Vision, card);
    public RoleBindings Chat(ModelCard card) => Bind(ModelRole.Medium, card);
    public RoleBindings Think(ModelCard card) => Bind(ModelRole.Hard, card);
    public RoleBindings Fast(ModelCard card) => Bind(ModelRole.Light, card);
    public RoleBindings Hear(ModelCard card) => Bind(ModelRole.Hear, card);
    public RoleBindings Speak(ModelCard card) => Bind(ModelRole.Speak, card);
    public RoleBindings Talk(ModelCard card) => Bind(ModelRole.Talk, card);
    public RoleBindings Embed(ModelCard card) => Bind(ModelRole.Embed, card);
    public RoleBindings Image(ModelCard card) => Bind(ModelRole.Vision, card);

    public RoleBindings Bind(ModelRole role, ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var required = RoleNeeds.Of(role);
        if ((card.Can & required) != required)
        {
            throw new ArgumentException($"Model '{card.Id.Value}' cannot fill role {role}: it requires {required}, but has {card.Can}.", nameof(card));
        }

        _bindings[role] = card;
        return this;
    }
}

public sealed class WebDeployment
{
    internal bool SearXngEnabled { get; private set; }
    internal bool BraveEnabled { get; private set; }
    internal bool BraveCloudOnly { get; private set; }
    internal bool MicrosoftLearnEnabled { get; private set; }

    public WebDeployment SearXng()
    {
        SearXngEnabled = true;
        return this;
    }

    public WebDeployment Brave(bool cloudOnly = false)
    {
        BraveEnabled = true;
        BraveCloudOnly = cloudOnly;
        return this;
    }

    public WebDeployment MicrosoftLearn()
    {
        MicrosoftLearnEnabled = true;
        return this;
    }
}
