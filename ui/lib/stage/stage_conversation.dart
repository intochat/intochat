import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'stage_controller.dart';
import 'stage_models.dart';

/// Conversation surface for a stage: people and Ino share one transcript.
final class StageConversationPane extends StatefulWidget {
  const StageConversationPane({
    super.key,
    required this.controller,
    this.compact = false,
  });

  final StageController controller;
  final bool compact;

  @override
  State<StageConversationPane> createState() => _StageConversationPaneState();
}

class _StageConversationPaneState extends State<StageConversationPane> {
  final _text = TextEditingController();
  final _focus = FocusNode();
  final _scroll = ScrollController();
  bool _focused = false;

  @override
  void initState() {
    super.initState();
    _focus.addListener(_onFocus);
    _text.addListener(_onTextChanged);
    widget.controller.addListener(_onChanged);
  }

  void _onTextChanged() {
    if (mounted) setState(() {});
  }

  @override
  void didUpdateWidget(covariant StageConversationPane oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      oldWidget.controller.removeListener(_onChanged);
      widget.controller.addListener(_onChanged);
    }
  }

  void _onFocus() {
    if (mounted) setState(() => _focused = _focus.hasFocus);
  }

  void _onChanged() {
    if (!mounted) return;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_scroll.hasClients) return;
      final position = _scroll.position;
      if (position.maxScrollExtent - position.pixels > 160) return;
      unawaited(
        _scroll.animateTo(
          position.maxScrollExtent,
          duration: const Duration(milliseconds: 180),
          curve: Curves.easeOutCubic,
        ),
      );
    });
  }

  @override
  void dispose() {
    widget.controller.removeListener(_onChanged);
    _text.removeListener(_onTextChanged);
    _focus.removeListener(_onFocus);
    _text.dispose();
    _focus.dispose();
    _scroll.dispose();
    super.dispose();
  }

  void _send() {
    final text = _text.text.trim();
    if (text.isEmpty) return;
    _text.clear();
    widget.controller.send(text);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && _scroll.hasClients) {
        unawaited(
          _scroll.animateTo(
            _scroll.position.maxScrollExtent,
            duration: const Duration(milliseconds: 180),
            curve: Curves.easeOutCubic,
          ),
        );
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 56,
            padding: const EdgeInsets.symmetric(horizontal: 12),
            decoration: BoxDecoration(
              color: c.surfacePage,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                const UiAvatar(name: 'Ino', size: 30),
                const SizedBox(width: 9),
                Expanded(
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.center,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Ino + Maya',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          14,
                          weight: FontWeight.w700,
                          color: c.textStrong,
                        ),
                      ),
                      Row(
                        children: [
                          Container(
                            width: 6,
                            height: 6,
                            decoration: BoxDecoration(
                              color: c.done,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 5),
                          Flexible(
                            child: Text(
                              widget.compact
                                  ? 'Live · 3 participants'
                                  : 'Live · you, Maya and Ino are here',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
                const UiTag(
                  'Voice',
                  tone: UiNodeTone.done,
                  icon: LucideIcons.mic,
                ),
              ],
            ),
          ),
          Expanded(
            child: ListView.builder(
              controller: _scroll,
              padding: const EdgeInsets.fromLTRB(14, 18, 14, 18),
              itemCount: widget.controller.messages.length,
              itemBuilder: (context, index) {
                final message = widget.controller.messages[index];
                return Padding(
                  padding: const EdgeInsets.only(bottom: 14),
                  child: _message(context, message),
                );
              },
            ),
          ),
          Container(
            padding: const EdgeInsets.fromLTRB(12, 8, 12, 12),
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [c.surfacePage.withValues(alpha: 0), c.surfacePage],
                stops: const [0, .35],
              ),
            ),
            child: UiComposerFrame(
              focused: _focused,
              padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  UiMixIconButton(
                    icon: LucideIcons.paperclip,
                    tooltip: 'Attach',
                    size: 30,
                    iconSize: 15,
                    onPressed: () {},
                  ),
                  const SizedBox(width: 4),
                  Expanded(
                    child: TextField(
                      controller: _text,
                      focusNode: _focus,
                      minLines: 1,
                      maxLines: 5,
                      textInputAction: TextInputAction.send,
                      onSubmitted: (_) => _send(),
                      style: UiType.textStyle(
                        13.5,
                        color: c.textStrong,
                        height: 1.4,
                      ),
                      decoration: InputDecoration(
                        isDense: true,
                        border: InputBorder.none,
                        hintText: 'Ask Ino or reply to Maya…',
                        hintStyle: UiType.textStyle(13.5, color: c.textMuted),
                        contentPadding: const EdgeInsets.symmetric(
                          horizontal: 4,
                          vertical: 8,
                        ),
                      ),
                    ),
                  ),
                  const SizedBox(width: 4),
                  UiMixIconButton(
                    icon: LucideIcons.audioLines,
                    tooltip: 'Hold to talk',
                    size: 30,
                    iconSize: 15,
                    onPressed: () {},
                  ),
                  const SizedBox(width: 4),
                  _SendButton(
                    enabled: _text.text.trim().isNotEmpty,
                    onSend: _send,
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }

  Widget _message(BuildContext context, StageMessage message) {
    final c = UiColors.of(context);
    switch (message.kind) {
      case StageMessageKind.system:
        return Center(
          child: UiTag(
            message.text,
            tone: UiNodeTone.accent,
            icon: LucideIcons.sparkles,
          ),
        );
      case StageMessageKind.person:
        return Align(
          alignment: Alignment.centerRight,
          child: UiUserBubble(
            child: SelectableText(
              message.text,
              style: UiUserBubble.textStyleOf(context),
            ),
          ),
        );
      case StageMessageKind.ino:
        return Align(
          alignment: Alignment.centerLeft,
          child: UiAssistantMessage(
            keepActionsVisible: true,
            model: 'deepseek-chat',
            modelIcon: Icon(LucideIcons.sparkles, size: 11, color: c.textMuted),
            body: Text(
              message.text,
              style: UiAssistantMessage.textStyleOf(context),
            ),
            actions: [
              UiMessageAction(
                icon: LucideIcons.copy,
                hint: 'Copy',
                onTap: () {},
              ),
            ],
          ),
        );
    }
  }
}

final class _SendButton extends StatelessWidget {
  const _SendButton({required this.enabled, required this.onSend});

  final bool enabled;
  final VoidCallback onSend;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Opacity(
      opacity: enabled ? 1 : .45,
      child: InkWell(
        onTap: enabled ? onSend : null,
        borderRadius: BorderRadius.circular(999),
        child: Container(
          width: 32,
          height: 32,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: c.accent,
            borderRadius: BorderRadius.circular(999),
          ),
          child: Icon(LucideIcons.arrowUp, size: 15, color: c.onAccent),
        ),
      ),
    );
  }
}
