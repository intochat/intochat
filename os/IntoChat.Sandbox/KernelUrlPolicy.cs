using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Sandbox;

/// <summary>
/// Enforces constant-time enrollment key authentication and strict KernelUrl pinning
/// to prevent SSRF and AppToken exfiltration from untrusted sandbox deploy/dispatch requests.
/// </summary>
public sealed class KernelUrlPolicy
{
    private readonly byte[]? _enrollKeyBytes;
    private readonly HashSet<string> _allowedOrigins;
    private readonly bool _allowLoopback;

    public KernelUrlPolicy(IConfiguration configuration)
    {
        var enrollKey = FirstNonWhiteSpace(
            configuration["Sandbox:EnrollKey"],
            configuration["IntoChatOS:Sandbox:EnrollKey"],
            configuration["INTOCHAT_SANDBOX_ENROLL_KEY"]);
        _enrollKeyBytes = enrollKey is null ? null : Encoding.UTF8.GetBytes(enrollKey);

        _allowedOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pinned = configuration["Sandbox:KernelUrl"]
            ?? configuration["INTOCHAT_KERNEL_URL"];
        AddOriginIfValid(pinned);

        var extra = configuration["Sandbox:AllowedKernelUrls"]
            ?? configuration["INTOCHAT_SANDBOX_ALLOWED_KERNEL_URLS"];
        if (!string.IsNullOrWhiteSpace(extra))
        {
            foreach (var entry in extra.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                AddOriginIfValid(entry);
            }
        }

        _allowLoopback = _allowedOrigins.Count == 0;
    }

    public bool HasEnrollKey => _enrollKeyBytes is not null;

    public bool ValidateEnrollKey(HttpContext context)
    {
        if (_enrollKeyBytes is null)
        {
            return false;
        }

        if (!context.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var headerValues))
        {
            return false;
        }

        var provided = headerValues.ToString();
        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return providedBytes.Length == _enrollKeyBytes.Length
            && CryptographicOperations.FixedTimeEquals(providedBytes, _enrollKeyBytes);
    }

    public bool IsKernelUrlAllowed(string? kernelUrl, out string? error)
    {
        if (string.IsNullOrWhiteSpace(kernelUrl))
        {
            error = null;
            return true;
        }

        if (!Uri.TryCreate(kernelUrl, UriKind.Absolute, out var uri))
        {
            error = "KernelUrl must be an absolute URI.";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "KernelUrl must use http or https.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "KernelUrl must not contain userinfo credentials.";
            return false;
        }

        var origin = uri.GetLeftPart(UriPartial.Authority);
        if (_allowedOrigins.Contains(origin))
        {
            error = null;
            return true;
        }

        if (_allowLoopback && uri.IsLoopback)
        {
            error = null;
            return true;
        }

        error = $"KernelUrl origin '{origin}' is not in the pinned KernelUrl allowlist.";
        return false;
    }

    private void AddOriginIfValid(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && string.IsNullOrEmpty(uri.UserInfo))
        {
            _allowedOrigins.Add(uri.GetLeftPart(UriPartial.Authority));
        }
    }

    private static string? FirstNonWhiteSpace(params ReadOnlySpan<string?> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
