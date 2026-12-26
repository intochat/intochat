using IntoChat.Software.Calls.Contracts;
namespace IntoChat.Software.Calls.Application;

internal static class CallShares
{
    public static CallShareDto[] For(CallRecordDto record, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(record);

        return
        [
            .. record.Participants
                .Where(static p => p.IsRegistered)
                .Where(static p => !string.Equals(p.Role, CallRecordParticipantDto.RoleGuest, StringComparison.Ordinal))
                .Where(p => !string.Equals(p.BrainId, record.HostBrain, StringComparison.Ordinal))
                .Select(p => new CallShareDto(
                    ShareId: Guid.NewGuid().ToString("N"),
                    CallId: record.CallId,
                    HostBrain: record.HostBrain,
                    ToBrain: p.BrainId,
                    ToAccount: p.Account ?? p.BrainId,
                    CreatedAt: clock.GetUtcNow())),
        ];
    }
}
