import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcTurnActivityStep {
  const IcTurnActivityStep({
    required this.label,
    required this.status,
    this.argumentsJson,
    this.outputPreview,
  });

  final String label, status;
  final String? argumentsJson, outputPreview;
}

final class IcTurnActivity extends StatefulWidget {
  const IcTurnActivity({
    super.key,
    this.thinkingText,
    this.thinkingDurationMs,
    this.steps = const [],
    this.isStreaming = false,
  });

  final String? thinkingText;
  final int? thinkingDurationMs;
  final List<IcTurnActivityStep> steps;
  final bool isStreaming;

  @override
  State<IcTurnActivity> createState() => _IcTurnActivityState();
}

final class _IcTurnActivityState extends State<IcTurnActivity> {
  bool _expanded = false;
  int? _expandedStepIndex;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final summary = _buildSummary();
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p6,
      children: [
        NakedButton(
          onPressed: () => setState(() => _expanded = !_expanded),
          builder: (_, _, _) => Row(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p6,
            children: [
              IcIcon(
                name: widget.isStreaming
                    ? 'loader'
                    : _expanded
                    ? 'chevron-down'
                    : 'chevron-right',
                size: 13,
                color: t.colors.inkMuted,
              ),
              Text(
                summary,
                style: t.type.caption.copyWith(color: t.colors.inkMuted),
              ),
            ],
          ),
        ),
        if (_expanded)
          Container(
            padding: EdgeInsets.all(t.space.p10),
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.button),
              border: Border.all(color: t.colors.border),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                if (widget.thinkingText != null &&
                    widget.thinkingText!.trim().isNotEmpty)
                  Text(
                    widget.thinkingText!.trim(),
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                for (var i = 0; i < widget.steps.length; i++)
                  _buildStepRow(t, i, widget.steps[i]),
              ],
            ),
          ),
      ],
    );
  }

  Widget _buildStepRow(IcThemeData t, int idx, IcTurnActivityStep step) {
    final isOpen = _expandedStepIndex == idx;
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 4,
      children: [
        NakedButton(
          onPressed: () =>
              setState(() => _expandedStepIndex = isOpen ? null : idx),
          builder: (_, _, _) => Row(
            spacing: t.space.p6,
            children: [
              IcIcon(
                name: step.status == 'failed' ? 'x-circle' : 'check-circle',
                size: 13,
                color: step.status == 'failed' ? t.colors.fault : t.colors.done,
              ),
              Expanded(
                child: Text(
                  step.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.captionStrong,
                ),
              ),
            ],
          ),
        ),
        if (isOpen &&
            step.outputPreview != null &&
            step.outputPreview!.isNotEmpty)
          Text(
            step.outputPreview!,
            maxLines: 6,
            overflow: TextOverflow.ellipsis,
            style: t.type.code.copyWith(color: t.colors.inkMuted),
          ),
      ],
    );
  }

  String _buildSummary() {
    if (widget.isStreaming) {
      if (widget.steps.isNotEmpty) {
        return '${widget.steps.last.label}…';
      }
      return 'Thinking…';
    }
    final parts = <String>[];
    if (widget.thinkingDurationMs != null && widget.thinkingDurationMs! > 0) {
      final sec = (widget.thinkingDurationMs! / 1000.0).toStringAsFixed(1);
      parts.add('Thought for ${sec}s');
    } else if (widget.thinkingText != null &&
        widget.thinkingText!.trim().isNotEmpty) {
      parts.add('Thought');
    }
    if (widget.steps.isNotEmpty) {
      final n = widget.steps.length;
      parts.add('Used $n ${n == 1 ? 'tool' : 'tools'}');
    }
    return parts.isEmpty ? 'Activity' : parts.join(' · ');
  }
}
