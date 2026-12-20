import 'dart:async';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../src/composition/brain_session_controller.dart';
import '../shared/json_map_reader.dart';

part 'chat_workspace_client_call_dto.dart';
part 'chat_workspace_client_entry_dto.dart';
part 'chat_workspace_client_enums.dart';
part 'chat_workspace_client_page_dto.dart';
part 'chat_workspace_client_receipt_embed_dto.dart';
part 'chat_workspace_client_shelf_dto.dart';
part 'chat_workspace_client_shelf_thread_dto.dart';

abstract interface class ChatWorkspaceClient {
  Future<ChatShelfDto> getShelf({bool includeArchived = false});
  Future<ChatThreadPageDto> getThread(String threadId, {int sinceRevision = 0});
  Future<void> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  });
  Future<void> stopRun(String threadId);
  Future<void> regenerateReply(String threadId, String replyEntryId);
  Future<ChatShelfThreadDto> createInoSession({String? title, String? model});
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle);
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  });
  Future<void> addMembers(String threadId, List<String> accounts);
  Future<void> removeMember(String threadId, String account);
  Future<void> openThread(String threadId);
  Future<void> renameThread(String threadId, String title);
  Future<void> archiveThread(String threadId);
  Future<void> restoreThread(String threadId);
  Future<int> clearTodaySessions();
  Future<void> setFavourite(String threadId, bool favourite);
  Future<void> setPinned(String threadId, bool pinned);
  Future<void> markRead(String threadId, int revision);
  Future<void> leaveThread(String threadId);
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  });
  Future<void> setTyping(String threadId, bool isTyping);
  Future<void> heartbeatPresence(String threadId);
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => Future.value();

  Stream<Map<String, dynamic>> watchShelfChanges();
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId);
  Stream<Map<String, dynamic>> watchTextDelta(String threadId);
  Stream<Map<String, dynamic>> watchTyping(String threadId);
}

final class BrainChatWorkspaceClient implements ChatWorkspaceClient {
  BrainChatWorkspaceClient({required this.session});

  static const String neuronContract = ChatWorkspaceRpc.contract;
  static const String neuronKey = ChatWorkspaceRpc.key;
  static const String shelfChangedSignal = 'chat.shelf.changed';

  static const String conversationContract = 'conversation';
  static const String conversationChangedSignal = 'conversation.changed';
  static const String conversationTextDeltaSignal = 'conversation.text-delta';
  static const String conversationTypingSignal = 'conversation.typing';

  static String conversationKey(String threadId) {
    final clean = threadId.trim();
    if (clean.contains('/conversation/conversations/')) {
      return clean;
    }
    return clean.startsWith('conversations/') ? clean : 'conversations/$clean';
  }

  final BrainSessionController session;

  late final ChatWorkspaceRpc _rpc = ChatWorkspaceRpc(session.callNeuron);

  Future<void> _callVoid(Future<Map<String, dynamic>?> call) =>
      call.then((_) {});

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async {
    final raw = await _rpc.getShelf(includeArchived: includeArchived);
    return raw == null
        ? const ChatShelfDto()
        : ChatShelfDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    final clean = threadId.trim();
    final raw = await _rpc.getThread(clean, sinceRevision: sinceRevision);
    if (raw == null) {
      return ChatThreadPageDto(
        thread: ChatShelfThreadDto(
          threadId: clean,
          kind: ChatThreadKind.ino,
          title: clean == 'main' ? 'Ino' : 'Chat',
          isMain: clean == 'main',
        ),
      );
    }
    return ChatThreadPageDto.fromJson(
      unwrapJsonPayload(raw),
      viewerId:
          session.client?.accountId ??
          session.client?.principalId ??
          session.brainId,
    );
  }

  @override
  Future<void> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) => _callVoid(
    _rpc.sendMessage(
      threadId.trim(),
      text,
      model: model,
      attachments: attachments,
      clientMessageId: clientMessageId,
      replyToEntryId: replyToEntryId,
    ),
  );

  @override
  Future<void> stopRun(String threadId) =>
      _callVoid(_rpc.stopRun(threadId.trim()));

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) =>
      _callVoid(_rpc.regenerateReply(threadId.trim(), replyEntryId.trim()));

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async => ChatShelfThreadDto.fromJson(
    unwrapJsonPayload(await _rpc.createInoSession(title: title, model: model)),
  );

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async =>
      ChatShelfThreadDto.fromJson(
        unwrapJsonPayload(await _rpc.createDm(peerAccountOrHandle.trim())),
      );

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async => ChatShelfThreadDto.fromJson(
    unwrapJsonPayload(
      await _rpc.createRoom(
        title.trim(),
        memberAccounts,
        includeAssistant: includeIno,
      ),
    ),
  );

  @override
  Future<void> addMembers(String threadId, List<String> accounts) => _callVoid(
    _rpc.addMembers(threadId.trim(), [
      for (final account in accounts) account.trim(),
    ]),
  );

  @override
  Future<void> removeMember(String threadId, String account) =>
      _callVoid(_rpc.removeMember(threadId.trim(), account.trim()));

  @override
  Future<void> openThread(String threadId) =>
      _callVoid(_rpc.openThread(threadId.trim()));

  @override
  Future<void> renameThread(String threadId, String title) =>
      _callVoid(_rpc.renameThread(threadId.trim(), title.trim()));

  @override
  Future<void> archiveThread(String threadId) =>
      _callVoid(_rpc.archiveThread(threadId.trim()));

  @override
  Future<void> restoreThread(String threadId) =>
      _callVoid(_rpc.restoreThread(threadId.trim()));

  @override
  Future<int> clearTodaySessions() async =>
      unwrapJsonInt(await _rpc.clearTodaySessions());

  @override
  Future<void> setFavourite(String threadId, bool favourite) =>
      _callVoid(_rpc.setFavourite(threadId.trim(), favourite));

  @override
  Future<void> setPinned(String threadId, bool pinned) =>
      _callVoid(_rpc.setPinned(threadId.trim(), pinned));

  @override
  Future<void> markRead(String threadId, int revision) =>
      _callVoid(_rpc.markRead(threadId.trim(), revision));

  @override
  Future<void> leaveThread(String threadId) =>
      _callVoid(_rpc.leaveThread(threadId.trim()));

  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) => _callVoid(
    _rpc.selectModel(threadId.trim(), model.trim(), makeDefault: makeDefault),
  );

  @override
  Future<void> setTyping(String threadId, bool isTyping) =>
      _callVoid(_rpc.setTyping(threadId.trim(), isTyping));

  @override
  Future<void> heartbeatPresence(String threadId) =>
      _callVoid(_rpc.heartbeatPresence(threadId.trim()));

  @override
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => _callVoid(
    _rpc.reactMessage(
      threadId.trim(),
      entryId.trim(),
      emoji.trim(),
      remove: remove,
    ),
  );

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => session.watchSignal(
    ChatWorkspaceRpc.contract,
    ChatWorkspaceRpc.key,
    shelfChangedSignal,
  );

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationChangedSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationTextDeltaSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationTypingSignal,
      );
}
