namespace IntoChat.OS.Modules.Web.Reading;

internal static class HtmlMarkdown
{
    public static (string Title, string Markdown) Convert(string html, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (string.IsNullOrEmpty(html))
        {
            return (string.Empty, string.Empty);
        }
        return new HtmlMarkdownConverter(html, baseUrl).Run();
    }
}
