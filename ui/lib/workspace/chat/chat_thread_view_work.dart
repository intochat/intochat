part of 'chat_thread_view.dart';

extension _ChatThreadViewWork on _ChatThreadViewState {
  void _resetWorkProgress() {
    _workActive = false;
    _workId = null;
    _workProgress = null;
    _workTitle = null;
    _workDone = 0;
    _workTotal = 0;
    _cancellingWork = false;
  }

  bool _matchesActiveThread(String convKey, String? activeId) =>
      activeId != null &&
      convKey.isNotEmpty &&
      (convKey == activeId || convKey == 'conversations/$activeId');

  String _normalizePhase(dynamic raw) {
    if (raw is String) return raw.toLowerCase();
    if (raw is int) {
      const names = [
        'queued',
        'running',
        'blocked',
        'paused',
        'completed',
        'failed',
        'cancelled',
      ];
      if (raw >= 0 && raw < names.length) return names[raw];
    }
    return '';
  }

  void _applyWorkSnapshot(Map<String, dynamic> event) {
    final map = event['orchestration'] is Map
        ? Map<String, dynamic>.from(event['orchestration'] as Map)
        : event;
    final phase = _normalizePhase(map['phase']);
    final done = (map['doneSteps'] as num?)?.toInt() ?? 0;
    final total = (map['totalSteps'] as num?)?.toInt() ?? 0;
    final title = map['title'] as String?;
    final blockedQuestion = map['blockedQuestion'] as String?;
    if (phase == 'running' || phase == 'blocked') {
      _workActive = true;
      _workId = map['id'] as String?;
      _workDone = done;
      _workTotal = total;
      _workProgress = phase == 'running'
          ? (total > 0 && done > 0 ? (done / total).clamp(0.0, 1.0) : null)
          : (total > 0 ? (done / total).clamp(0.0, 1.0) : 0.0);
      _workTitle = phase == 'blocked'
          ? (blockedQuestion != null && blockedQuestion.isNotEmpty
                ? 'Blocked: $blockedQuestion'
                : (title != null ? 'Blocked: $title' : 'Blocked'))
          : title;
    } else {
      _resetWorkProgress();
    }
  }

  Future<void> _cancelActiveWork() async {
    final session = widget.session;
    final workId = _workId;
    if (session == null ||
        workId == null ||
        workId.isEmpty ||
        _cancellingWork) {
      return;
    }
    _updateState(() => _cancellingWork = true);
    try {
      await session.callNeuron('ai.orchestrator', workId, 'Steer', [
        {'action': 'Cancel', 'input': 'Stopped by user'},
      ]);
      if (mounted) _updateState(_resetWorkProgress);
    } catch (_) {
      if (mounted) _updateState(() => _cancellingWork = false);
    }
  }

  Future<void> _hydrateActiveWork() async {
    final session = widget.session;
    final expectedThreadId = widget.controller.activeThreadId;
    if (session == null || expectedThreadId == null) {
      if (mounted && _workActive) _updateState(_resetWorkProgress);
      return;
    }
    try {
      final res = await session.callNeuron(
        'ai.orchestrator',
        'index',
        'Active',
        const [false],
      );
      if (!mounted || widget.controller.activeThreadId != expectedThreadId) {
        return;
      }
      final runs = res?['value'];
      if (runs is List) {
        for (var i = runs.length - 1; i >= 0; i--) {
          final item = runs[i];
          if (item is! Map) continue;
          final map = Map<String, dynamic>.from(item);
          final phase = _normalizePhase(map['phase']);
          if (_matchesActiveThread(
                map['conversationKey'] as String? ?? '',
                expectedThreadId,
              ) &&
              (phase == 'running' || phase == 'blocked')) {
            _updateState(() => _applyWorkSnapshot(map));
            return;
          }
        }
      }
      if (_workActive) _updateState(_resetWorkProgress);
    } catch (_) {}
  }

  void _subscribeWorkProgress() {
    unawaited(_workProgressSub?.cancel());
    _workProgressSub = null;
    final session = widget.session;
    if (session == null) {
      _resetWorkProgress();
      return;
    }
    unawaited(_hydrateActiveWork());
    _workProgressSub = session
        .watchSignal('ai.orchestrator', 'index', 'orchestration.changed')
        .listen((event) {
          if (!mounted) return;
          final map = event['orchestration'] is Map
              ? Map<String, dynamic>.from(event['orchestration'] as Map)
              : event;
          final activeId = widget.controller.activeThreadId;
          final convKey = map['conversationKey'] as String? ?? '';
          if (activeId != null &&
              convKey.isNotEmpty &&
              !_matchesActiveThread(convKey, activeId)) {
            return;
          }
          _updateState(() => _applyWorkSnapshot(map));
        });
  }

  void _syncScrollTracking({bool initial = false}) {
    final ctrl = widget.controller;
    _lastThreadId = ctrl.activeThreadId;
    _lastEntryCount = ctrl.visibleEntries.length;
    _lastStreamingLength = ctrl.streamingBuffer.length;
    _lastRunBusy = ctrl.isRunBusy;
    if (initial && _lastEntryCount > 0) {
      _scrollToBottom(animated: false, force: true);
    }
  }

  void _onControllerChanged() {
    if (!mounted) return;
    final ctrl = widget.controller;
    final threadSwitched = ctrl.activeThreadId != _lastThreadId;
    final entriesGrew = ctrl.visibleEntries.length > _lastEntryCount;
    final busyStarted = ctrl.isRunBusy && !_lastRunBusy;
    final streamingGrew = ctrl.streamingBuffer.length > _lastStreamingLength;
    _lastThreadId = ctrl.activeThreadId;
    _lastEntryCount = ctrl.visibleEntries.length;
    _lastStreamingLength = ctrl.streamingBuffer.length;
    _lastRunBusy = ctrl.isRunBusy;
    if (threadSwitched) {
      _chattingAboutPrompt = false;
      _slashSelectedIndex = 0;
      _slashDismissedDraft = null;
      unawaited(_hydrateActiveWork());
      if (_lastEntryCount > 0) _scrollToBottom(animated: false, force: true);
    } else if (entriesGrew || busyStarted) {
      _scrollToBottom(animated: true);
    } else if (streamingGrew) {
      _scrollToBottom(animated: false);
    }
  }

  void _scrollToBottom({bool animated = true, bool force = false}) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_scrollCtrl.hasClients) return;
      final pos = _scrollCtrl.position;
      if (!force && (pos.maxScrollExtent - pos.pixels) > 160) return;
      final duration = UiMotion.effectiveDuration(
        context,
        const Duration(milliseconds: 180),
      );
      if (animated && duration != Duration.zero) {
        unawaited(
          _scrollCtrl.animateTo(
            pos.maxScrollExtent,
            duration: duration,
            curve: Curves.easeOutCubic,
          ),
        );
      } else {
        _scrollCtrl.jumpTo(pos.maxScrollExtent);
      }
    });
  }
}
