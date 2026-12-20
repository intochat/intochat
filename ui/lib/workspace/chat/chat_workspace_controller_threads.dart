part of 'chat_workspace_controller.dart';

extension ChatWorkspaceControllerThreads on ChatWorkspaceController {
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
            ChatWorkspaceController._countAssistantEntries(page.entries) >
                _assistantBaselineEntries) {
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
}
