using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules;

public sealed record Setting(Type OptionsType, string Section, Action<IServiceCollection>? Bind = null)
{
    private const string Suffix = "Options";

    public static Setting Of<TOptions>(string? section = null, Action<IServiceCollection>? bind = null) where TOptions : class
    {
        var name = typeof(TOptions).Name;
        var fallback = name.Length > Suffix.Length && name.EndsWith(Suffix, StringComparison.Ordinal) ? name[..^Suffix.Length] : name;
        return new Setting(typeof(TOptions), string.IsNullOrWhiteSpace(section) ? fallback : section, bind);
    }
}
