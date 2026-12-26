namespace IntoChat.Software.Browser.Contracts;

public enum SearchProvider
{
    Off = 0,
    Free = 1,
    Searxng = 2,
    Brave = 3,
    Tavily = 4,
    Native = 5,
}

public sealed class WebModuleOptions
{
    public SearchProvider Provider { get; set; } = SearchProvider.Free;
    public Uri? SearxngUrl { get; set; }
    public string? BraveApiKey { get; set; }
    public string? TavilyApiKey { get; set; }
}
