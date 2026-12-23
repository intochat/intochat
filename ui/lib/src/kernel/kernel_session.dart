final class KernelSession {
  const KernelSession({
    required this.brainId,
    this.principalId,
    this.accountId,
    this.displayName,
    this.email,
    this.avatarUrl,
    this.isGuest = false,
  });

  const KernelSession.anonymous() : this(brainId: 'default');

  final String brainId;
  final String? principalId;
  final String? accountId;
  final String? displayName;
  final String? email;
  final String? avatarUrl;
  final bool isGuest;

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is KernelSession &&
          other.brainId == brainId &&
          other.principalId == principalId &&
          other.accountId == accountId &&
          other.displayName == displayName &&
          other.email == email &&
          other.avatarUrl == avatarUrl &&
          other.isGuest == isGuest;

  @override
  int get hashCode => Object.hash(
    brainId,
    principalId,
    accountId,
    displayName,
    email,
    avatarUrl,
    isGuest,
  );
}
