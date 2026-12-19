// This is a generated file - do not edit.
//
// Generated from the workspace Contracts by DartWorkspaceRpcFacts (IntoChat.OS.Architecture.Tests.Unit).

typedef NeuronCaller = Future<Map<String, dynamic>?> Function(
  String contract,
  String key,
  String method,
  List<Object?> arguments,
);

/// Typed RPC senders for `chat.workspace` at key `default`.
final class ChatWorkspaceRpc {
  const ChatWorkspaceRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'chat.workspace';
  static const String key = 'default';

  Future<Map<String, dynamic>?> getShelf({bool includeArchived = false}) =>
      callNeuron(contract, key, 'GetShelf', [includeArchived]);

  Future<Map<String, dynamic>?> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) => callNeuron(contract, key, 'GetThread', [threadId, sinceRevision]);

  Future<Map<String, dynamic>?> getPresence(String threadId) =>
      callNeuron(contract, key, 'GetPresence', [threadId]);

  Future<Map<String, dynamic>?> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Object>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) => callNeuron(contract, key, 'SendMessage', [
    threadId,
    text,
    model,
    attachments,
    clientMessageId,
    replyToEntryId,
  ]);

  Future<Map<String, dynamic>?> editMessage(
    String threadId,
    String entryId,
    String text,
  ) => callNeuron(contract, key, 'EditMessage', [threadId, entryId, text]);

  Future<Map<String, dynamic>?> deleteMessage(
    String threadId,
    String entryId,
  ) => callNeuron(contract, key, 'DeleteMessage', [threadId, entryId]);

  Future<Map<String, dynamic>?> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => callNeuron(contract, key, 'ReactMessage', [
    threadId,
    entryId,
    emoji,
    remove,
  ]);

  Future<Map<String, dynamic>?> stopRun(String threadId) =>
      callNeuron(contract, key, 'StopRun', [threadId]);

  Future<Map<String, dynamic>?> regenerateReply(
    String threadId,
    String replyEntryId,
  ) => callNeuron(contract, key, 'RegenerateReply', [threadId, replyEntryId]);

  Future<Map<String, dynamic>?> createInoSession({
    String? title,
    String? model,
  }) => callNeuron(contract, key, 'CreateInoSession', [title, model]);

  Future<Map<String, dynamic>?> createDm(String friendAccount) =>
      callNeuron(contract, key, 'CreateDm', [friendAccount]);

  Future<Map<String, dynamic>?> createRoom(
    String title,
    List<String> friendAccounts, {
    bool includeAssistant = true,
  }) => callNeuron(contract, key, 'CreateRoom', [
    title,
    friendAccounts,
    includeAssistant,
  ]);

  Future<Map<String, dynamic>?> addMembers(
    String threadId,
    List<String> accounts,
  ) => callNeuron(contract, key, 'AddMembers', [threadId, accounts]);

  Future<Map<String, dynamic>?> removeMember(String threadId, String account) =>
      callNeuron(contract, key, 'RemoveMember', [threadId, account]);

  Future<Map<String, dynamic>?> openThread(String threadId) =>
      callNeuron(contract, key, 'OpenThread', [threadId]);

  Future<Map<String, dynamic>?> renameThread(String threadId, String title) =>
      callNeuron(contract, key, 'RenameThread', [threadId, title]);

  Future<Map<String, dynamic>?> archiveThread(String threadId) =>
      callNeuron(contract, key, 'ArchiveThread', [threadId]);

  Future<Map<String, dynamic>?> restoreThread(String threadId) =>
      callNeuron(contract, key, 'RestoreThread', [threadId]);

  Future<Map<String, dynamic>?> clearTodaySessions() =>
      callNeuron(contract, key, 'ClearTodaySessions', []);

  Future<Map<String, dynamic>?> setFavourite(String threadId, bool favourite) =>
      callNeuron(contract, key, 'SetFavourite', [threadId, favourite]);

  Future<Map<String, dynamic>?> setPinned(String threadId, bool pinned) =>
      callNeuron(contract, key, 'SetPinned', [threadId, pinned]);

  Future<Map<String, dynamic>?> setFolder(String threadId, String? folder) =>
      callNeuron(contract, key, 'SetFolder', [threadId, folder]);

  Future<Map<String, dynamic>?> markRead(String threadId, int revision) =>
      callNeuron(contract, key, 'MarkRead', [threadId, revision]);

  Future<Map<String, dynamic>?> leaveThread(String threadId) =>
      callNeuron(contract, key, 'LeaveThread', [threadId]);

  Future<Map<String, dynamic>?> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) =>
      callNeuron(contract, key, 'SelectModel', [threadId, model, makeDefault]);

  Future<Map<String, dynamic>?> setTyping(String threadId, bool isTyping) =>
      callNeuron(contract, key, 'SetTyping', [threadId, isTyping]);

  Future<Map<String, dynamic>?> heartbeatPresence(String threadId) =>
      callNeuron(contract, key, 'HeartbeatPresence', [threadId]);
}

/// Typed RPC senders for `friends` at key `friends`.
final class FriendsRpc {
  const FriendsRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'friends';
  static const String key = 'friends';

  Future<Map<String, dynamic>?> mint() => callNeuron(contract, key, 'Mint', []);

  Future<Map<String, dynamic>?> mintShortCode() =>
      callNeuron(contract, key, 'MintShortCode', []);

  Future<Map<String, dynamic>?> redeem(String code) =>
      callNeuron(contract, key, 'Redeem', [code]);

  Future<Map<String, dynamic>?> revoke(String code) =>
      callNeuron(contract, key, 'Revoke', [code]);

  Future<Map<String, dynamic>?> unfriend(String friend) =>
      callNeuron(contract, key, 'Unfriend', [friend]);

  Future<Map<String, dynamic>?> list() => callNeuron(contract, key, 'List', []);

  Future<Map<String, dynamic>?> isFriend(String account) =>
      callNeuron(contract, key, 'IsFriend', [account]);

  Future<Map<String, dynamic>?> accountOf(String brain) =>
      callNeuron(contract, key, 'AccountOf', [brain]);

  Future<Map<String, dynamic>?> accepted(
    String codeHash,
    String name, {
    Object? publicKeys,
    String? relayHint,
    String? avatarUrl,
  }) => callNeuron(contract, key, 'Accepted', [
    codeHash,
    name,
    publicKeys,
    relayHint,
    avatarUrl,
  ]);

  Future<Map<String, dynamic>?> unfriended() =>
      callNeuron(contract, key, 'Unfriended', []);

  Future<Map<String, dynamic>?> publicKeys() =>
      callNeuron(contract, key, 'PublicKeys', []);

  Future<Map<String, dynamic>?> getDirectory() =>
      callNeuron(contract, key, 'GetDirectory', []);

  Future<Map<String, dynamic>?> lookupHandle(String targetHandle) =>
      callNeuron(contract, key, 'LookupHandle', [targetHandle]);

  Future<Map<String, dynamic>?> searchHandles(String prefix, {int take = 10}) =>
      callNeuron(contract, key, 'SearchHandles', [prefix, take]);

  Future<Map<String, dynamic>?> sendFriendRequest(
    String targetHandle, {
    String? note,
  }) => callNeuron(contract, key, 'SendFriendRequest', [targetHandle, note]);

  Future<Map<String, dynamic>?> acceptFriendRequest(String requestId) =>
      callNeuron(contract, key, 'AcceptFriendRequest', [requestId]);

  Future<Map<String, dynamic>?> linkDirectThread(
    String friend,
    String thread,
  ) => callNeuron(contract, key, 'LinkDirectThread', [friend, thread]);

  Future<Map<String, dynamic>?> declineFriendRequest(String requestId) =>
      callNeuron(contract, key, 'DeclineFriendRequest', [requestId]);

  Future<Map<String, dynamic>?> cancelFriendRequest(String requestId) =>
      callNeuron(contract, key, 'CancelFriendRequest', [requestId]);

  Future<Map<String, dynamic>?> incomingRequests() =>
      callNeuron(contract, key, 'IncomingRequests', []);

  Future<Map<String, dynamic>?> outgoingRequests() =>
      callNeuron(contract, key, 'OutgoingRequests', []);

  Future<Map<String, dynamic>?> receiveFriendRequest(Object request) =>
      callNeuron(contract, key, 'ReceiveFriendRequest', [request]);

  Future<Map<String, dynamic>?> friendRequestAccepted(
    String requestId,
    Object accepter,
  ) =>
      callNeuron(contract, key, 'FriendRequestAccepted', [requestId, accepter]);

  Future<Map<String, dynamic>?> friendRequestDeclined(String requestId) =>
      callNeuron(contract, key, 'FriendRequestDeclined', [requestId]);
}

/// Typed RPC senders for `os.profile` at key `profile`.
final class ProfileRpc {
  const ProfileRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'os.profile';
  static const String key = 'profile';

  Future<Map<String, dynamic>?> read() => callNeuron(contract, key, 'Read', []);

  Future<Map<String, dynamic>?> setBio(
    String handle,
    String bio,
    List<String> pinnedApps,
  ) => callNeuron(contract, key, 'SetBio', [handle, bio, pinnedApps]);

  Future<Map<String, dynamic>?> updateProfile(
    String handle,
    String displayName,
    String bio,
    List<String> pinnedApps, {
    String avatarUrl = '',
  }) => callNeuron(contract, key, 'UpdateProfile', [
    handle,
    displayName,
    bio,
    pinnedApps,
    avatarUrl,
  ]);

  Future<Map<String, dynamic>?> publishPost(
    String id,
    String content, {
    Object? audience,
  }) => callNeuron(contract, key, 'PublishPost', [id, content, audience]);

  Future<Map<String, dynamic>?> publishAppPost(Object post) =>
      callNeuron(contract, key, 'PublishAppPost', [post]);

  Future<Map<String, dynamic>?> forkPost(
    String postId,
    String newPostId, {
    String? remixTitle,
  }) => callNeuron(contract, key, 'ForkPost', [postId, newPostId, remixTitle]);
}

/// Typed RPC senders for `files.browser` at key `default`.
final class FilesBrowserRpc {
  const FilesBrowserRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'files.browser';
  static const String key = 'default';

  Future<Map<String, dynamic>?> listStorages() =>
      callNeuron(contract, key, 'ListStorages', []);

  Future<Map<String, dynamic>?> browse(
    String connection, {
    String? folderId,
    String? cursor,
    int pageSize = 100,
  }) => callNeuron(contract, key, 'Browse', [
    connection,
    folderId,
    cursor,
    pageSize,
  ]);

  Future<Map<String, dynamic>?> search(
    String query, {
    String? connection,
    String? withinFolderId,
    bool everywhere = false,
  }) => callNeuron(contract, key, 'Search', [
    query,
    connection,
    withinFolderId,
    everywhere,
  ]);

  Future<Map<String, dynamic>?> preview(String connection, String itemId) =>
      callNeuron(contract, key, 'Preview', [connection, itemId]);

  Future<Map<String, dynamic>?> listOperations() =>
      callNeuron(contract, key, 'ListOperations', []);

  Future<Map<String, dynamic>?> createFolder(
    String connection,
    String parentFolderId,
    String name,
  ) => callNeuron(contract, key, 'CreateFolder', [
    connection,
    parentFolderId,
    name,
  ]);

  Future<Map<String, dynamic>?> writeTextFile(
    String connection,
    String parentFolderId,
    String name,
    String content, {
    int conflict = 0,
  }) => callNeuron(contract, key, 'WriteTextFile', [
    connection,
    parentFolderId,
    name,
    content,
    conflict,
  ]);

  Future<Map<String, dynamic>?> rename(
    String connection,
    String itemId,
    String newName,
  ) => callNeuron(contract, key, 'Rename', [connection, itemId, newName]);

  Future<Map<String, dynamic>?> transfer(
    String sourceConnection,
    String sourceItemId,
    String destConnection,
    String destFolderId,
    bool isMove, {
    int conflict = 0,
  }) => callNeuron(contract, key, 'Transfer', [
    sourceConnection,
    sourceItemId,
    destConnection,
    destFolderId,
    isMove,
    conflict,
  ]);

  Future<Map<String, dynamic>?> trash(String connection, String itemId) =>
      callNeuron(contract, key, 'Trash', [connection, itemId]);

  Future<Map<String, dynamic>?> cancelOperation(String operationId) =>
      callNeuron(contract, key, 'CancelOperation', [operationId]);
}

/// Typed RPC senders for `social.posts` at key `default`.
final class PostsRpc {
  const PostsRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'social.posts';
  static const String key = 'default';

  Future<Map<String, dynamic>?> publish(Object draft) =>
      callNeuron(contract, key, 'Publish', [draft]);

  Future<Map<String, dynamic>?> since({int cursor = 0}) =>
      callNeuron(contract, key, 'Since', [cursor]);

  Future<Map<String, dynamic>?> react(String postId, String reaction) =>
      callNeuron(contract, key, 'React', [postId, reaction]);

  Future<Map<String, dynamic>?> comment(String postId, String text) =>
      callNeuron(contract, key, 'Comment', [postId, text]);
}

/// Typed RPC senders for `codebase.session` at key `default`.
final class CodebaseSessionRpc {
  const CodebaseSessionRpc(this.callNeuron);

  final NeuronCaller callNeuron;

  static const String contract = 'codebase.session';
  static const String key = 'default';

  Future<Map<String, dynamic>?> open(
    String repository, {
    String? solutionPath,
  }) => callNeuron(contract, key, 'Open', [repository, solutionPath]);

  Future<Map<String, dynamic>?> state() =>
      callNeuron(contract, key, 'State', []);

  Future<Map<String, dynamic>?> select(
    String kind, {
    String? path,
    int? line,
    int? column,
    String? symbolId,
    String? symbol,
    String? detail,
  }) => callNeuron(contract, key, 'Select', [
    kind,
    path,
    line,
    column,
    symbolId,
    symbol,
    detail,
  ]);

  Future<Map<String, dynamic>?> expand(String path, bool isExpanded) =>
      callNeuron(contract, key, 'Expand', [path, isExpanded]);

  Future<Map<String, dynamic>?> search(String query, {int limit = 25}) =>
      callNeuron(contract, key, 'Search', [query, limit]);

  Future<Map<String, dynamic>?> refreshTasks() =>
      callNeuron(contract, key, 'RefreshTasks', []);

  Future<Map<String, dynamic>?> readLines({int? aroundLine, int radius = 20}) =>
      callNeuron(contract, key, 'ReadLines', [aroundLine, radius]);

  Future<Map<String, dynamic>?> cancelTask(String workId, {String? reason}) =>
      callNeuron(contract, key, 'CancelTask', [workId, reason]);

  Future<Map<String, dynamic>?> completeTask(String workId) =>
      callNeuron(contract, key, 'CompleteTask', [workId]);

  Future<Map<String, dynamic>?> requestTrash({String? path}) =>
      callNeuron(contract, key, 'RequestTrash', [path]);

  Future<Map<String, dynamic>?> attachGiReceipt(Object receipt) =>
      callNeuron(contract, key, 'AttachGiReceipt', [receipt]);

  Future<Map<String, dynamic>?> recordTurnOutcome(
    String domain,
    String contextText,
    String action,
    double outcomeScore, {
    String? turnId,
  }) => callNeuron(contract, key, 'RecordTurnOutcome', [
    domain,
    contextText,
    action,
    outcomeScore,
    turnId,
  ]);

  Future<Map<String, dynamic>?> verifyBuildOracle({
    String? targetProjectOrSolution,
    String? turnId,
  }) => callNeuron(contract, key, 'VerifyBuildOracle', [
    targetProjectOrSolution,
    turnId,
  ]);

  Future<Map<String, dynamic>?> buildAtlas({String? focusPath}) =>
      callNeuron(contract, key, 'BuildAtlas', [focusPath]);
}
