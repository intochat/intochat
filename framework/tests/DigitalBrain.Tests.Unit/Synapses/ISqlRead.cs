using System.ComponentModel;

namespace DigitalBrain.Tests.Unit.Synapses;

[Capability("sql-read", 1)]
[Description("read-only SQL")]
public interface ISqlRead
{
    Task<T> Scalar<T>(string sql, object? args, CancellationToken ct);
}

public interface IUnmarked;
