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

  static const String shelfNeuronType = 'chat.shelf';
  static const String neuronContract = shelfNeuronType;
  static const String neuronKey = 'default';
  static const String shelfChangedSignal = 'chat.shelf.changed';
  static const String threadNeuronType = 'conversation';
  static const String conversationContract = threadNeuronType;
  static const String conversationChangedSignal = 'conversation.changed';
  static const String conversationTextDeltaSignal = 'conversation.text-delta';
  static const String conversationTypingSignal = 'conversation.typing';

  static String conversationKey(String threadId) {
    final clean = threadId.trim();
    if (clean.contains('/conversation/conversations/')) return clean;
    return clean.startsWith('conversations/') ? clean : 'conversations/$clean';
  }

  final BrainSessionController session;

  Map<String, dynamic> _extractField(
    Map<String, dynamic>? raw,
    String fieldName,
  ) {
    if (raw == null) return const {};
    final unwrapped = unwrapJsonPayload(raw);
    final inner = pickJson(unwrapped, fieldName);
    return inner is Map ? Map<String, dynamic>.from(inner) : unwrapped;
  }

  Future<void> _manageThread(
    String threadId,
    String action, {
    String? value,
    bool flag = false,
    int revision = 0,
  }) => session
      .askSignal('chat.thread.manage', {
        'threadId': threadId.trim(),
        'action': action,
        'value': ?value,
        'flag': flag,
        'revision': revision,
      }, 'chat.ack')
      .then((_) {});

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async {
    final raw = await session.askSignal('chat.shelf.read', {
      'includeArchived': includeArchived,
    }, 'chat.shelf.snapshot');
    return raw == null
        ? const ChatShelfDto()
        : ChatShelfDto.fromJson(_extractField(raw, 'shelf'));
  }

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    final clean = threadId.trim();
    final raw = await session.askSignal('chat.thread.read', {
      'threadId': clean,
      'sinceRevision': sinceRevision,
    }, 'chat.thread.snapshot');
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
      _extractField(raw, 'page'),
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
  }) => session
      .askSignal('chat.message.send', {
        'threadId': threadId.trim(),
        'text': text,
        'model': ?model,
        'attachments': ?attachments,
        'clientMessageId': ?clientMessageId,
        'replyToEntryId': ?replyToEntryId,
      }, 'chat.message.sent')
      .then((_) {});

  @override
  Future<void> stopRun(String threadId) => session
      .askSignal('chat.turn.stop', {'threadId': threadId.trim()}, 'chat.ack')
      .then((_) {});

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) => session
      .askSignal('chat.reply.regenerate', {
        'threadId': threadId.trim(),
        'replyEntryId': replyEntryId.trim(),
      }, 'chat.message.sent')
      .then((_) {});

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async {
    final raw = await session.askSignal('chat.thread.create-session', {
      'title': ?title,
      'model': ?model,
    }, 'chat.thread.summary');
    return ChatShelfThreadDto.fromJson(_extractField(raw, 'thread'));
  }

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async {
    final raw = await session.askSignal('chat.thread.create-dm', {
      'friendAccount': peerAccountOrHandle.trim(),
    }, 'chat.thread.summary');
    return ChatShelfThreadDto.fromJson(_extractField(raw, 'thread'));
  }

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async {
    final raw = await session.askSignal('chat.thread.create-room', {
      'title': title.trim(),
      'friendAccounts': [for (final a in memberAccounts) a.trim()],
      'includeAssistant': includeIno,
    }, 'chat.thread.summary');
    return ChatShelfThreadDto.fromJson(_extractField(raw, 'thread'));
  }

  @override
  Future<void> addMembers(String threadId, List<String> accounts) => session
      .askSignal('chat.thread.invite', {
        'threadId': threadId.trim(),
        'accounts': [for (final account in accounts) account.trim()],
      }, 'chat.thread.summary')
      .then((_) {});

  @override
  Future<void> removeMember(String threadId, String account) => session
      .askSignal('chat.thread.remove-member', {
        'threadId': threadId.trim(),
        'account': account.trim(),
      }, 'chat.thread.summary')
      .then((_) {});

  @override
  Future<void> openThread(String threadId) => _manageThread(threadId, 'Open');

  @override
  Future<void> renameThread(String threadId, String title) =>
      _manageThread(threadId, 'Rename', value: title.trim());

  @override
  Future<void> archiveThread(String threadId) =>
      _manageThread(threadId, 'Archive');

  @override
  Future<void> restoreThread(String threadId) =>
      _manageThread(threadId, 'Restore');

  @override
  Future<int> clearTodaySessions() async {
    final raw = await session.askSignal('chat.thread.manage', {
      'threadId': 'main',
      'action': 'ClearToday',
    }, 'chat.ack');
    if (raw == null) return 0;
    final unwrapped = unwrapJsonPayload(raw);
    final count = pickJson(unwrapped, 'count');
    return count is num ? count.toInt() : unwrapJsonInt(raw);
  }

  @override
  Future<void> setFavourite(String threadId, bool favourite) =>
      _manageThread(threadId, 'SetFavourite', flag: favourite);

  @override
  Future<void> setPinned(String threadId, bool pinned) =>
      _manageThread(threadId, 'SetPinned', flag: pinned);

  @override
  Future<void> markRead(String threadId, int revision) =>
      _manageThread(threadId, 'MarkRead', revision: revision);

  @override
  Future<void> leaveThread(String threadId) => _manageThread(threadId, 'Leave');

  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) => _manageThread(
    threadId,
    'SelectModel',
    value: model.trim(),
    flag: makeDefault,
  );

  @override
  Future<void> setTyping(String threadId, bool isTyping) => session
      .sendSignal('chat.presence.typing', {
        'threadId': threadId.trim(),
        'isTyping': isTyping,
      })
      .then((_) {});

  @override
  Future<void> heartbeatPresence(String threadId) => session
      .sendSignal('chat.presence.heartbeat', {'threadId': threadId.trim()})
      .then((_) {});

  @override
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => session
      .askSignal('chat.entry.react', {
        'threadId': threadId.trim(),
        'entryId': entryId.trim(),
        'emoji': emoji.trim(),
        'remove': remove,
      }, 'chat.ack')
      .then((_) {});

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() =>
      session.watchSignal(shelfNeuronType, neuronKey, shelfChangedSignal);

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      session.watchSignal(
        threadNeuronType,
        conversationKey(threadId),
        conversationChangedSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      session.watchSignal(
        threadNeuronType,
        conversationKey(threadId),
        conversationTextDeltaSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) =>
      session.watchSignal(
        threadNeuronType,
        conversationKey(threadId),
        conversationTypingSignal,
      );
}
