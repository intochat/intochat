namespace IntoChat.Modules.Identity.Accounts;

public interface IPresenceProof
{
    string Token { get; }
    bool MatchesHeader(string? candidate);
    string IssueCookieValue();
    bool MatchesCookie(string? cookieValue);
}
