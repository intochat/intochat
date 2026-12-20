part of 'chat_thread_view.dart';

extension _ChatThreadViewComposer on _ChatThreadViewState {
  Widget _buildComposerDock(
    BuildContext context,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
    bool canCall,
  ) {
    final ctrl = widget.controller;
    final busy = ctrl.isRunBusy;
    final showModelPicker = thread == null || thread.kind != ChatThreadKind.dm;
    final placeholder = thread == null || thread.kind == ChatThreadKind.ino
        ? 'Ask anything…'
        : 'Message ${thread.title}…';
    final slashItems = matchChatSlashCommands(
      text: _composerCtrl.text,
      dismissedDraft: _slashDismissedDraft,
      canCall: canCall,
    );
    final hasBlockedPrompt =
        widget.dockedPrompt != null || (page?.blocked == true);

    if (hasBlockedPrompt && !_chattingAboutPrompt) {
      return UiComposerDockSurface(
        contentKey: 'docked-prompt',
        child:
            widget.dockedPrompt ??
            DockedPromptComposer(
              title: 'Ino is waiting for your input',
              subtitle: 'Choose an action below, or press Esc to ask Ino a question first.',
              options: const [
                DockedPromptOption(
                  id: 'continue',
                  label: 'Refresh and continue',
                  isPrimary: true,
                ),
                DockedPromptOption(id: 'chat', label: 'Chat about this'),
              ],
              onSelect: (opt) {
                if (opt.id == 'chat') {
                  _updateState(() => _chattingAboutPrompt = true);
                  _composerFocus.requestFocus();
                } else {
                  unawaited(ctrl.refreshActiveThread(silent: false));
                }
              },
              onDeferToChat: () {
                _updateState(() => _chattingAboutPrompt = true);
                _composerFocus.requestFocus();
              },
            ),
      );
    }

    final submitButton = widget.session != null
        ? ListenableBuilder(
            listenable: widget.session!.preferences,
            builder: (context, _) => UiComposerSubmitButton(
              key: const ValueKey('chat-composer-send-btn'),
              busy: busy,
              enabled: _canSend,
              submitLabel:
                  widget.session!.preferences.value.composerSubmitLabel,
              onSend: _submit,
              onStop: () => unawaited(ctrl.stopRun()),
            ),
          )
        : UiComposerSubmitButton(
            key: const ValueKey('chat-composer-send-btn'),
            busy: busy,
            enabled: _canSend,
            submitLabel: null,
            onSend: _submit,
            onStop: () => unawaited(ctrl.stopRun()),
          );

    return UiComposerDockSurface(
      contentKey: 'composer-dock',
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (hasBlockedPrompt && _chattingAboutPrompt) ...[
            PromptWaitingBanner(
              title: 'Needs your response',
              onResume: () => _updateState(() => _chattingAboutPrompt = false),
            ),
            const SizedBox(height: 8),
          ],
          if (slashItems.isNotEmpty) ...[
            ChatSlashCommandMenu(
              items: slashItems,
              selectedIndex: _slashSelectedIndex.clamp(
                0,
                slashItems.length - 1,
              ),
              onSelect: (item) => _executeSlashCommand(item, thread),
            ),
            const SizedBox(height: 8),
          ] else if (SlashCommandComposerOverlay.resolveSuggestions(
            _composerCtrl.text,
            members: widget.spaceMembers,
          ).isNotEmpty)
            SlashCommandComposerOverlay(
              draftText: _composerCtrl.text,
              members: widget.spaceMembers,
              selectedIndex: _slashSelectedIndex,
              onSelect: (item) {
                final next = SlashCommandComposerOverlay.applySelection(
                  _composerCtrl.text,
                  item,
                );
                _composerCtrl.value = TextEditingValue(
                  text: next,
                  selection: TextSelection.collapsed(offset: next.length),
                );
              },
            ),
          ChatThreadComposerBar(
            focused: _composerFocused,
            controller: _composerCtrl,
            focusNode: _composerFocus,
            placeholder: placeholder,
            canAttach: _uploader != null && !_uploadingAttachment,
            uploadingAttachment: _uploadingAttachment,
            onPickAttachment: () => unawaited(_pickAndUploadAttachment()),
            onChanged: ctrl.notifyComposerChanged,
            workProgressBar: _workActive
                ? ChatWorkProgressBar(
                    progress: _workProgress,
                    title: _workTitle,
                    done: _workDone,
                    total: _workTotal,
                    cancelling: _cancellingWork,
                    canCancel: _workId != null && _workId!.isNotEmpty,
                    onCancel: () => unawaited(_cancelActiveWork()),
                  )
                : null,
            stagedAttachments: [
              for (final att in _stagedAttachments)
                ChatStagedAttachmentItem(
                  id: att.id,
                  kind: att.kind,
                  label: att.fileName,
                  chipKey: ValueKey('chat-attachment-chip:${att.id}'),
                  onRemove: () => _updateState(
                    () => _stagedAttachments.removeWhere((a) => a.id == att.id),
                  ),
                ),
            ],
            onKeyEvent: (_, event) {
              if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
                return KeyEventResult.ignored;
              }
              final key = event.logicalKey;
              if (slashItems.isNotEmpty) {
                if (key == LogicalKeyboardKey.escape) {
                  _updateState(() => _slashDismissedDraft = _composerCtrl.text);
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.arrowDown) {
                  _updateState(
                    () => _slashSelectedIndex =
                        (_slashSelectedIndex + 1) % slashItems.length,
                  );
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.arrowUp) {
                  _updateState(
                    () => _slashSelectedIndex =
                        (_slashSelectedIndex - 1 + slashItems.length) %
                        slashItems.length,
                  );
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.enter ||
                    key == LogicalKeyboardKey.numpadEnter) {
                  if (event is KeyDownEvent) {
                    _executeSlashCommand(
                      slashItems[_slashSelectedIndex.clamp(
                        0,
                        slashItems.length - 1,
                      )],
                      thread,
                    );
                  }
                  return KeyEventResult.handled;
                }
              }
              if (key == LogicalKeyboardKey.arrowUp &&
                  hasBlockedPrompt &&
                  _chattingAboutPrompt &&
                  _composerCtrl.text.isEmpty) {
                _updateState(() => _chattingAboutPrompt = false);
                return KeyEventResult.handled;
              }
              if (event is KeyDownEvent &&
                  (key == LogicalKeyboardKey.enter ||
                      key == LogicalKeyboardKey.numpadEnter) &&
                  !HardwareKeyboard.instance.isShiftPressed) {
                _submit();
                return KeyEventResult.handled;
              }
              return KeyEventResult.ignored;
            },
            modelPillBuilder: showModelPicker
                ? (maxW) => ModelPickerButton(
                    key: const ValueKey('chat-composer-model-pill'),
                    models: ctrl.availableModels,
                    activeModelId: ctrl.activeModelId,
                    activeModelLabel: ctrl.activeModelLabel,
                    activeProviderIcon: ctrl.activeProviderIcon,
                    hasWarning: ctrl.activeModelHasWarning,
                    maxTriggerWidth: maxW,
                    onSelect: (id) =>
                        unawaited(ctrl.selectModel(id, makeDefault: true)),
                    onPin: (id) =>
                        unawaited(ctrl.selectModel(id, makeDefault: true)),
                    onDownloadLocalModel: widget.session != null
                        ? (id) async {
                            await widget.session!.callNeuron(
                              'ai.models',
                              'main',
                              'DownloadLocalModel',
                              [id],
                            );
                            await ctrl.refreshShelf(silent: true);
                          }
                        : null,
                    onSaveProviderKey: widget.session != null
                        ? (pid, key) async {
                            await widget.session!.callNeuron(
                              'ai.models',
                              'main',
                              'SaveProviderCredential',
                              [pid, key],
                            );
                            await ctrl.refreshShelf(silent: true);
                          }
                        : null,
                    onOpenApiKeys: widget.session != null
                        ? () => widget.session!.activate(
                            WorkspaceAppActivation.settings(
                              brainId: widget.session!.brainId,
                              tab: 'keys',
                              section: 'keys',
                            ),
                          )
                        : null,
                  )
                : null,
            voiceButton: UiVoiceInput(
              key: const ValueKey('chat-composer-voice-btn'),
              enabled: !busy && !_uploadingAttachment,
              label: 'Dictate message',
              onTranscribe: _transcriber,
              onDraft: _appendTranscribedDraft,
            ),
            submitButton: submitButton,
          ),
        ],
      ),
    );
  }
}
