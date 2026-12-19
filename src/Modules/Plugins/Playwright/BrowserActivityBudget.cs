namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed class BrowserActivityBudget
{
    private int _requests;
    private long _bytes;
    public bool TryRequest() => Interlocked.Increment(ref _requests) <= 2000;
    public bool TryReceive(int count) => Interlocked.Add(ref _bytes, count) <= 128 * 1024 * 1024;
}
