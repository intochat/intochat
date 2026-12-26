namespace IntoChat.Sdk.Identity;

public interface IPresenceProof
{
    string Token { get; }
    bool MatchesHeader(string? candidate);
    string IssueCookieValue();
    bool MatchesCookie(string? cookieValue);
}
