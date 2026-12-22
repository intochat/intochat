namespace DigitalBrain.Capabilities.Http;

public interface IEgress
{
    HttpClient Client(string name);
}
