import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../src/core/friendly_error_formatter.dart';
import '../friends/friends_client.dart';
import '../friends/friends_controller.dart';
import 'chat_workspace_client.dart';

part 'chat_workspace_controller_messaging.dart';
part 'chat_workspace_controller_streaming.dart';
part 'chat_workspace_controller_threads.dart';

enum ChatWorkspaceMode { thread, people, history }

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
  Future<void>? _inFlightShelfRefresh;
  bool _pendingShelfRefresh = false;
  bool _pendingShelfIncludeArchived = false;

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
    if (_inFlightShelfRefresh != null) {
      _pendingShelfRefresh = true;
      _pendingShelfIncludeArchived =
          _pendingShelfIncludeArchived || includeArchived;
      return _inFlightShelfRefresh!;
    }
    final future = _runRefreshShelf(
      includeArchived: includeArchived,
      silent: silent,
    );
    _inFlightShelfRefresh = future;
    try {
      await future;
    } finally {
      _inFlightShelfRefresh = null;
      if (_pendingShelfRefresh && !_disposed) {
        final nextArchived = _pendingShelfIncludeArchived;
        _pendingShelfRefresh = false;
        _pendingShelfIncludeArchived = false;
        unawaited(refreshShelf(includeArchived: nextArchived, silent: true));
      }
    }
  }

  Future<void> _runRefreshShelf({
    required bool includeArchived,
    required bool silent,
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
      if (silent &&
          (_error?.summary.contains("Couldn't load your chats") ?? false)) {
        _error = null;
      }
    } catch (e) {
      if (_disposed) return;
      if (!silent || _shelf.threads.isEmpty) {
        _error = FriendlyErrorFormatter.format(e, action: 'load your chats');
      }
    } finally {
      if (!_disposed) {
        _loadingShelf = false;
        _notify();
      }
    }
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
