namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// AI module port notifying the local GPU priority scheduler whenever the owner enters or leaves
/// a live Ino voice session (<c>GET /ai/talk</c> or <c>ICallSession</c>) so external NVIDIA PAIR / Mesh GPU jobs
/// are immediately preempted and auto-resumed upon session close or 30s lease expiry.
/// </summary>
public interface IOwnerVoicePreemptionHook
{
    IDisposable BeginSession(string sessionId);

    void RenewSession(string sessionId);
}
