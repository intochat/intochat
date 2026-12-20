part of 'chat_workspace_controller.dart';

extension ChatWorkspaceControllerMessaging on ChatWorkspaceController {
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
    final baselineAssistant = ChatWorkspaceController._countAssistantEntries(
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
        ChatWorkspaceController._countAssistantEntries(
          _activeThread?.entries ?? const [],
        ),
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
}
