import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Collapsible reasoning drawer ("Thought for 1.4s · Show reasoning") rendering
/// strictly structured reasoning text without leaking raw `<think>` tags.
final class IcThinkingDrawer extends StatefulWidget {
  const IcThinkingDrawer({
    super.key,
    required this.text,
    this.durationLabel,
    this.isStreaming = false,
    this.initiallyExpanded = false,
    this.onToggled,
  });

  final String text;
  final String? durationLabel;
  final bool isStreaming;
  final bool initiallyExpanded;
  final ValueChanged<bool>? onToggled;

  @override
  State<IcThinkingDrawer> createState() => _IcThinkingDrawerState();
}

final class _IcThinkingDrawerState extends State<IcThinkingDrawer> {
  late bool _expanded = widget.initiallyExpanded;

  void _toggle() {
    setState(() => _expanded = !_expanded);
    widget.onToggled?.call(_expanded);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final open = _expanded || widget.isStreaming;
    final cleanText = widget.text
        .replaceAll('<think>', '')
        .replaceAll('</think>', '')
        .trim();
    final summary = widget.isStreaming
        ? 'Thinking…'
        : widget.durationLabel != null && widget.durationLabel!.isNotEmpty
        ? 'Thought for ${widget.durationLabel} · ${open ? 'Hide reasoning' : 'Show reasoning'}'
        : (open ? 'Hide reasoning' : 'Show reasoning');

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
            semanticLabel: 'chat/thinking-drawer:toggle',
            onPressed: _toggle,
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
                    summary,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.captionStrong.copyWith(
                      color: widget.isStreaming
                          ? t.colors.thinking
                          : t.colors.inkMuted,
                    ),
                  ),
                ),
                if (widget.isStreaming)
                  const IcStatusPill(
                    label: 'Reasoning',
                    tone: IcStatusTone.thinking,
                  ),
              ],
            ),
          ),
          if (open && cleanText.isNotEmpty)
            Text(
              cleanText,
              style: t.type.codeInline.copyWith(
                fontSize: 11.5,
                color: t.colors.inkMuted,
              ),
            ),
        ],
      ),
    );
  }
}
