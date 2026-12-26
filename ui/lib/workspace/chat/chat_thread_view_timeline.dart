part of 'chat_thread_view.dart';

extension _ChatThreadViewTimeline on _ChatThreadViewState {
  List<Widget> _buildEmbeds(List<RichEmbedDto> embeds) => [
    for (final embed in embeds)
      buildInteractiveCardFromEmbed(
            title: embed.title,
            subtitle: embed.subtitle,
            payloadJson: embed.payloadJson,
            onOpenSecureCredentialWindow: () => showSecureCredentialWindow(
              context,
              title: embed.title,
              serviceName: embed.subtitle,
              onSeal: (secret) async =>
                  'secret://vault/${embed.targetId ?? embed.title}',
            ),
            onInstallApp: widget.onInstallSkillEmbed == null
                ? null
                : () => widget.onInstallSkillEmbed!(embed),
          ) ??
          SkillBundleCard(
            embed: embed,
            installed:
                widget.isSkillEmbedInstalled?.call(
                  embed.targetId ?? embed.title,
                ) ??
                false,
            onInstall: widget.onInstallSkillEmbed,
          ),
  ];

  static UiGiTurnReceipt _toUiGiReceipt(GiTurnReceiptDto dto) =>
      UiGiTurnReceipt(
        turnId: dto.turnId,
        timestampUtc: dto.timestampUtc,
        usedSystemOneFastPath: dto.usedSystemOneFastPath,
        executionPath: dto.executionPath,
        decisionGateMode: dto.decisionGateMode,
        activeVennHeadId: dto.activeVennHeadId,
        selectedRoute: dto.selectedRoute,
        confidence: dto.confidence,
        gateLatencyMs: dto.gateLatencyMs,
        wokenZettelCount: dto.wokenZettelCount,
        wokenZettelIds: dto.wokenZettelIds,
        storedEntityIds: dto.storedEntityIds,
        estimatedTokensOffloaded: dto.estimatedTokensOffloaded,
        activeSkillIds: dto.activeSkillIds,
        outcomeStatus: dto.outcomeStatus,
        triggeredRecompile: dto.triggeredRecompile,
        autoCompileVersion: dto.autoCompileVersion,
      );

  Widget _buildTimeline(
    BuildContext context,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final ctrl = widget.controller;
    final entries = ctrl.visibleEntries;
    final streaming = ctrl.streamingBuffer;
    if (ctrl.loadingThread && page == null) return const ChatLoadingState();
    if (entries.isEmpty && streaming.isEmpty && !ctrl.isRunBusy) {
      final isInoThread = thread == null || thread.kind == ChatThreadKind.ino;
      return LayoutBuilder(
        builder: (context, constraints) => UiFadeThroughTransition(
          contentKey: 'empty:${thread?.threadId ?? 'ino'}',
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: BoxConstraints(
                minHeight: (constraints.maxHeight - 48).clamp(
                  0,
                  double.infinity,
                ),
              ),
              child: Center(
                child: ConstrainedBox(
                  constraints: BoxConstraints(
                    maxWidth: isInoThread ? 620 : 440,
                  ),
                  child: isInoThread
                      ? ChatInoEmptyHero(
                          singleColumn: constraints.maxWidth < 460,
                          onPickPrompt: (prompt) {
                            _composerCtrl.text = prompt;
                            _composerCtrl.selection = TextSelection.collapsed(
                              offset: prompt.length,
                            );
                            _composerFocus.requestFocus();
                          },
                        )
                      : ChatPeerEmptyState(
                          title: thread.title,
                          avatarUrl: thread.avatarUrl,
                        ),
                ),
              ),
            ),
          ),
        ),
      );
    }

    final isRoom = thread?.kind == ChatThreadKind.room;
    return UiFadeThroughTransition(
      contentKey: 'timeline:${thread?.threadId ?? 'ino'}',
      child: Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 760),
          child: ListView(
            controller: _scrollCtrl,
            padding: const EdgeInsets.fromLTRB(24, 20, 24, 20),
            children: [
              for (final entry in entries) ...[
                _buildEntry(context, entry, thread, isRoom: isRoom),
                const SizedBox(height: 20),
              ],
              if (streaming.isNotEmpty) ...[
                ChatThreadAssistantTile(
                  text: streaming,
                  streaming: true,
                  modelLabel: ctrl.activeModelLabel,
                ),
                const SizedBox(height: 20),
              ] else if (ctrl.isRunBusy) ...[
                const UiThinkingBubble(key: ValueKey('chat-ino-thinking')),
                const SizedBox(height: 20),
              ],
              if (ctrl.typingNames.isNotEmpty)
                UiTypingIndicator(names: ctrl.typingNames),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildEntry(
    BuildContext context,
    ChatEntryDto entry,
    ChatShelfThreadDto? thread, {
    required bool isRoom,
  }) {
    if (entry.kind == ChatEntryKind.callSummary && entry.callSummary != null) {
      return Align(
        alignment: Alignment.centerLeft,
        child: CallSummaryCard(
          summary: entry.callSummary!,
          onCallAgain:
              (thread != null &&
                  (widget.controller.activeThread?.canCall ?? thread.canCall))
              ? () => unawaited(
                  widget.callCoordinator.startCall(
                    context,
                    thread: thread,
                    video: entry.callSummary!.isVideo,
                  ),
                )
              : null,
        ),
      );
    }
    if (entry.kind == ChatEntryKind.system) {
      return UiSystemNoticePill(text: entry.text);
    }
    final attachments = [
      for (final a in entry.attachments)
        ChatEntryAttachmentItem(id: a.id, kind: a.kind, fileName: a.fileName),
    ];
    final reactions = [
      for (final r in entry.reactions)
        ChatReactionItem(emoji: r.emoji, count: r.accounts.length),
    ];
    final embeds = _buildEmbeds(entry.embeds);
    final onOpenSubThread = widget.onOpenSubThread == null
        ? null
        : () => widget.onOpenSubThread!(entry.id);
    if (entry.isSelf) {
      return ChatThreadSelfTile(
        entryId: entry.id,
        text: entry.text,
        attachments: attachments,
        embeds: embeds,
        threadReplyCount: entry.threadReplyCount,
        onOpenSubThread: onOpenSubThread,
        reactions: reactions,
      );
    }
    if (entry.isIno) {
      final vibeSpecs = extractVibeA2UiSpecs(entry.text);
      final displayText = vibeSpecs.isEmpty
          ? entry.text
          : stripVibeA2UiBlocks(entry.text);
      final assistantEmbeds = [
        ...embeds,
        for (final spec in vibeSpecs)
          VibeAppCanvasCard(
            spec: spec,
            onPinApp: widget.onPinVibeApp,
            onForkApp: widget.onForkVibeApp,
            onOpenInWindow: widget.onOpenVibeAppWindow,
          ),
      ];
      return Align(
        alignment: Alignment.centerLeft,
        child: ChatThreadAssistantTile(
          key: ValueKey('msg-ino:${entry.id}'),
          entryId: entry.id,
          text: displayText,
          modelLabel: entry.modelLabel ?? entry.modelId,
          roomOnly: isRoom && entry.roomOnly,
          toolNames: entry.toolNames,
          reactions: reactions,
          embeds: assistantEmbeds,
          threadReplyCount: entry.threadReplyCount,
          onOpenSubThread: onOpenSubThread,
          errorText: entry.errorText,
          giReceipt: entry.giReceipt == null
              ? null
              : _toUiGiReceipt(entry.giReceipt!),
          copied: _copiedEntryId == entry.id,
          onCopy: () => unawaited(_copyEntry(entry)),
          onRetry: () =>
              unawaited(widget.controller.regenerateReply(entryId: entry.id)),
        ),
      );
    }
    return ChatThreadPeerTile(
      entryId: entry.id,
      senderName: entry.senderName,
      senderAvatarUrl: entry.senderAvatarUrl,
      text: entry.text,
      attachments: attachments,
      embeds: embeds,
      threadReplyCount: entry.threadReplyCount,
      onOpenSubThread: onOpenSubThread,
      reactions: reactions,
    );
  }
}
