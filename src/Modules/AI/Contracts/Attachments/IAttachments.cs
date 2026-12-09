using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Attachments;

/// <summary>
/// Brain-owned chat attachments as a capability for behavior scripts. Attachments are addressed only by id.
/// </summary>
[NeuronAlias("ai.attachments"), DefaultNeuronType("ai.attachments"), DefaultNeuronKey(DefaultKey)]
public interface IAttachments
{
    const string DefaultKey = "default";
    const int MaxRows = 5000;

    /// <summary>
    /// Runs one read-only SELECT (positional parameters <c>@p0</c>..<c>@pN</c>) against a brain-owned SQLite attachment.
    /// Cells are returned as text (<see langword="null"/> for SQL NULL).
    /// </summary>
    [ReadOnlyCall]
    Task<string?[][]> QuerySqlite(string attachmentId, string sql, string?[] parameters, int maxRows);
}
