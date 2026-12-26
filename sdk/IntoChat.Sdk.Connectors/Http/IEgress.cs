namespace IntoChat.Sdk.Connectors.Http;

public interface IEgress
{
    HttpClient Client(string name);
}
