import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';

final class IcThinkingTraceCard extends StatefulWidget {
  const IcThinkingTraceCard({
    super.key,
    required this.text,
    this.isStreaming = false,
  });

  final String text;
  final bool isStreaming;

  @override
  State<IcThinkingTraceCard> createState() => _IcThinkingTraceCardState();
}

final class _IcThinkingTraceCardState extends State<IcThinkingTraceCard> {
  bool _expanded = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(
          color: widget.isStreaming
              ? t.colors.thinking.withValues(alpha: 0.45)
              : t.colors.border,
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          NakedButton(
            onPressed: () => setState(() => _expanded = !_expanded),
            builder: (_, _, _) => Padding(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: t.space.p8,
              ),
              child: Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(
                    name: 'brain',
                    size: 14,
                    color: widget.isStreaming
                        ? t.colors.thinking
                        : t.colors.inkMuted,
                  ),
                  Expanded(
                    child: Text(
                      widget.isStreaming ? 'Thinking…' : 'Reasoning trace',
                      style: t.type.caption.copyWith(
                        color: widget.isStreaming
                            ? t.colors.thinking
                            : t.colors.ink,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ),
                  IcIcon(
                    name: _expanded ? 'chevron-down' : 'chevron-right',
                    size: 14,
                  ),
                ],
              ),
            ),
          ),
          if (_expanded || widget.isStreaming)
            Padding(
              padding: EdgeInsets.fromLTRB(
                t.space.p12,
                0,
                t.space.p12,
                t.space.p10,
              ),
              child: Text(widget.text, style: t.type.monoSmall),
            ),
        ],
      ),
    );
  }
}

final class IcToolCallCard extends StatelessWidget {
  const IcToolCallCard({
    super.key,
    required this.toolName,
    required this.status,
    this.outputPreview,
  });

  final String toolName;
  final String status;
  final String? outputPreview;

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
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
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
              IcIcon(name: 'wrench', size: 14, color: t.colors.accent),
              Expanded(
                child: Text(
                  toolName,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.monoSmall.copyWith(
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
              style: t.type.monoSmall,
            ),
        ],
      ),
    );
  }
}
