namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// The owner acts the brain's existing owner checks guard, by name: what Caller.IsOwnerAct is asked, and what a declared
// [OwnerDelegate(Acts = ...)] may list. Identity names them; the predicate itself is the framework's.
public static class OwnerActs
{
    // Creating, revoking and listing a brain's shares, and adding or removing friends (PersonActs.Require).
    public const string Share = "files.share";

    // Raising, overwriting or clearing the security posture's interrupt: Stop Ino and Resume (PostureInterruptByOwner).
    public const string PostureInterrupt = "ai.posture-interrupt";
}
