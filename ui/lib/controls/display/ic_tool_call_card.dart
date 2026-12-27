import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Expandable reasoning / thinking trace card (UI Kit V8 Page 08).
final class IcThinkingTraceCard extends StatefulWidget {
  const IcThinkingTraceCard({
    super.key,
    required this.text,
    this.isStreaming = false,
    this.title,
    this.statusLabel,
    this.initiallyExpanded = false,
  });

  final String text;
  final bool isStreaming;
  final String? title;
  final String? statusLabel;
  final bool initiallyExpanded;

  @override
  State<IcThinkingTraceCard> createState() => _IcThinkingTraceCardState();
}

final class _IcThinkingTraceCardState extends State<IcThinkingTraceCard> {
  late bool _expanded = widget.initiallyExpanded;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final heading =
        widget.title ?? (widget.isStreaming ? 'Thinking…' : 'Reasoning trace');
    final open = _expanded || widget.isStreaming;

    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(
          color: widget.isStreaming
              ? t.colors.thinking.withValues(alpha: 0.45)
              : t.colors.border,
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          NakedButton(
            onPressed: () => setState(() => _expanded = !_expanded),
            builder: (_, _, _) => Row(
              spacing: t.space.p6,
              children: [
                IcIcon(
                  name: open ? 'caret-down' : 'caret-right',
                  size: 12,
                  color: t.colors.inkMuted,
                ),
                Expanded(
                  child: Text(
                    heading,
                    style: t.type.bodyStrong.copyWith(
                      fontSize: 12,
                      color: widget.isStreaming
                          ? t.colors.thinking
                          : t.colors.ink,
                    ),
                  ),
                ),
                if (widget.statusLabel != null &&
                    widget.statusLabel!.isNotEmpty)
                  IcStatusPill(
                    label: widget.statusLabel!,
                    tone: widget.isStreaming
                        ? IcStatusTone.thinking
                        : IcStatusTone.done,
                  ),
              ],
            ),
          ),
          if (open)
            Text(
              widget.text,
              style: t.type.codeInline.copyWith(
                fontSize: 11,
                color: t.colors.inkMuted,
              ),
            ),
        ],
      ),
    );
  }
}

/// Tool call execution card (UI Kit V8 Page 08).
final class IcToolCallCard extends StatelessWidget {
  const IcToolCallCard({
    super.key,
    required this.toolName,
    required this.status,
    this.outputPreview,
    this.durationLabel,
  });

  final String toolName;
  final String status;
  final String? outputPreview;
  final String? durationLabel;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lower = status.toLowerCase();
    final tone = switch (lower) {
      'completed' || 'done' || 'ok' => IcStatusTone.done,
      'failed' || 'error' => IcStatusTone.fault,
      _ => IcStatusTone.thinking,
    };

    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              IcIcon(name: 'wrench', size: 13, color: t.colors.accent),
              Expanded(
                child: Text(
                  durationLabel != null && durationLabel!.isNotEmpty
                      ? '$toolName · $durationLabel'
                      : toolName,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.codeInline.copyWith(
                    fontSize: 12,
                    color: t.colors.ink,
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ),
              IcStatusPill(label: status, tone: tone),
            ],
          ),
          if (outputPreview != null && outputPreview!.isNotEmpty)
            Text(
              outputPreview!,
              maxLines: 3,
              overflow: TextOverflow.ellipsis,
              style: t.type.codeInline.copyWith(
                fontSize: 11,
                color: t.colors.inkMuted,
              ),
            ),
        ],
      ),
    );
  }
}
