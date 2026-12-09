import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../src/core/friendly_error_formatter.dart';
import '../friends/friends_client.dart';
import '../friends/friends_controller.dart';
import 'chat_workspace_client.dart';

/// Primary view surface inside the unified [ChatWorkspaceWindow].
enum ChatWorkspaceMode { thread, people, history }

/// Native Flutter state controller for the unified Chat & Friends workspace.
///
/// Coordinates:
/// - Shelf projection (`GetShelf` + `chat.shelf.changed` live refresh)
/// - Active thread timeline (`GetThread` + `conversation.changed` / `text-delta` / `typing`)
/// - Optimistic message submission & streaming delta buffer
/// - Per-thread vs default model switching
/// - Debounced typing indicator & presence heartbeat
/// - Integrated [FriendsController] for in-place `People & Friends`
/// - [FriendlyErrorFormatter]-sanitized error banners
class ChatWorkspaceController extends ChangeNotifier {
  ChatWorkspaceController({
    required this.client,
    FriendsController? friendsController,
    FriendsClient? friendsClient,
    ChatWorkspaceMode initialMode = ChatWorkspaceMode.thread,
    String? initialThreadId,
    this.enablePresenceHeartbeat = true,
  }) : _mode = initialMode,
       _activeThreadId = initialThreadId,
       _ownsFriendsController = friendsController == null,
       friends =
           friendsController ??
           FriendsController(client: friendsClient ?? _NoopFriendsClient()) {
    friends.addListener(_onFriendsChanged);
  }

  final ChatWorkspaceClient client;
  final FriendsController friends;
  final bool _ownsFriendsController;
  final bool enablePresenceHeartbeat;

  ChatShelfDto _shelf = const ChatShelfDto();
  ChatWorkspaceMode _mode;
  String? _activeThreadId;
  ChatThreadPageDto? _activeThread;
  String _searchQuery = '';
  bool _sidebarVisible = true;
  bool _loadingShelf = false;
  bool _loadingThread = false;
  bool _sending = false;
  bool _disposed = false;

  String _streamingBuffer = '';
  String? _streamingEntryId;
  bool _awaitingAssistantTurn = false;
  int _assistantBaselineEntries = 0;
  Timer? _assistantTurnSafetyTimer;
  Timer? _assistantTurnPollTimer;
  List<String> _liveTypingNames = const [];
  final Map<String, Timer> _typingAccountTimers = {};
  final Map<String, String> _typingAccountLabels = {};
  final List<ChatEntryDto> _optimisticEntries = [];
  FriendlyError? _error;

  StreamSubscription<Map<String, dynamic>>? _shelfSub;
  StreamSubscription<Map<String, dynamic>>? _threadChangedSub;
  StreamSubscription<Map<String, dynamic>>? _textDeltaSub;
  StreamSubscription<Map<String, dynamic>>? _typingSub;
  Timer? _typingDebounce;
  Timer? _presenceHeartbeat;
  bool _typingActive = false;
  int _optimisticSeq = 0;

  ChatShelfDto get shelf => _shelf;
  ChatWorkspaceMode get mode => _mode;
  String? get activeThreadId => _activeThreadId;
  ChatThreadPageDto? get activeThread => _activeThread;
  String get searchQuery => _searchQuery;
  bool get sidebarVisible => _sidebarVisible;
  bool get loadingShelf => _loadingShelf;
  bool get loadingThread => _loadingThread;
  bool get sending => _sending;
  String get streamingBuffer => _streamingBuffer;

  FriendlyError? get error => _error;

  /// Combined list of server entries plus any pending optimistic entries not yet echoed.
  List<ChatEntryDto> get visibleEntries {
    final server = _activeThread?.entries ?? const <ChatEntryDto>[];
    if (_optimisticEntries.isEmpty) return server;
    final serverClientIds = {
      for (final e in server)
        if (e.clientMessageId != null && e.clientMessageId!.isNotEmpty)
          e.clientMessageId!,
    };
    return [
      ...server,
      for (final opt in _optimisticEntries)
        if (opt.clientMessageId == null ||
            !serverClientIds.contains(opt.clientMessageId))
          opt,
    ];
  }

  List<String> get typingNames {
    if (_typingAccountLabels.isNotEmpty) {
      return _typingAccountLabels.values.toList(growable: false);
    }
    if (_liveTypingNames.isNotEmpty) return _liveTypingNames;
    return _activeThread?.presence?.typingNames ?? const [];
  }

  bool get isRunBusy =>
      _awaitingAssistantTurn ||
      (_activeThread?.hasActiveRun ?? false) ||
      (_activeThread?.runStatus.isBusy ?? false) ||
      streamingBuffer.isNotEmpty;

  static int _countAssistantEntries(List<ChatEntryDto> entries) {
    var count = 0;
    for (final e in entries) {
      if (e.isIno) count++;
    }
    return count;
  }

  bool _expectsAssistantReplyForText(String text) {
    final thread = _activeThread?.thread;
    if (thread == null || thread.kind == ChatThreadKind.ino) return true;
    if (thread.kind == ChatThreadKind.room && thread.includeIno) {
      final lower = text.toLowerCase();
      return lower.contains('@ino');
    }
    return false;
  }

  void _armAwaitingAssistantTurn(int baselineAssistantCount) {
    _awaitingAssistantTurn = true;
    _assistantBaselineEntries = baselineAssistantCount;
    _assistantTurnSafetyTimer?.cancel();
    _assistantTurnPollTimer?.cancel();
    // Lightweight fallback poll every 1.2s while awaiting/running so replies
    // always appear promptly even if a proxy buffers HTTP/1.1 gRPC-Web chunks.
    _assistantTurnPollTimer = Timer.periodic(
      const Duration(milliseconds: 1200),
      (_) {
        if (_disposed) return;
        if (!isRunBusy) {
          _assistantTurnPollTimer?.cancel();
          _assistantTurnPollTimer = null;
          return;
        }
        unawaited(refreshActiveThread(silent: true));
      },
    );
    _assistantTurnSafetyTimer = Timer(const Duration(seconds: 45), () {
      if (_disposed || !_awaitingAssistantTurn) return;
      _clearAwaitingAssistantTurn();
      unawaited(refreshActiveThread(silent: true));
    });
  }

  void _clearAwaitingAssistantTurn() {
    _awaitingAssistantTurn = false;
    _assistantTurnSafetyTimer?.cancel();
    _assistantTurnSafetyTimer = null;
    if (!(_activeThread?.hasActiveRun ?? false) &&
        !(_activeThread?.runStatus.isBusy ?? false) &&
        _streamingBuffer.isEmpty) {
      _assistantTurnPollTimer?.cancel();
      _assistantTurnPollTimer = null;
    }
  }

  /// Available models for the active thread (falls back to shelf models).
  List<ModelChoice> get availableModels {
    final threadModels = _activeThread?.models ?? const <ModelChoice>[];
    return threadModels.isNotEmpty ? threadModels : _shelf.models;
  }

  ModelChoice? _findModelChoice(String? id) {
    final clean = id?.trim();
    if (clean == null || clean.isEmpty) return null;
    for (final m in availableModels) {
      if (m.id == clean) return m;
    }
    return null;
  }

  String? get activeModelId =>
      _activeThread?.activeModel ?? _shelf.defaultModel;

  String? get activeModelLabel =>
      _activeThread?.activeModelLabel ??
      _findModelChoice(activeModelId)?.label ??
      _shelf.defaultModelLabel;

  String? get activeProviderIcon =>
      _activeThread?.activeProviderIcon ??
      _findModelChoice(activeModelId)?.icon ??
      _shelf.defaultProviderIcon;

  bool get activeModelHasWarning {
    if (_activeThread != null && !_activeThread!.activeModelAvailable) {
      return true;
    }
    if (_activeThread == null && !_shelf.defaultModelAvailable) {
      return true;
    }
    final choice = _findModelChoice(activeModelId);
    if (choice != null) return !choice.available;
    return false;
  }

  int get pendingFriendRequestsCount => friends.pendingIncomingCount > 0
      ? friends.pendingIncomingCount
      : _shelf.pendingFriendRequestCount;

  int get connectedFriendsCount => friends.friends.length;

  void _onFriendsChanged() {
    _notify();
  }

  void setSidebarVisible(bool visible) {
    if (_sidebarVisible == visible) return;
    _sidebarVisible = visible;
    _notify();
  }

  void toggleSidebar() => setSidebarVisible(!_sidebarVisible);

  void setSearchQuery(String query) {
    if (_searchQuery == query) return;
    _searchQuery = query;
    _notify();
  }

  void setError(Object rawError, {String? action}) {
    _error = FriendlyErrorFormatter.format(
      rawError,
      action: action ?? 'complete this action',
    );
    _notify();
  }

  void dismissError() {
    if (_error == null) return;
    _error = null;
    _notify();
  }

  void openPeople({FriendsTab? tab}) {
    _mode = ChatWorkspaceMode.people;
    if (tab != null) {
      friends.setTab(tab);
    }
    _notify();
    if (!friends.initialized) {
      unawaited(friends.initialize());
    }
  }

  Future<void> openHistory() async {
    _mode = ChatWorkspaceMode.history;
    _notify();
    await refreshShelf(includeArchived: true, silent: true);
  }

  /// Loads shelf, friends directory, and initial thread, and attaches signal watches.
  Future<void> initialize() async {
    if (_disposed) return;
    _shelfSub ??= client.watchShelfChanges().listen((payload) {
      unawaited(
        refreshShelf(
          includeArchived: _mode == ChatWorkspaceMode.history,
          silent: true,
        ),
      );
      final activeId = _activeThreadId;
      if (activeId != null && activeId.isNotEmpty) {
        final changedThreadId = (payload['threadId'] ?? payload['ThreadId'])
            ?.toString();
        final isCrossBrainGuest = !(_activeThread?.thread.isHost ?? true);
        if (changedThreadId == activeId || isCrossBrainGuest) {
          unawaited(refreshActiveThread(silent: true));
        }
      }
    }, onError: (Object _) {});
    unawaited(friends.initialize());
    await refreshShelf(includeArchived: _mode == ChatWorkspaceMode.history);
    if (_disposed) return;

    if (_mode == ChatWorkspaceMode.thread) {
      final target =
          _activeThreadId ??
          _shelf.activeThreadId ??
          _shelf.mainInoThread?.threadId ??
          (_shelf.threads.isNotEmpty ? _shelf.threads.first.threadId : null);
      if (target != null && target.isNotEmpty) {
        await selectThread(target);
      }
    }
  }

  Future<void> refreshShelf({
    bool includeArchived = false,
    bool silent = false,
  }) async {
    if (_disposed) return;
    if (!silent) {
      _loadingShelf = true;
      _error = null;
      _notify();
    }
    try {
      final next = await client.getShelf(includeArchived: includeArchived);
      if (_disposed) return;
      _shelf = next;
    } catch (e) {
      if (_disposed) return;
      _error = FriendlyErrorFormatter.format(e, action: 'load your chats');
    } finally {
      if (!_disposed) {
        _loadingShelf = false;
        _notify();
      }
    }
  }

  Future<void> selectThread(String threadId) async {
    final cleanId = threadId.trim();
    if (cleanId.isEmpty || _disposed) return;
    final switching = _activeThreadId != cleanId;
    _mode = ChatWorkspaceMode.thread;
    _activeThreadId = cleanId;
    if (switching) {
      _streamingBuffer = '';
      _streamingEntryId = null;
      _clearAwaitingAssistantTurn();
      _assistantTurnPollTimer?.cancel();
      _assistantTurnPollTimer = null;
      _liveTypingNames = const [];
      _clearTypingAccounts();
      _optimisticEntries.clear();
      _error = null;
    }
    _loadingThread = true;
    _notify();

    _attachThreadSubscriptions(cleanId);

    try {
      unawaited(client.openThread(cleanId).catchError((Object _) {}));
      final page = await client.getThread(cleanId);
      if (_disposed || _activeThreadId != cleanId) return;
      _activeThread = page;
      _streamingBuffer = '';
      _streamingEntryId = null;
      _optimisticEntries.clear();
      if (page.thread.unreadCount > 0) {
        unawaited(
          client.markRead(cleanId, page.revision).catchError((Object _) {}),
        );
      }
    } catch (e) {
      if (_disposed || _activeThreadId != cleanId) return;
      _error = FriendlyErrorFormatter.format(
        e,
        action: 'open this conversation',
      );
    } finally {
      if (!_disposed) {
        _loadingThread = false;
        _notify();
      }
    }
  }

  Future<void> refreshActiveThread({bool silent = true}) async {
    final id = _activeThreadId;
    if (id == null || id.isEmpty || _disposed) return;
    if (!silent) {
      _loadingThread = true;
      _notify();
    }
    try {
      final page = await client.getThread(id);
      if (_disposed || _activeThreadId != id) return;
      _activeThread = page;
      if (_awaitingAssistantTurn) {
        if (page.hasActiveRun ||
            page.runStatus.isBusy ||
            page.runStatus == ChatRunStatus.failed ||
            _countAssistantEntries(page.entries) > _assistantBaselineEntries) {
          _awaitingAssistantTurn = false;
          _assistantTurnSafetyTimer?.cancel();
          _assistantTurnSafetyTimer = null;
        }
      }
      if (!page.hasActiveRun &&
          !page.runStatus.isBusy &&
          !_awaitingAssistantTurn) {
        _streamingBuffer = '';
        _streamingEntryId = null;
        _assistantTurnPollTimer?.cancel();
        _assistantTurnPollTimer = null;
      } else if (_streamingEntryId != null &&
          page.entries.any((e) => e.id == _streamingEntryId)) {
        _streamingBuffer = '';
        _streamingEntryId = null;
      }
      _reconcileOptimistic(page.entries);
    } catch (e) {
      if (_disposed) return;
      if (!silent) {
        _error = FriendlyErrorFormatter.format(
          e,
          action: 'refresh this conversation',
        );
      }
    } finally {
      if (!_disposed) {
        _loadingThread = false;
        _notify();
      }
    }
  }

  void _reconcileOptimistic(List<ChatEntryDto> serverEntries) {
    if (_optimisticEntries.isEmpty) return;
    final echoed = {
      for (final e in serverEntries)
        if (e.clientMessageId != null) e.clientMessageId!,
    };
    _optimisticEntries.removeWhere(
      (opt) =>
          opt.clientMessageId != null && echoed.contains(opt.clientMessageId),
    );
  }

  Future<void> sendMessage(
    String rawText, {
    List<ChatAttachmentDto> attachments = const [],
    String? replyToEntryId,
  }) async {
    final text = rawText.trim();
    final threadId = _activeThreadId;
    if ((text.isEmpty && attachments.isEmpty) ||
        threadId == null ||
        threadId.isEmpty ||
        _disposed) {
      return;
    }

    _error = null;
    _sending = true;
    final expectsIno = _expectsAssistantReplyForText(text);
    final baselineAssistant = _countAssistantEntries(
      _activeThread?.entries ?? const [],
    );
    if (expectsIno) {
      _armAwaitingAssistantTurn(baselineAssistant);
    }
    final clientMsgId =
        'client-${DateTime.now().microsecondsSinceEpoch}-${++_optimisticSeq}';
    final optimistic = ChatEntryDto(
      id: clientMsgId,
      kind: ChatEntryKind.message,
      role: 'user',
      text: text,
      senderName: _shelf.ownDisplayName.isNotEmpty
          ? _shelf.ownDisplayName
          : 'You',
      isSelf: true,
      createdAt: DateTime.now().toUtc(),
      attachments: attachments,
      clientMessageId: clientMsgId,
      optimistic: true,
    );
    _optimisticEntries.add(optimistic);
    _notify();

    _clearTypingNow(threadId);

    try {
      await client.sendMessage(
        threadId,
        text,
        model: activeModelId,
        attachments: attachments.isEmpty
            ? null
            : [for (final a in attachments) a.toJson()],
        clientMessageId: clientMsgId,
        replyToEntryId: replyToEntryId,
      );
      if (_disposed) return;
      await refreshActiveThread(silent: true);
      await refreshShelf(silent: true);
    } catch (e) {
      if (_disposed) return;
      _clearAwaitingAssistantTurn();
      _optimisticEntries.removeWhere((o) => o.clientMessageId == clientMsgId);
      _error = FriendlyErrorFormatter.format(e, action: 'send your message');
    } finally {
      if (!_disposed) {
        _sending = false;
        _notify();
      }
    }
  }

  Future<void> stopRun() async {
    final id = _activeThreadId;
    if (id == null || id.isEmpty) return;
    try {
      _clearAwaitingAssistantTurn();
      _assistantTurnPollTimer?.cancel();
      _assistantTurnPollTimer = null;
      await client.stopRun(id);
      _streamingBuffer = '';
      _streamingEntryId = null;
      await refreshActiveThread(silent: true);
    } catch (e) {
      setError(e, action: 'stop the reply');
    }
  }

  Future<void> regenerateReply({String? entryId}) async {
    final id = _activeThreadId;
    if (id == null || id.isEmpty) return;
    var targetEntryId = entryId?.trim() ?? '';
    if (targetEntryId.isEmpty) {
      final entries = _activeThread?.entries ?? const <ChatEntryDto>[];
      for (var i = entries.length - 1; i >= 0; i--) {
        if (entries[i].isIno && entries[i].id.isNotEmpty) {
          targetEntryId = entries[i].id;
          break;
        }
      }
    }
    if (targetEntryId.isEmpty) return;
    try {
      _armAwaitingAssistantTurn(
        _countAssistantEntries(_activeThread?.entries ?? const []),
      );
      _notify();
      await client.regenerateReply(id, targetEntryId);
      await refreshActiveThread(silent: true);
    } catch (e) {
      _clearAwaitingAssistantTurn();
      setError(e, action: 'retry the reply');
    }
  }

  Future<void> selectModel(String modelId, {bool makeDefault = false}) async {
    final threadId =
        _activeThreadId ?? _shelf.mainInoThread?.threadId ?? 'main';
    try {
      await client.selectModel(threadId, modelId, makeDefault: makeDefault);
      if (_disposed) return;
      ModelChoice? matched;
      for (final m in availableModels) {
        if (m.id == modelId) {
          matched = m;
          break;
        }
      }
      if (_activeThread != null) {
        _activeThread = _activeThread!.copyWith(
          activeModel: modelId,
          activeModelLabel: matched?.label ?? modelId,
          activeProviderIcon: matched?.icon,
          activeModelAvailable: matched?.available ?? true,
        );
      }
      _notify();
      await refreshShelf(silent: true);
    } catch (e) {
      setError(e, action: 'switch the model');
    }
  }

  Future<ChatShelfThreadDto?> createNewInoChat({String? title}) async {
    try {
      final created = await client.createInoSession(
        title: title,
        model: activeModelId,
      );
      if (_disposed) return null;
      await refreshShelf(silent: true);
      if (created.threadId.isNotEmpty) {
        await selectThread(created.threadId);
      }
      return created;
    } catch (e) {
      setError(e, action: 'start a new chat');
      return null;
    }
  }

  Future<ChatShelfThreadDto?> openOrCreateDm(FriendEntryDto friend) async {
    final existing = friend.directThreadId;
    if (existing != null && existing.isNotEmpty) {
      await selectThread(existing);
      return _activeThread?.thread;
    }
    try {
      final target = friend.account.isNotEmpty ? friend.account : friend.handle;
      final created = await client.createDm(target);
      if (_disposed) return null;
      await refreshShelf(silent: true);
      if (created.threadId.isNotEmpty) {
        await selectThread(created.threadId);
      }
      return created;
    } catch (e) {
      setError(e, action: 'open a direct message');
      return null;
    }
  }

  Future<ChatShelfThreadDto?> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async {
    try {
      final created = await client.createRoom(
        title,
        memberAccounts: memberAccounts,
        includeIno: includeIno,
      );
      if (_disposed) return null;
      await refreshShelf(silent: true);
      if (created.threadId.isNotEmpty) {
        await selectThread(created.threadId);
      }
      return created;
    } catch (e) {
      setError(e, action: 'create the encrypted room');
      return null;
    }
  }

  Future<void> renameThread(String threadId, String newTitle) async {
    try {
      await client.renameThread(threadId, newTitle);
      await refreshShelf(silent: true);
      if (_activeThreadId == threadId) {
        await refreshActiveThread(silent: true);
      }
    } catch (e) {
      setError(e, action: 'rename the chat');
    }
  }

  Future<void> addMembers(String threadId, List<String> accounts) async {
    if (accounts.isEmpty) return;
    try {
      await client.addMembers(threadId, accounts);
      await refreshShelf(silent: true);
      if (_activeThreadId == threadId) {
        await refreshActiveThread(silent: true);
      }
    } catch (e) {
      setError(e, action: 'add people to the room');
    }
  }

  Future<void> removeMember(String threadId, String account) async {
    try {
      await client.removeMember(threadId, account);
      await refreshShelf(silent: true);
      if (_activeThreadId == threadId) {
        await refreshActiveThread(silent: true);
      }
    } catch (e) {
      setError(e, action: 'remove that person from the room');
    }
  }

  Future<void> togglePin(ChatShelfThreadDto thread) async {
    try {
      await client.setPinned(thread.threadId, !thread.pinned);
      await refreshShelf(silent: true);
      if (_activeThreadId == thread.threadId) {
        await refreshActiveThread(silent: true);
      }
    } catch (e) {
      setError(e, action: 'update pin status');
    }
  }

  Future<void> toggleFavourite(ChatShelfThreadDto thread) async {
    try {
      await client.setFavourite(thread.threadId, !thread.favourite);
      await refreshShelf(silent: true);
    } catch (e) {
      setError(e, action: 'update favourite');
    }
  }

  Future<void> archiveThread(String threadId) async {
    try {
      await client.archiveThread(threadId);
      await refreshShelf(
        includeArchived: _mode == ChatWorkspaceMode.history,
        silent: true,
      );
      if (_activeThreadId == threadId) {
        final fallback = _shelf.mainInoThread?.threadId;
        if (fallback != null && fallback != threadId) {
          await selectThread(fallback);
        }
      }
    } catch (e) {
      setError(e, action: 'move chat to history');
    }
  }

  Future<void> restoreThread(String threadId) async {
    try {
      await client.restoreThread(threadId);
      await refreshShelf(includeArchived: true, silent: true);
      await selectThread(threadId);
    } catch (e) {
      setError(e, action: 'restore chat');
    }
  }

  Future<void> clearTodaySessions() async {
    try {
      await client.clearTodaySessions();
      await refreshShelf(silent: true);
      final mainId = _shelf.mainInoThread?.threadId;
      if (mainId != null &&
          !_shelf.threads.any(
            (t) => !t.archived && t.threadId == _activeThreadId,
          )) {
        await selectThread(mainId);
      }
    } catch (e) {
      setError(e, action: 'clear today\'s chats');
    }
  }

  Future<void> leaveThread(String threadId) async {
    try {
      await client.leaveThread(threadId);
      await refreshShelf(silent: true);
      if (_activeThreadId == threadId) {
        final fallback = _shelf.mainInoThread?.threadId;
        if (fallback != null) await selectThread(fallback);
      }
    } catch (e) {
      setError(e, action: 'leave the room');
    }
  }

  /// Debounced typing signal emitter for the active composer.
  void notifyComposerChanged(String text) {
    final id = _activeThreadId;
    if (id == null || id.isEmpty || _disposed) return;
    final hasText = text.trim().isNotEmpty;
    if (hasText && !_typingActive) {
      _typingActive = true;
      unawaited(client.setTyping(id, true).catchError((Object _) {}));
    }
    _typingDebounce?.cancel();
    if (!hasText) {
      _clearTypingNow(id);
      return;
    }
    _typingDebounce = Timer(const Duration(seconds: 3), () {
      _clearTypingNow(id);
    });
  }

  void _clearTypingNow(String threadId) {
    _typingDebounce?.cancel();
    _typingDebounce = null;
    if (!_typingActive) return;
    _typingActive = false;
    unawaited(client.setTyping(threadId, false).catchError((Object _) {}));
  }

  void _attachThreadSubscriptions(String threadId) {
    unawaited(_threadChangedSub?.cancel());
    unawaited(_textDeltaSub?.cancel());
    unawaited(_typingSub?.cancel());
    _presenceHeartbeat?.cancel();

    _threadChangedSub = client
        .watchConversationChanged(threadId)
        .listen(
          (_) => unawaited(refreshActiveThread(silent: true)),
          onError: (Object _) {},
        );
    _textDeltaSub = client.watchTextDelta(threadId).listen((payload) {
      if (_disposed || _activeThreadId != threadId) return;
      final done = payload['done'] == true || payload['final'] == true;
      if (done) {
        _awaitingAssistantTurn = false;
        _assistantTurnSafetyTimer?.cancel();
        _assistantTurnSafetyTimer = null;
        _streamingBuffer = '';
        _streamingEntryId = null;
        unawaited(refreshActiveThread(silent: true));
      } else {
        final entryId = (payload['entry'] ?? payload['Entry'])?.toString();
        final delta =
            (payload['delta'] ??
                    payload['Delta'] ??
                    payload['text'] ??
                    payload['chunk'] ??
                    '')
                .toString();
        if (delta.isEmpty) return;

        _awaitingAssistantTurn = false;
        _assistantTurnSafetyTimer?.cancel();
        _assistantTurnSafetyTimer = null;

        if (entryId != null &&
            entryId.isNotEmpty &&
            _streamingEntryId != null &&
            _streamingEntryId != entryId) {
          _streamingBuffer = '';
        }
        if (entryId != null && entryId.isNotEmpty) {
          _streamingEntryId = entryId;
        }

        final rawAt = payload['at'] ?? payload['At'];
        if (rawAt is num) {
          final at = rawAt.toInt();
          if (at == _streamingBuffer.length) {
            _streamingBuffer += delta;
          } else if (at < _streamingBuffer.length) {
            final overlap = _streamingBuffer.length - at;
            if (overlap < delta.length) {
              _streamingBuffer += delta.substring(overlap);
            }
          } else {
            // Offset gap detected — append optimistically and reconcile from server snapshot.
            _streamingBuffer += delta;
            unawaited(refreshActiveThread(silent: true));
          }
        } else {
          _streamingBuffer += delta;
        }
      }
      _notify();
    }, onError: (Object _) {});
    _typingSub = client.watchTyping(threadId).listen((payload) {
      if (_disposed || _activeThreadId != threadId) return;
      // C# single-account event: `{ id, account, isTyping }`
      final rawAccount = payload['account'] ?? payload['Account'];
      if (rawAccount != null && rawAccount.toString().trim().isNotEmpty) {
        final account = rawAccount.toString().trim();
        final isTyping =
            payload['isTyping'] == true || payload['IsTyping'] == true;
        _typingAccountTimers.remove(account)?.cancel();
        if (isTyping) {
          var label = account;
          for (final member
              in _activeThread?.presenceMembers ??
                  const <ChatPresenceMemberDto>[]) {
            if (member.account == account && member.displayName.isNotEmpty) {
              label = member.displayName;
              break;
            }
          }
          _typingAccountLabels[account] = label;
          _typingAccountTimers[account] = Timer(const Duration(seconds: 6), () {
            _typingAccountTimers.remove(account);
            if (_typingAccountLabels.remove(account) != null) {
              _notify();
            }
          });
        } else {
          _typingAccountLabels.remove(account);
        }
        _notify();
        return;
      }

      // Legacy list payload: `{ typingNames: [...] }`
      final rawNames = payload['typingNames'] ?? payload['names'];
      if (rawNames is List) {
        _liveTypingNames = [
          for (final n in rawNames)
            if (n != null && n.toString().trim().isNotEmpty)
              n.toString().trim(),
        ];
        _notify();
      }
    }, onError: (Object _) {});

    if (enablePresenceHeartbeat) {
      unawaited(client.heartbeatPresence(threadId).catchError((Object _) {}));
      _presenceHeartbeat = Timer.periodic(const Duration(seconds: 30), (_) {
        if (_disposed || _activeThreadId != threadId) return;
        unawaited(client.heartbeatPresence(threadId).catchError((Object _) {}));
      });
    }
  }

  void _clearTypingAccounts() {
    for (final timer in _typingAccountTimers.values) {
      timer.cancel();
    }
    _typingAccountTimers.clear();
    _typingAccountLabels.clear();
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _typingDebounce?.cancel();
    _presenceHeartbeat?.cancel();
    _assistantTurnSafetyTimer?.cancel();
    _assistantTurnPollTimer?.cancel();
    _clearTypingAccounts();
    unawaited(_shelfSub?.cancel());
    unawaited(_threadChangedSub?.cancel());
    unawaited(_textDeltaSub?.cancel());
    unawaited(_typingSub?.cancel());
    friends.removeListener(_onFriendsChanged);
    if (_ownsFriendsController) {
      friends.dispose();
    }
    super.dispose();
  }
}

final class _NoopFriendsClient implements FriendsClient {
  @override
  Future<FriendsDirectoryDto> getDirectory() async =>
      const FriendsDirectoryDto();
  @override
  Future<ActiveFriendCodeDto> mintShortCode() async =>
      const ActiveFriendCodeDto(code: '');
  @override
  Future<void> revokeCode(String code) async {}
  @override
  Future<FriendEntryDto> redeemCode(String code) async =>
      const FriendEntryDto(account: '', handle: '', displayName: '');
  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async =>
      FriendHandleLookupDto(handle: handle, found: false);
  @override
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix) async =>
      const [];
  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async => const FriendRequestDto(
    requestId: '',
    fromAccount: '',
    fromBrain: '',
    fromHandle: '',
    fromName: '',
    toAccount: '',
    toBrain: '',
    toHandle: '',
  );
  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async =>
      const FriendEntryDto(account: '', handle: '', displayName: '');
  @override
  Future<void> declineFriendRequest(String requestId) async {}
  @override
  Future<void> cancelFriendRequest(String requestId) async {}
  @override
  Future<void> unfriend(String account) async {}
  @override
  Stream<Map<String, dynamic>> watchChanges() => const Stream.empty();
}
