import 'dart:async';

import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

abstract interface class ChatRepository {
  Future<List<ChatThreadSummary>> listHistory({bool includeArchived = false});
  Future<ChatThreadSummary> createThread({String title = 'New chat'});
  Future<void> deleteThread(String threadId);
  Future<void> setThreadModel(String threadId, String? modelId);
  Uri? talkWebSocketUri(String threadId);
  Future<ChatThreadPage> readThread(String threadId, {int sinceRevision = 0});
  Future<void> postMessage(
    String threadId,
    String text, {
    String? clientMessageId,
    List<String> attachmentPaths = const [],
  });
  Future<({String text, String? error})> transcribeWavBase64(String wavBase64);
  Future<void> stopActiveTurn(String threadId);
  Future<void> answerCard(
    String threadId,
    String cardId, {
    required bool approved,
  });
  Future<ChatProviderRouterSnapshot> readProviderRouter();
  Future<ChatProviderRouterSnapshot> selectRouterModel(String modelId);
  Stream<NeuronSignal> watchThread(String threadId);
}

final class BrainChatRepository implements ChatRepository {
  BrainChatRepository(this._client);

  static const historyContract = 'chat.history';
  static const historyKey = 'default';
  static const conversationContract = 'chat.conversation';
  static const modelsContract = 'os.ai.models';

  final KernelClient _client;

  Map<String, dynamic> _unwrap(Map<String, dynamic>? raw, String field) {
    if (raw == null) return const {};
    if (raw[field] is Map) {
      return Map<String, dynamic>.from(raw[field] as Map);
    }
    return raw;
  }

  @override
  Future<List<ChatThreadSummary>> listHistory({
    bool includeArchived = false,
  }) async {
    await _client.ensureAuthenticated();
    final raw = await _client.neurons.call(
      _client.brainId,
      historyContract,
      historyKey,
      'ReadHistoryAsync',
      [includeArchived],
    );
    final map = _unwrap(raw, 'shelf');
    final list = map['threads'];
    if (list is! List) return const [];
    return [
      for (final item in list)
        if (item is Map)
          ChatThreadSummary.fromJson(Map<String, dynamic>.from(item)),
    ];
  }

  @override
  Future<ChatThreadSummary> createThread({String title = 'New chat'}) async {
    await _client.ensureAuthenticated();
    final raw = await _client.neurons.call(
      _client.brainId,
      historyContract,
      historyKey,
      'CreateAssistantThreadAsync',
      [title, 'assistant', null],
    );
    return ChatThreadSummary.fromJson(_unwrap(raw, 'thread'));
  }

  @override
  Future<void> deleteThread(String threadId) async {
    await _client.ensureAuthenticated();
    await _client.neurons.call(
      _client.brainId,
      historyContract,
      historyKey,
      'DeleteThreadAsync',
      [threadId],
    );
  }

  @override
  Future<void> setThreadModel(String threadId, String? modelId) async {
    await _client.ensureAuthenticated();
    final trimmed = modelId?.trim();
    final arg = trimmed == null || trimmed.isEmpty || trimmed == 'auto'
        ? null
        : trimmed;
    await _client.neurons.call(
      _client.brainId,
      conversationContract,
      threadId,
      'SetExplicitModelAsync',
      [arg],
    );
  }

  @override
  Uri? talkWebSocketUri(String threadId) {
    final base = _client.baseUri;
    final scheme = base.scheme == 'https' ? 'wss' : 'ws';
    return base.replace(
      scheme: scheme,
      path: '/ai/talk',
      queryParameters: {'conversation': threadId},
    );
  }

  @override
  Future<ChatThreadPage> readThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    await _client.ensureAuthenticated();
    final raw = await _client.neurons.call(
      _client.brainId,
      conversationContract,
      threadId,
      'ReadPageAsync',
      [sinceRevision],
    );
    if (raw == null) {
      return ChatThreadPage(
        threadId: threadId,
        title: 'Assistant',
        messages: const [],
      );
    }
    return ChatThreadPage.fromJson(_unwrap(raw, 'page'));
  }

  @override
  Future<void> postMessage(
    String threadId,
    String text, {
    String? clientMessageId,
    List<String> attachmentPaths = const [],
  }) async {
    await _client.ensureAuthenticated();
    await _client.neurons.call(
      _client.brainId,
      conversationContract,
      threadId,
      'PostUserMessageAsync',
      [
        {
          'text': text,
          'clientMessageId': ?clientMessageId,
          if (attachmentPaths.isNotEmpty) 'attachmentPaths': attachmentPaths,
          'triggerAssistant': true,
        },
      ],
    );
  }

  @override
  Future<({String text, String? error})> transcribeWavBase64(
    String wavBase64,
  ) => _client.transcribeWavBase64(wavBase64);

  @override
  Future<void> stopActiveTurn(String threadId) async {
    await _client.ensureAuthenticated();
    await _client.neurons.call(
      _client.brainId,
      conversationContract,
      threadId,
      'StopActiveTurnAsync',
      const [],
    );
  }

  @override
  Future<void> answerCard(
    String threadId,
    String cardId, {
    required bool approved,
  }) async {
    await _client.ensureAuthenticated();
    await _client.neurons.call(
      _client.brainId,
      conversationContract,
      threadId,
      'AnswerCardAsync',
      [cardId, approved, null],
    );
  }

  @override
  Future<ChatProviderRouterSnapshot> readProviderRouter() async {
    try {
      await _client.ensureAuthenticated();
      final raw = await _client.neurons.call(
        _client.brainId,
        modelsContract,
        'default',
        'ReadRouterAsync',
        const [],
      );
      if (raw == null) return const ChatProviderRouterSnapshot();
      return ChatProviderRouterSnapshot.fromJson(raw);
    } catch (_) {
      return const ChatProviderRouterSnapshot();
    }
  }

  @override
  Future<ChatProviderRouterSnapshot> selectRouterModel(String modelId) async {
    try {
      await _client.ensureAuthenticated();
      final raw = await _client.neurons.call(
        _client.brainId,
        modelsContract,
        'default',
        'SelectRouterModelAsync',
        [modelId],
      );
      if (raw == null) {
        return ChatProviderRouterSnapshot(selectedModelId: modelId);
      }
      return ChatProviderRouterSnapshot.fromJson(raw);
    } catch (_) {
      return ChatProviderRouterSnapshot(selectedModelId: modelId);
    }
  }

  @override
  Stream<NeuronSignal> watchThread(String threadId) =>
      _client.neurons.watch(_client.brainId, [
        WatchSourceSpec(conversationContract, threadId, const [
          'chat.turn.streamed',
          'chat.conversation.changed',
          'ui.window.open-requested',
        ]),
      ]);
}
