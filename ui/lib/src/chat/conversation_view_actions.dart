part of 'conversation_view.dart';

extension _ConversationViewActions on _ConversationViewState {
  void _activateStop() {
    final stop = widget.node.stop;
    if (stop == null || !stop.enabled || !widget.ctx.interactive) return;
    unawaited(pressCommand(stop.key, stop.command, widget.ctx, context));
  }

  Future<void> _selectModel(ModelSelectNode picker, String modelId) async {
    final trimmed = modelId.trim();
    if (!widget.ctx.interactive || trimmed.isEmpty) return;
    final previous = _optimisticModelId;
    final choice = widget.models?.where((c) => c.id == trimmed).firstOrNull;
    if (choice != null && choice.available && mounted) {
      _rebuild(() => _optimisticModelId = trimmed);
    }
    final outcome = await pressCommand(
      picker.key,
      picker.onSubmit,
      widget.ctx,
      mounted ? context : null,
      value: trimmed,
    );
    if (outcome != ActivationOutcome.accepted &&
        mounted &&
        _optimisticModelId == trimmed) {
      _rebuild(() => _optimisticModelId = previous);
    }
  }

  KeyEventResult _handleConversationKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent ||
        event.logicalKey != LogicalKeyboardKey.escape) {
      return KeyEventResult.ignored;
    }
    final stop = widget.node.stop;
    if (stop != null && stop.enabled && widget.ctx.interactive) {
      _activateStop();
      return KeyEventResult.handled;
    }
    if (_conversation.voiceSession != null) {
      _conversation.closeVoiceMode();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  KeyEventResult _handleComposerKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
      return KeyEventResult.ignored;
    }
    final key = event.logicalKey;
    final activeMention = _activeMentionToken();
    if (activeMention != null) {
      final candidates = _mentionCandidates(activeMention.query);
      if (candidates.isNotEmpty) {
        if (key == LogicalKeyboardKey.escape) {
          _rebuild(() => _mentionDismissOffset = activeMention.start);
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.arrowDown) {
          _rebuild(
            () => _mentionSelectedIndex =
                (_mentionSelectedIndex + 1) % candidates.length,
          );
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.arrowUp) {
          _rebuild(
            () => _mentionSelectedIndex =
                (_mentionSelectedIndex - 1 + candidates.length) %
                candidates.length,
          );
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.tab ||
            ((key == LogicalKeyboardKey.enter ||
                    key == LogicalKeyboardKey.numpadEnter) &&
                !HardwareKeyboard.instance.isShiftPressed)) {
          if (event is KeyDownEvent) {
            final idx = _mentionSelectedIndex.clamp(0, candidates.length - 1);
            _insertMention(activeMention, candidates[idx]);
          }
          return KeyEventResult.handled;
        }
      }
    }
    if ((key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter) &&
        !HardwareKeyboard.instance.isShiftPressed) {
      if (event is KeyDownEvent) unawaited(_submit());
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  String get _title {
    final title = widget.title?.trim();
    return title == null || title.isEmpty ? 'Chat' : title;
  }

  String? get _talkConversation {
    final raw = widget.talkConversation?.trim();
    return raw != null && raw.isNotEmpty && widget.ctx.talk != null
        ? raw
        : null;
  }

  String? get _canonicalConversationId {
    final talk = widget.talkConversation?.trim();
    if (talk != null && talk.isNotEmpty) return talk;
    return stripConversationsPrefix(widget.conversationKey);
  }

  Future<void> _startCall({required bool videoEnabled}) async {
    if (_startingCall) return;
    _rebuild(() {
      _startingCall = true;
      _lastCallVideoEnabled = videoEnabled;
      _callPlanError = null;
    });
    try {
      final result = await executeCallLaunch(
        context: context,
        api: widget.callApi,
        conversationId: _canonicalConversationId,
        callTitle: _title,
        videoEnabled: videoEnabled,
        includeIno: true,
        talkFallbackId: _talkConversation,
        talkConnector: widget.ctx.talk,
        createMicStream: widget.ctx.createMicStream,
        createAudioOut: widget.ctx.createAudioOut,
      );
      if (mounted && result.error != null) {
        _rebuild(() => _callPlanError = result.error);
      }
    } finally {
      if (mounted) _rebuild(() => _startingCall = false);
    }
  }

  Future<void> _handleInhibitAndRetry(
    MessageNode message,
    UiGiTurnReceipt receipt,
  ) async {
    if (widget.onInhibitAndRetry != null) {
      await widget.onInhibitAndRetry!(message, receipt);
      return;
    }
    final skillId = resolveGiReceiptSkillId(message, receipt);
    if (widget.ctx.callNeuron != null) {
      await widget.ctx.callNeuron!(
        'ai.decision-gate',
        'main',
        'InhibitSkillHeadAsync',
        [skillId, true],
      );
    }
    final retry = message.retry;
    if (retry != null && retry.enabled && widget.ctx.interactive && mounted) {
      await pressCommand(retry.key, retry.command, widget.ctx, context);
    }
  }

  void _handleExportSkill(MessageNode message, UiGiTurnReceipt receipt) {
    if (widget.onExportSkill != null) {
      widget.onExportSkill!(message, receipt);
      return;
    }
    final skillId = resolveGiReceiptSkillId(message, receipt);
    widget.ctx.onActivate?.call(
      WorkspaceAppActivation(
        application: 'creator',
        operation: 'open',
        input: 'export-skill:$skillId',
      ),
    );
  }

}
