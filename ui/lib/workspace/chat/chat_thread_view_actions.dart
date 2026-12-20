part of 'chat_thread_view.dart';

extension _ChatThreadViewActions on _ChatThreadViewState {
  void _onDraftChanged() {
    if (_slashDismissedDraft != null &&
        _composerCtrl.text != _slashDismissedDraft) {
      _slashDismissedDraft = null;
    }
    _slashSelectedIndex = 0;
    if (mounted) _updateState(() {});
  }

  void _executeSlashCommand(
    ChatSlashCommandItem item,
    ChatShelfThreadDto? thread,
  ) {
    _composerCtrl.clear();
    _slashDismissedDraft = null;
    switch (item.command) {
      case '/new':
        unawaited(widget.controller.createNewInoChat());
      case '/history':
        unawaited(widget.controller.openHistory());
      case '/friends':
        widget.controller.openPeople();
      case '/call' when thread != null:
        unawaited(
          widget.callCoordinator.startCall(
            context,
            thread: thread,
            video: false,
          ),
        );
      case '/video' when thread != null:
        unawaited(
          widget.callCoordinator.startCall(
            context,
            thread: thread,
            video: true,
          ),
        );
      case '/clear':
        unawaited(widget.controller.clearTodaySessions());
    }
  }

  void _submit() {
    if (!_canSend) return;
    final text = _composerCtrl.text.trim();
    final staged = List<ChatAttachmentDto>.unmodifiable(_stagedAttachments);
    _composerCtrl.clear();
    _updateState(() => _stagedAttachments.clear());
    unawaited(widget.controller.sendMessage(text, attachments: staged));
    _scrollToBottom(animated: true, force: true);
  }

  Future<void> _pickAndUploadAttachment() async {
    final uploader = _uploader;
    if (uploader == null || _uploadingAttachment) return;
    _updateState(() => _uploadingAttachment = true);
    try {
      final result = await OsFilePicker.pickFiles(
        context,
        withData: true,
        allowMultiple: true,
      );
      final files = result?.files;
      if (files == null || files.isEmpty || !mounted) return;
      for (final picked in files) {
        final bytes = await resolvePickedFileBytes(picked);
        if (bytes == null || bytes.isEmpty) continue;
        final uploaded = await uploader(
          bytes,
          picked.name,
          mediaType: mediaTypeForFileName(picked.name),
        );
        if (!mounted) return;
        _updateState(() {
          _stagedAttachments.add(
            ChatAttachmentDto(
              id: uploaded.id,
              kind: uploaded.kind,
              fileName: uploaded.fileName,
              mediaType: uploaded.mediaType,
              sizeBytes: uploaded.sizeBytes,
              url: uploaded.url,
              durationMs: uploaded.durationMs,
              transcript: uploaded.transcript,
            ),
          );
        });
      }
    } catch (e) {
      if (mounted) widget.controller.setError(e, action: 'attach this file');
    } finally {
      if (mounted) _updateState(() => _uploadingAttachment = false);
    }
  }

  void _appendTranscribedDraft(String transcript) {
    final next = appendChatDraftText(_composerCtrl.text, transcript);
    if (next == null) return;
    _composerCtrl.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(offset: next.length),
    );
    widget.controller.notifyComposerChanged(next);
    _composerFocus.requestFocus();
  }

  Future<void> _copyEntry(ChatEntryDto entry) async {
    await Clipboard.setData(ClipboardData(text: entry.text));
    if (!mounted) return;
    _updateState(() => _copiedEntryId = entry.id);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted && _copiedEntryId == entry.id) {
        _updateState(() => _copiedEntryId = null);
      }
    });
  }

  Future<void> _openMembersSheet(
    ChatShelfThreadDto thread,
    ChatThreadPageDto? page,
  ) async {
    final members = page?.presence?.members ?? const <ChatPresenceMemberDto>[];
    final memberAccounts = {for (final m in members) m.account};
    final candidates = widget.controller.friends.friends
        .where((f) => !memberAccounts.contains(f.account))
        .map(
          (f) => ChatFriendCandidate(
            account: f.account,
            displayName: f.displayName,
            handle: f.handle,
            atHandle: f.atHandle,
          ),
        )
        .toList(growable: false);
    await showGeneralDialog<void>(
      context: context,
      barrierDismissible: true,
      barrierLabel: 'Dismiss',
      barrierColor: UiColors.of(context).scrim,
      pageBuilder: (_, _, _) => Center(
        child: ChatMembersDialog(
          members: [
            for (final m in members)
              ChatMemberItem(
                account: m.account,
                displayName: m.displayName,
                isSelf: m.isSelf,
                isAgent: m.isAgent,
              ),
          ],
          candidates: candidates,
          onAddMembers: (accounts) =>
              widget.controller.addMembers(thread.threadId, accounts),
          onRemoveMember: (account) =>
              widget.controller.removeMember(thread.threadId, account),
        ),
      ),
    );
  }
}
