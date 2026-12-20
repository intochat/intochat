part of 'conversation_view.dart';

extension _ConversationViewDraft on _ConversationViewState {
  void _onDraftChange() {
    final currentText = _controller.text;
    if (currentText != _lastDraftText) {
      _lastDraftText = currentText;
      _mentionDismissOffset = null;
      _mentionSelectedIndex = 0;
    }
    _refresh();
  }

  ActiveMentionToken? _activeMentionToken() => parseActiveMentionToken(
    _controller.text,
    _controller.selection,
    dismissedOffset: _mentionDismissOffset,
  );

  List<String> _mentionCandidates(String query) =>
      resolveMentionCandidates(widget.node.messages, query);

  void _insertMention(ActiveMentionToken token, String handle) {
    final replacement = '@$handle ';
    final next = _controller.text.replaceRange(
      token.start,
      token.end,
      replacement,
    );
    _lastDraftText = next;
    _mentionDismissOffset = null;
    _mentionSelectedIndex = 0;
    _controller.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(
        offset: token.start + replacement.length,
      ),
    );
    _composerFocus.requestFocus();
  }

  void _appendDictationDraft(String text) {
    final next = appendChatDraftText(_controller.text, text);
    if (next == null) return;
    _controller.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(offset: next.length),
    );
    _composerFocus.requestFocus();
  }

  bool get _composerEnabled =>
      widget.node.composer.enabled &&
      widget.ctx.interactive &&
      !_submitting &&
      !_uploadingAttachment;

  Future<void> _pickAttachment() async {
    final uploader = widget.ctx.uploadAttachment;
    if (uploader == null || _uploadingAttachment) return;
    _rebuild(() => _uploadingAttachment = true);
    try {
      final result = await OsFilePicker.pickFiles(context, withData: true);
      final picked = result?.files.firstOrNull;
      if (picked == null || !mounted) return;
      final bytes = await resolvePickedFileBytes(picked);
      if (bytes == null || !mounted) return;
      final uploaded = await uploader(
        bytes,
        picked.name,
        mediaType: mediaTypeForFileName(picked.name),
      );
      if (mounted) _rebuild(() => _stagedAttachments.add(uploaded));
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text('Could not attach: $error')));
      }
    } finally {
      if (mounted) _rebuild(() => _uploadingAttachment = false);
    }
  }

  Future<void> _sendVoiceNote(Uint8List audio, String mimeType) async {
    final uploader = widget.ctx.uploadAttachment;
    if (uploader == null || !mounted) return;
    _rebuild(() => _uploadingAttachment = true);
    try {
      final ext = audioExtensionForMime(mimeType);
      final pcmBytes = audio.length > 44 ? audio.length - 44 : audio.length;
      final durationMs = ((pcmBytes / 32000.0) * 1000).round().clamp(
        500,
        300000,
      );
      final uploaded = await uploader(
        audio,
        'voice-note-${DateTime.now().millisecondsSinceEpoch}$ext',
        mediaType: mimeType,
        isVoiceNote: true,
        durationMs: durationMs,
      );
      if (mounted) _rebuild(() => _stagedAttachments.add(uploaded));
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Could not upload voice clip: $error')),
        );
      }
    } finally {
      if (mounted) _rebuild(() => _uploadingAttachment = false);
    }
    if (mounted && _stagedAttachments.isNotEmpty) await _submit();
  }

  Future<void> _submit() async {
    if (_submitInFlight || !_composerEnabled) return;
    final draft = _controller.text;
    final staged = List<AttachmentNode>.of(_stagedAttachments);
    if (draft.trim().isEmpty && staged.isEmpty) return;

    _submitInFlight = true;
    _rebuild(() => _submitting = true);
    try {
      if (staged.isNotEmpty) {
        final sent = await _conversation.sendWithAttachments(
          draft: draft,
          attachments: staged,
          explicitSend: widget.ctx.sendWithAttachments,
          callNeuron: widget.ctx.callNeuron,
          conversationKey: widget.conversationKey ?? widget.talkConversation,
        );
        if (!sent) {
          if (mounted) {
            ScaffoldMessenger.of(context).showSnackBar(
              const SnackBar(
                content: Text('Attachments are not supported in this view.'),
              ),
            );
          }
          return;
        }
        if (mounted) {
          if (_controller.text == draft) _controller.clear();
          _rebuild(() => _stagedAttachments.clear());
        }
        return;
      }

      if (draft.trim().isEmpty) return;
      final composer = widget.node.composer;
      final sent = await pressCommand(
        composer.key,
        composer.onSubmit,
        widget.ctx,
        mounted ? context : null,
        value: draft,
      );
      if (sent == ActivationOutcome.accepted &&
          mounted &&
          _controller.text == draft) {
        _mentionDismissOffset = null;
        _mentionSelectedIndex = 0;
        _lastDraftText = '';
        _controller.clear();
      }
    } finally {
      _submitInFlight = false;
      if (mounted) _rebuild(() => _submitting = false);
    }
  }

}
