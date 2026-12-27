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

/// Tool call execution card (UI Kit V8 Page 08 / MAF DevUI-grade).
final class IcToolCallCard extends StatefulWidget {
  const IcToolCallCard({
    super.key,
    required this.toolName,
    required this.status,
    this.argumentsJson,
    this.outputPreview,
    this.durationLabel,
    this.onInspect,
  });

  final String toolName;
  final String status;
  final String? argumentsJson;
  final String? outputPreview;
  final String? durationLabel;
  final VoidCallback? onInspect;

  @override
  State<IcToolCallCard> createState() => _IcToolCallCardState();
}

final class _IcToolCallCardState extends State<IcToolCallCard> {
  bool _expanded = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lower = widget.status.toLowerCase();
    final tone = switch (lower) {
      'completed' || 'done' || 'ok' => IcStatusTone.done,
      'failed' || 'error' => IcStatusTone.fault,
      _ => IcStatusTone.thinking,
    };
    final hasArgs =
        widget.argumentsJson != null &&
        widget.argumentsJson!.trim().isNotEmpty &&
        widget.argumentsJson!.trim() != '{}';
    final hasOut =
        widget.outputPreview != null && widget.outputPreview!.isNotEmpty;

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
          NakedButton(
            onPressed: (hasArgs || hasOut)
                ? () => setState(() => _expanded = !_expanded)
                : null,
            builder: (_, _, _) => Row(
              spacing: t.space.p8,
              children: [
                IcIcon(
                  name: (hasArgs || hasOut)
                      ? (_expanded ? 'caret-down' : 'caret-right')
                      : 'wrench',
                  size: 13,
                  color: t.colors.accent,
                ),
                Expanded(
                  child: Text(
                    widget.durationLabel != null &&
                            widget.durationLabel!.isNotEmpty
                        ? '${widget.toolName} · ${widget.durationLabel}'
                        : widget.toolName,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.codeInline.copyWith(
                      fontSize: 12,
                      color: t.colors.ink,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ),
                IcStatusPill(label: widget.status, tone: tone),
                if (widget.onInspect != null)
                  NakedButton(
                    onPressed: widget.onInspect,
                    builder: (_, _, _) => Text(
                      'Trace →',
                      style: t.type.captionStrong.copyWith(
                        color: t.colors.accent,
                      ),
                    ),
                  ),
              ],
            ),
          ),
          if (_expanded && hasArgs)
            Text(
              'args: ${widget.argumentsJson!}',
              maxLines: 4,
              overflow: TextOverflow.ellipsis,
              style: t.type.codeInline.copyWith(
                fontSize: 11,
                color: t.colors.inkMuted,
              ),
            ),
          if (hasOut)
            Text(
              widget.outputPreview!,
              maxLines: _expanded ? 8 : 3,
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
