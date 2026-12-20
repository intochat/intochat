part of 'conversation_view.dart';

extension _ConversationViewBuild on _ConversationViewState {
  Widget _buildView(BuildContext context) {
    final c = UiColors.of(context);
    final messages = widget.node.messages;
    final error = widget.node.error;
    final empty = widget.node.empty;
    final waiting = widget.node.waiting;
    final hasTimelineEntries = messages.isNotEmpty || error != null;
    final activeMention = _activeMentionToken();
    final mentionCandidates = activeMention != null
        ? _mentionCandidates(activeMention.query)
        : const <String>[];

    final header = ChatConversationHeader(
      title: _title,
      presence: widget.presence,
      avatarKind: widget.avatarKind,
      composer: widget.node.composer,
      ctx: widget.ctx,
      models: widget.models ?? const <ModelChoice>[],
      activeModelId: widget.activeModelId,
      optimisticModelId: _optimisticModelId,
      selectModel: widget.selectModel,
      pinModel: widget.pinModel,
      onSelectModel: (picker, id) => unawaited(_selectModel(picker, id)),
      talkConversation: _talkConversation,
      callApi: widget.callApi,
      inCall: _conversation.voiceSession != null,
      startingCall: _startingCall,
      callPlanError: _callPlanError,
      onStartCall: ({required videoEnabled}) =>
          unawaited(_startCall(videoEnabled: videoEnabled)),
      onRetryCall: () =>
          unawaited(_startCall(videoEnabled: _lastCallVideoEnabled)),
      onDismissCallError: () => _rebuild(() => _callPlanError = null),
    );

    final dock = ChatConversationDock(
      maxColumnWidth: _ConversationViewState._maxColumnWidth,
      node: widget.node,
      ctx: widget.ctx,
      controller: _controller,
      composerFocus: _composerFocus,
      dockFocus: _dockFocus,
      composerEnabled: _composerEnabled,
      submitting: _submitting,
      uploadingAttachment: _uploadingAttachment,
      suppressWaitingDefault: _suppressWaitingDefault,
      chattingAboutWaiting: _chattingAboutWaiting,
      stagedAttachments: _stagedAttachments,
      activeMention: activeMention,
      mentionCandidates: mentionCandidates,
      mentionSelectedIndex: _mentionSelectedIndex,
      dockedPrompt: widget.dockedPrompt,
      onChatAboutWaiting: () {
        _rebuild(() => _chattingAboutWaiting = true);
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) _composerFocus.requestFocus();
        });
      },
      onReturnToWaiting: () {
        _rebuild(() => _chattingAboutWaiting = false);
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) PromptKeys.focus(_dockFocus);
        });
      },
      onStop: _activateStop,
      onInsertMention: _insertMention,
      onRemoveStagedAttachment: (i) =>
          _rebuild(() => _stagedAttachments.removeAt(i)),
      onPickAttachment: () => unawaited(_pickAttachment()),
      onComposerKey: _handleComposerKey,
      onDictationDraft: _appendDictationDraft,
      onSendVoiceNote: _sendVoiceNote,
      onSubmit: () => unawaited(_submit()),
    );

    final content = ColoredBox(
      color: c.surfacePage,
      child: LayoutBuilder(
        builder: (context, box) {
          if (box.hasBoundedHeight && box.maxHeight < 220) {
            return SingleChildScrollView(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  header,
                  if (widget.huddleStrip != null) widget.huddleStrip!,
                  dock,
                ],
              ),
            );
          }
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              header,
              if (widget.huddleStrip != null) widget.huddleStrip!,
              Expanded(
                child: UiFadeThroughTransition(
                  contentKey: hasTimelineEntries,
                  child: hasTimelineEntries
                      ? ChatConversationTimeline(
                          scrollController: _scrollController,
                          maxColumnWidth:
                              _ConversationViewState._maxColumnWidth,
                          messages: messages,
                          error: error,
                          messageFirstSeenAt: _messageFirstSeenAt,
                          models: widget.models,
                          conversation: _conversation,
                          ctx: widget.ctx,
                          readAloud: widget.readAloud,
                          giReceipts: widget.giReceipts,
                          onErrorAction: widget.onErrorAction,
                          onSwitchToSpark: widget.selectModel != null
                              ? () => unawaited(
                                  _selectModel(
                                    widget.selectModel!,
                                    resolveFreeSparkModelId(widget.models),
                                  ),
                                )
                              : null,
                          onInhibitAndRetry: (msg, receipt) =>
                              unawaited(_handleInhibitAndRetry(msg, receipt)),
                          onExportSkill: _handleExportSkill,
                        )
                      : (empty != null
                            ? renderEmptyState(empty, widget.ctx.deeper())
                            : const SizedBox.shrink()),
                ),
              ),
              dock,
            ],
          );
        },
      ),
    );

    final withStage = SplitStageCanvas(
      chatPane: content,
      stagePane: widget.stagePane,
      documentTitle: widget.stageTitle,
      activeAgentHandle: widget.stageAgentHandle,
      onPopOut: widget.onStagePopOut,
      onClose: widget.onStageClose,
    );

    return Focus(
      autofocus: waiting == null,
      onKeyEvent: _handleConversationKey,
      child: LayoutBuilder(
        builder: (context, constraints) => constraints.hasBoundedHeight
            ? withStage
            : SizedBox(height: 460, child: withStage),
      ),
    );
  }
}
