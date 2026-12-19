namespace IntoChat.Aspire;

internal sealed record AspireInstance(string? Name)
{
    public static AspireInstance FromEnvironment() => new(Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME"));
}
