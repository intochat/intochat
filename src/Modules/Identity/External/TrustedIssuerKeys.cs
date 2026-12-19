using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.External;

internal sealed partial class TrustedIssuerKeys : IDisposable
{
    private readonly Dictionary<string, (ECDsa Key, string Audience, TrustedIssuer Options)> _issuers = new(StringComparer.Ordinal);

    public TrustedIssuerKeys(IOptions<AuthOptions> options)
    {
        foreach (var issuer in options.Value.TrustedIssuers)
        {
            _issuers[issuer.Name] = (ExternalSignInTicket.ImportPublicKey(issuer.PublicKey), issuer.Audience, issuer);
        }
    }

    public bool Any => _issuers.Count > 0;

    public (ECDsa Key, string Audience)? Of(string issuer) => _issuers.TryGetValue(issuer, out var trusted) ? (trusted.Key, trusted.Audience) : null;

    public (ECDsa Key, string Audience)? ServicesOf(string issuer)
        => _issuers.TryGetValue(issuer, out var trusted) && trusted.Options.Services ? (trusted.Key, trusted.Audience) : null;

    public void Dispose()
    {
        foreach (var (key, _, _) in _issuers.Values) { key.Dispose(); }
    }

    internal static string? Problem(TrustedIssuer[]? issuers)
    {
        if (issuers is null) { return null; }
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < issuers.Length; index++)
        {
            if (ValidateIssuerEntry(issuers[index], index, names) is { } problem) { return problem; }
        }

        return null;
    }

    private static string? ValidateIssuerEntry(TrustedIssuer? issuer, int index, HashSet<string> names)
    {
        var key = AuthKeys.TrustedIssuers + ":" + index;
        if (issuer is null || !IssuerName().IsMatch(issuer.Name)) { return $"{key}:Name must be 1-100 characters of letters, digits, '.', '-' or '_'."; }
        if (!names.Add(issuer.Name)) { return $"{key}:Name '{issuer.Name}' is listed twice."; }
        if (string.IsNullOrWhiteSpace(issuer.Audience) || issuer.Audience.Length > 500) { return $"{key}:Audience must name this install (1-500 characters)."; }
        try { using var _ = ExternalSignInTicket.ImportPublicKey(issuer.PublicKey); return null; }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return $"{key}:PublicKey must be a P-256 SubjectPublicKeyInfo in base64.";
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex IssuerName();
}

internal sealed class TrustedIssuersValidation : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
        => TrustedIssuerKeys.Problem(options.TrustedIssuers) is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
}
