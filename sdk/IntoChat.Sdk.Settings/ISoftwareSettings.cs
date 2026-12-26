using IntoChat.Settings;

namespace IntoChat.Sdk.Settings;

public interface ISoftwareSettings<TOptions>
    where TOptions : class, new()
{
    ValueTask<TOptions> GetAsync(BrainId brain, CancellationToken ct = default);

    ValueTask UpdateAsync(BrainId brain, Func<TOptions, TOptions> patch, CancellationToken ct = default);
}

public interface ISettingsContributor<TOptions> : ISettingsContributor
    where TOptions : class, new()
{
    TOptions DefaultValue { get; }
}
