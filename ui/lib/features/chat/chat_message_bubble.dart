import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_thinking_drawer.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_tool_call_card.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_task_progress_card.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/data_nodes.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_inline_cards.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

final class ChatMessageBubble extends StatefulWidget {
  const ChatMessageBubble({
    super.key,
    required this.message,
    this.onOpenApp,
    this.onInspectTrace,
    this.onThinkingToggled,
  });
  final ChatMessageItem message;
  final ValueChanged<String>? onOpenApp;
  final VoidCallback? onInspectTrace;
  final ValueChanged<bool>? onThinkingToggled;

  @override
  State<ChatMessageBubble> createState() => _ChatMessageBubbleState();
}

final class _ChatMessageBubbleState extends State<ChatMessageBubble> {
  bool _copied = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final message = widget.message;
    if (message.isUser) {
      return Align(
        alignment: Alignment.centerRight,
        child: Container(
          constraints: const BoxConstraints(maxWidth: 540),
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p14,
            vertical: t.space.p10,
          ),
          decoration: BoxDecoration(
            color: t.colors.bubbleMine,
            borderRadius: const BorderRadius.only(
              topLeft: Radius.circular(18),
              topRight: Radius.circular(18),
              bottomLeft: Radius.circular(18),
              bottomRight: Radius.circular(6),
            ),
          ),
          child: Text(
            message.text,
            style: t.type.body.copyWith(color: t.colors.onBubbleMine),
          ),
        ),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (message.progress != null && message.progress!.steps.isNotEmpty)
          IcTaskProgressCard(
            title: message.progress!.title,
            steps: [
              for (final s in message.progress!.steps)
                TaskProgressStepUiModel(label: s.label, status: s.status),
            ],
          ),
        if (message.thinkingText != null && message.thinkingText!.isNotEmpty)
          IcThinkingDrawer(
            text: message.thinkingText!,
            durationLabel: '1.4s',
            onToggled: widget.onThinkingToggled,
          ),
        for (final tool in message.toolCalls)
          IcToolCallCard(
            toolName: tool.toolName,
            status: tool.status,
            outputPreview: tool.outputPreview,
            onInspect: widget.onInspectTrace,
          ),
        if (message.cards.isNotEmpty || message.hyperlinks.isNotEmpty)
          ChatInlineCardsList(
            cards: message.cards,
            hyperlinks: message.hyperlinks,
            onOpenApp: widget.onOpenApp,
          ),
        if (message.text.isNotEmpty) ...[
          IcMarkdown(text: message.text),
          Row(
            spacing: t.space.p8,
            children: [
              NakedButton(
                onPressed: () {
                  unawaited(
                    Clipboard.setData(ClipboardData(text: message.text)),
                  );
                  setState(() => _copied = true);
                },
                builder: (_, state, _) => Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 4,
                  children: [
                    IcIcon(
                      name: _copied ? 'check' : 'copy',
                      size: 13,
                      color: _copied ? t.colors.done : t.colors.inkMuted,
                    ),
                    Text(
                      _copied ? 'Copied' : 'Copy',
                      style: t.type.caption.copyWith(
                        color: _copied ? t.colors.done : t.colors.inkMuted,
                      ),
                    ),
                  ],
                ),
              ),
              if (widget.message.modelId != null &&
                  widget.message.modelId!.trim().isNotEmpty &&
                  widget.message.modelId != 'system/diagnostic')
                Padding(
                  padding: EdgeInsets.only(left: t.space.p8),
                  child: Text(
                    _formatModelId(widget.message.modelId!),
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                ),
            ],
          ),
        ],
      ],
    );
  }

  static String _formatModelId(String raw) {
    final trimmed = raw.trim();
    if (trimmed.startsWith('ollama/')) {
      return 'Ollama · ${trimmed.substring(7)}';
    }
    if (trimmed.startsWith('llamacpp/')) {
      return 'Local · ${trimmed.substring(9)}';
    }
    return trimmed;
  }
}

final class ChatStreamingTurnView extends StatelessWidget {
  const ChatStreamingTurnView({
    super.key,
    required this.thinking,
    required this.tools,
    required this.text,
    this.progress,
  });

  final String thinking;
  final List<ChatToolCallItem> tools;
  final String text;
  final ChatTaskProgress? progress;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (progress != null && progress!.steps.isNotEmpty)
          IcTaskProgressCard(
            title: progress!.title,
            steps: [
              for (final s in progress!.steps)
                TaskProgressStepUiModel(label: s.label, status: s.status),
            ],
          ),
        if (thinking.isNotEmpty)
          IcThinkingDrawer(text: thinking, isStreaming: true),
        for (final tool in tools)
          IcToolCallCard(
            toolName: tool.toolName,
            status: tool.status,
            outputPreview: tool.outputPreview,
          ),
        if (text.isNotEmpty)
          IcMarkdown(text: text)
        else
          const Align(
            alignment: Alignment.centerLeft,
            child: IcStatusPill(
              label: 'Thinking…',
              tone: IcStatusTone.thinking,
            ),
          ),
      ],
    );
  }
}
