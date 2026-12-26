using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Identity.Codes;

internal sealed class CodeBook : ICodeBook
{
    private static readonly BrainId SystemBrain = new(ICodeKey.Key[..ICodeKey.Key.IndexOf('/')]);

    private readonly INeuronProxies _proxies;
    private readonly CallerAuthority? _edge;

    public CodeBook(IServiceProvider services)
        : this(
            (services ?? throw new ArgumentNullException(nameof(services))).GetRequiredService<INeuronProxies>(),
            services.GetService<CallerAuthority>())
    {
    }

    internal CodeBook(INeuronProxies proxies, CallerAuthority? edge = null)
    {
        _proxies = proxies ?? throw new ArgumentNullException(nameof(proxies));
        _edge = edge;
    }

    public async Task<string> Bind(Code code, CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt)
    {
        using (_edge?.Enter(_edge.Module(IdentityModule.Id, SystemBrain)))
        {
            var key = await _proxies.Get<ICodeKey>(ICodeKey.Key).Get().ConfigureAwait(false);
            var hash = code.Hash(key);
            await _proxies.Get<ICodeIndex>(ICodeIndex.Key(hash)).Bind(purpose, brain.Value, reference, expiresAt).ConfigureAwait(false);
            return hash;
        }
    }

    public async Task<string> HashOf(Code code)
    {
        using (_edge?.Enter(_edge.Module(IdentityModule.Id, SystemBrain)))
        {
            var key = await _proxies.Get<ICodeKey>(ICodeKey.Key).Get().ConfigureAwait(false);
            return code.Hash(key);
        }
    }

    public async Task<CodeTarget?> Find(CodePurpose purpose, string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        using (_edge?.Enter(_edge.Module(IdentityModule.Id, SystemBrain)))
        {
            return await _proxies.Get<ICodeIndex>(ICodeIndex.Key(hash)).Resolve(purpose).ConfigureAwait(false);
        }
    }

    public async Task<CodeTarget?> Lookup(CodePurpose purpose, string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        using (_edge?.Enter(_edge.Module(IdentityModule.Id, SystemBrain)))
        {
            return await _proxies.Get<ICodeIndex>(ICodeIndex.Key(hash)).Lookup(purpose).ConfigureAwait(false);
        }
    }

    public async Task Spend(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        using (_edge?.Enter(_edge.Module(IdentityModule.Id, SystemBrain)))
        {
            await _proxies.Get<ICodeIndex>(ICodeIndex.Key(hash)).Spend().ConfigureAwait(false);
        }
    }
}
