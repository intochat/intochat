using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Capabilities.Compute;

public interface IExternalCallContextAccessor
{
    string RequireTraceId();
}

[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface for single-attempt HTTP transports.")]
public interface ISingleAttemptHttpTransport;
