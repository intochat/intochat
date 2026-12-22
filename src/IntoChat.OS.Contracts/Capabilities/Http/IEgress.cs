namespace IntoChat.OS.Capabilities.Http;

public interface IEgress
{
    HttpClient Client(string name);
}
