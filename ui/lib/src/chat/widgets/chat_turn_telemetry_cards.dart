import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

class ThinkingTraceCard extends StatefulWidget {
  const ThinkingTraceCard({
    super.key,
    required this.text,
    this.isStreaming = false,
  });

  final String text;
  final bool isStreaming;

  @override
  State<ThinkingTraceCard> createState() => _ThinkingTraceCardState();
}

class _ThinkingTraceCardState extends State<ThinkingTraceCard> {
  bool _expanded = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    if (widget.text.trim().isEmpty) return const SizedBox.shrink();
    return Container(
      margin: const EdgeInsets.only(bottom: 8),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: c.textMuted.withValues(alpha: 0.25)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          InkWell(
            onTap: () => setState(() => _expanded = !_expanded),
            borderRadius: BorderRadius.circular(10),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              child: Row(
                children: [
                  Icon(LucideIcons.brain, size: 14, color: c.accent),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      widget.isStreaming ? 'Thinking…' : 'Thought process',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: c.textMuted,
                      ),
                    ),
                  ),
                  Icon(
                    _expanded
                        ? LucideIcons.chevronUp
                        : LucideIcons.chevronDown,
                    size: 14,
                    color: c.textMuted,
                  ),
                ],
              ),
            ),
          ),
          if (_expanded)
            Padding(
              padding: const EdgeInsets.fromLTRB(12, 0, 12, 10),
              child: SelectableText(
                widget.text,
                style: UiType.textStyle(12.5, color: c.textMuted, height: 1.45),
              ),
            ),
        ],
      ),
    );
  }
}

class ToolCallCard extends StatelessWidget {
  const ToolCallCard({
    super.key,
    required this.toolName,
    required this.status,
    this.outputPreview,
    this.onApprove,
    this.onReject,
  });

  final String toolName;
  final String status;
  final String? outputPreview;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isRunning = status == 'running';
    final isApproval = status == 'approval_required';
    final isFailed = status == 'failed';
    final icon = isFailed
        ? LucideIcons.circleAlert
        : isApproval
        ? LucideIcons.shieldAlert
        : isRunning
        ? LucideIcons.loader
        : LucideIcons.check;

    return Container(
      margin: const EdgeInsets.only(bottom: 6),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: c.textMuted.withValues(alpha: 0.25)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Icon(
                icon,
                size: 14,
                color: isFailed ? c.error : c.accent,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  toolName,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              Text(
                status,
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
          if (outputPreview != null && outputPreview!.trim().isNotEmpty) ...[
            const SizedBox(height: 4),
            Text(
              outputPreview!,
              maxLines: 3,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          ],
          if (isApproval && (onApprove != null || onReject != null)) ...[
            const SizedBox(height: 8),
            Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (onApprove != null)
                  FilledButton(
                    onPressed: onApprove,
                    child: const Text('Approve'),
                  ),
                if (onApprove != null && onReject != null)
                  const SizedBox(width: 8),
                if (onReject != null)
                  OutlinedButton(
                    onPressed: onReject,
                    child: const Text('Deny'),
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }
}
