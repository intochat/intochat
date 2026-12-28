import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:uuid/uuid.dart';

import 'package:intochat_os_flutter_shell/runtime/commands/command.dart';
import 'package:intochat_os_flutter_shell/runtime/commands/result.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_repository.dart';

final class ChatViewModel extends ChangeNotifier {
  ChatViewModel(this._repository) {
    loadHistory = Command0<void>(_loadHistory);
    sendMessage = Command1<void, String>(_sendMessage);
    createNewChat = Command0<void>(_createNewChat);
  }

  final ChatRepository _repository;
  final Uuid _uuid = const Uuid();

  late final Command0<void> loadHistory;
  late final Command1<void, String> sendMessage;
  late final Command0<void> createNewChat;

  List<ChatThreadSummary> _threads = const [];
  String _activeThreadId = 'main';
  ChatThreadPage? _page;
  String _streamText = '';
  String _streamThinking = '';
  List<ChatToolCallItem> _streamTools = const [];
  ChatTaskProgress? _streamProgress;
  ChatProviderRouterSnapshot _router = const ChatProviderRouterSnapshot();
  bool _streaming = false;
  bool _dictating = false;
  String? _errorMessage;
  List<String> _pendingAttachments = const [];
  void Function(String target)? onWindowOpenRequested;
  StreamSubscription<NeuronSignal>? _watchSub;
  Timer? _pollTimer;
  Timer? _watchReconnectTimer;
  DateTime? _awaitingReplyUntil;
  int _messageCountBeforeSend = 0;
  bool _refreshInFlight = false;
  bool _disposed = false;

  List<ChatThreadSummary> get threads => _threads;
  String get activeThreadId => _activeThreadId;
  ChatThreadPage? get page => _page;
  List<ChatMessageItem> get messages => _page?.messages ?? const [];
  String get streamText => _streamText;
  String get streamThinking => _streamThinking;
  List<ChatToolCallItem> get streamTools => _streamTools;
  ChatTaskProgress? get activeProgress =>
      _streamProgress ?? _page?.activeProgress;
  ChatProviderRouterSnapshot get router => _router;
  String get selectedModelId => _router.selectedModelId;
  bool get isStreaming => _streaming || _page?.activeRunId != null;
  bool get isDictating => _dictating;
  List<String> get pendingAttachments => _pendingAttachments;
  String? get errorMessage => _errorMessage;
  Uri? get talkWebSocketUri => _repository.talkWebSocketUri(_activeThreadId);

  String get activeModelLabel {
    final id = selectedModelId.trim();
    if (id.isEmpty ||
        id.toLowerCase() == 'auto' ||
        id.toLowerCase() == 'intochat/auto') {
      return 'IntoChat Auto';
    }
    for (final p in _router.providers) {
      for (final m in p.models) {
        if (m.modelId.toLowerCase() == id.toLowerCase()) {
          return m.displayName;
        }
      }
    }
    return id;
  }

  String get activeProviderBrandAsset {
    final id = selectedModelId.trim().toLowerCase();
    if (id.isEmpty || id == 'auto' || id.startsWith('intochat/')) {
      return 'assets/icons/svg/intochat.svg';
    }
    for (final p in _router.providers) {
      for (final m in p.models) {
        if (m.modelId.toLowerCase() == id) {
          return p.brandAsset;
        }
      }
    }
    return 'assets/icons/svg/intochat.svg';
  }

  ChatCardItem? get pendingApprovalCard {
    for (final msg in messages.reversed) {
      for (final card in msg.cards) {
        if (card.kind.toLowerCase() == 'approval' &&
            card.status.toLowerCase() == 'pending') {
          return card;
        }
      }
    }
    return null;
  }

  void clearError() {
    if (_errorMessage == null) return;
    _errorMessage = null;
    notifyListeners();
  }

  void addAttachments(List<String> paths) {
    if (paths.isEmpty) return;
    final next = <String>[..._pendingAttachments];
    for (final p in paths) {
      final clean = p.trim();
      if (clean.isNotEmpty && !next.contains(clean)) {
        next.add(clean);
      }
    }
    _pendingAttachments = next;
    notifyListeners();
  }

  void removeAttachment(String path) {
    _pendingAttachments = [
      for (final p in _pendingAttachments)
        if (p != path) p,
    ];
    notifyListeners();
  }

  void setDictating(bool value) {
    if (_dictating == value) return;
    _dictating = value;
    notifyListeners();
  }

  Future<({String text, String? error})> transcribeWavBase64(
    String wavBase64,
  ) => _repository.transcribeWavBase64(wavBase64);

  void _ensurePollTimer() {
    _pollTimer ??= Timer.periodic(
      const Duration(milliseconds: 450),
      (_) => unawaited(_refreshActivePage()),
    );
  }

  void _stopPollTimer() {
    _pollTimer?.cancel();
    _pollTimer = null;
  }

  Future<Result<void>> _loadHistory() async {
    try {
      _router = await _repository.readProviderRouter();
      _threads = await _repository.listHistory();
      if (_threads.isNotEmpty) {
        _activeThreadId = _threads.first.id;
      }
      await selectThread(_activeThreadId);
      return const Result.ok(null);
    } catch (error, st) {
      return Result.err(error, st);
    }
  }

  Future<void> selectThread(String threadId) async {
    _activeThreadId = threadId;
    _streamText = '';
    _streamThinking = '';
    _streamTools = const [];
    _streaming = false;
    _awaitingReplyUntil = null;
    _errorMessage = null;
    _stopPollTimer();
    _watchReconnectTimer?.cancel();
    _watchReconnectTimer = null;
    notifyListeners();
    try {
      _page = await _repository.readThread(threadId);
      _streamText = _page?.activeStreamBuffer ?? '';
      _streamThinking = _page?.activeThinkingBuffer ?? '';
      _streamTools = _page?.activeToolCalls ?? const [];
      _streaming = _page?.activeRunId != null;
      if (_streaming) _ensurePollTimer();
      _subscribe(threadId);
    } catch (error) {
      _errorMessage = error.toString();
    }
    notifyListeners();
  }

  void _subscribe(String threadId) {
    _watchReconnectTimer?.cancel();
    _watchReconnectTimer = null;
    unawaited(_watchSub?.cancel());
    _watchSub = _repository
        .watchThread(threadId)
        .listen(
          _onSignal,
          onError: (_) => _scheduleWatchReconnect(threadId),
        );
  }

  void _scheduleWatchReconnect(String threadId) {
    if (_disposed || _activeThreadId != threadId) return;
    if (_streaming) _ensurePollTimer();
    _watchReconnectTimer?.cancel();
    _watchReconnectTimer = Timer(const Duration(seconds: 2), () {
      if (_disposed || _activeThreadId != threadId) return;
      _subscribe(threadId);
    });
  }

  void _onSignal(NeuronSignal signal) {
    if (signal.type == 'chat.turn.streamed') {
      _awaitingReplyUntil = null;
      final ev = signal.payload['event'] is Map
          ? Map<String, dynamic>.from(signal.payload['event'] as Map)
          : signal.payload;
      final kind = (ev['kind'] ?? '').toString().toLowerCase();
      final text = (ev['text'] ?? '').toString();
      _streaming = true;
      if (kind.contains('thinking') && text.isNotEmpty) {
        _streamThinking += text;
      } else if (kind.contains('text') && text.isNotEmpty) {
        _streamText += text;
      } else if (kind.contains('progress') && ev['progress'] is Map) {
        _streamProgress = ChatTaskProgress.fromJson(
          Map<String, dynamic>.from(ev['progress'] as Map),
        );
      } else if (kind.contains('tool')) {
        final callId = (ev['callId'] ?? ev['toolName'] ?? 'tool').toString();
        final toolName = (ev['toolName'] ?? 'tool').toString();
        final status = kind.contains('completed') ? 'completed' : 'running';
        final next = [
          for (final t in _streamTools)
            if (t.callId != callId) t,
          ChatToolCallItem(
            callId: callId,
            toolName: toolName,
            status: status,
            outputPreview: text.isNotEmpty ? text : null,
          ),
        ];
        _streamTools = next;
      }
      notifyListeners();
    } else if (signal.type == 'chat.conversation.changed') {
      unawaited(_refreshActivePage());
    } else if (signal.type == 'ui.window.open-requested') {
      final appId = (signal.payload['appId'] ?? '').toString().trim();
      final docPath = (signal.payload['documentPath'] ?? '').toString().trim();
      if (appId.isNotEmpty) {
        final target = docPath.isNotEmpty
            ? '$appId?doc=${Uri.encodeComponent(docPath)}'
            : appId;
        onWindowOpenRequested?.call(target);
      }
    }
  }

  Future<void> _refreshActivePage() async {
    if (_refreshInFlight) return;
    _refreshInFlight = true;
    try {
      final latest = await _repository.readThread(_activeThreadId);
      _page = latest;
      if (latest.activeRunId != null) {
        _awaitingReplyUntil = null;
        _streaming = true;
        final buf = latest.activeStreamBuffer ?? '';
        if (buf.length > _streamText.length) _streamText = buf;
        final think = latest.activeThinkingBuffer ?? '';
        if (think.length > _streamThinking.length) _streamThinking = think;
        if (latest.activeToolCalls.isNotEmpty) {
          _streamTools = latest.activeToolCalls;
        }
        _ensurePollTimer();
      } else {
        final replyArrived =
            latest.messages.length > _messageCountBeforeSend &&
            latest.messages.isNotEmpty &&
            !latest.messages.last.isUser;
        final stillAwaitingStart =
            !replyArrived &&
            _awaitingReplyUntil != null &&
            DateTime.now().isBefore(_awaitingReplyUntil!);
        if (stillAwaitingStart) {
          _streaming = true;
          _ensurePollTimer();
        } else {
          _awaitingReplyUntil = null;
          _streaming = false;
          _streamText = '';
          _streamThinking = '';
          _streamTools = const [];
          _stopPollTimer();
        }
        try {
          _threads = await _repository.listHistory();
        } catch (_) {}
      }
      notifyListeners();
    } catch (_) {
    } finally {
      _refreshInFlight = false;
    }
  }

  Future<Result<void>> _sendMessage(String rawText) async {
    final text = rawText.trim();
    if (text.isEmpty && _pendingAttachments.isEmpty) return const Result.ok(null);
    final attachments = List<String>.from(_pendingAttachments);
    _pendingAttachments = const [];
    final promptText = text.isNotEmpty
        ? text
        : 'Please inspect the attached file(s).';
    final clientId = _uuid.v4();
    _messageCountBeforeSend = messages.length;
    _awaitingReplyUntil = DateTime.now().add(const Duration(seconds: 15));
    final optimistic = ChatMessageItem(
      entryId: 'local-$clientId',
      role: 'user',
      authorName: 'You',
      text: promptText,
    );
    _page = ChatThreadPage(
      threadId: _activeThreadId,
      title: _page?.title ?? 'Chat',
      messages: [...messages, optimistic],
      revision: (_page?.revision ?? 0) + 1,
    );
    _errorMessage = null;
    _streaming = true;
    _ensurePollTimer();
    notifyListeners();
    try {
      await _repository.postMessage(
        _activeThreadId,
        promptText,
        clientMessageId: clientId,
        attachmentPaths: attachments,
      );
      await _refreshActivePage();
      return const Result.ok(null);
    } catch (error, st) {
      _awaitingReplyUntil = null;
      _streaming = false;
      _stopPollTimer();
      _errorMessage = error.toString();
      notifyListeners();
      return Result.err(error, st);
    }
  }

  Future<Result<void>> _createNewChat() async {
    try {
      if (messages.isEmpty &&
          _activeThreadId.isNotEmpty &&
          _threads.any((t) => t.id == _activeThreadId)) {
        _errorMessage = null;
        notifyListeners();
        return const Result.ok(null);
      }
      final created = await _repository.createThread();
      _threads = [created, ..._threads.where((t) => t.id != created.id)];
      await selectThread(created.id);
      return const Result.ok(null);
    } catch (error, st) {
      _errorMessage = error.toString();
      notifyListeners();
      return Result.err(error, st);
    }
  }

  Future<void> deleteThread(String threadId) async {
    try {
      await _repository.deleteThread(threadId);
      _threads = _threads.where((t) => t.id != threadId).toList();
      if (_activeThreadId == threadId) {
        if (_threads.isNotEmpty) {
          await selectThread(_threads.first.id);
        } else {
          _activeThreadId = 'main';
          _page = const ChatThreadPage(
            threadId: 'main',
            title: 'IntoChat',
            messages: [],
          );
          notifyListeners();
        }
      } else {
        notifyListeners();
      }
    } catch (error) {
      _errorMessage = error.toString();
      notifyListeners();
    }
  }

  Future<void> selectModel(String modelId) async {
    _router = await _repository.selectRouterModel(modelId);
    try {
      await _repository.setThreadModel(_activeThreadId, modelId);
    } catch (_) {}
    notifyListeners();
  }

  Future<void> answerApproval(String cardId, bool approved) async {
    try {
      await _repository.answerCard(_activeThreadId, cardId, approved: approved);
      await _refreshActivePage();
    } catch (error) {
      _errorMessage = error.toString();
      notifyListeners();
    }
  }

  Future<void> stopTurn() async {
    _awaitingReplyUntil = null;
    _streaming = false;
    _stopPollTimer();
    notifyListeners();
    try {
      await _repository.stopActiveTurn(_activeThreadId);
    } catch (_) {}
  }

  @override
  void dispose() {
    _disposed = true;
    _awaitingReplyUntil = null;
    _stopPollTimer();
    _watchReconnectTimer?.cancel();
    _watchReconnectTimer = null;
    unawaited(_watchSub?.cancel());
    loadHistory.dispose();
    sendMessage.dispose();
    createNewChat.dispose();
    super.dispose();
  }
}
