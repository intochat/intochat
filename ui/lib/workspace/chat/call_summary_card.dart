import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'chat_workspace_client.dart';

/// Structured Warm Ink & Paper call summary card (`DESIGN.md §13.5`).
///
/// Renders a compact `CardShell`-styled timeline entry for ended voice/video
/// calls: Lucide icon (`phone` / `video`), tabular duration, participant count,
/// collapsible `"Transcript (N lines)"` accordion, and `"Call again"` CTA.
/// Zero emoji, zero raw hex, zero italics.
class CallSummaryCard extends StatefulWidget {
  const CallSummaryCard({super.key, required this.summary, this.onCallAgain});

  final CallSummaryDto summary;
  final VoidCallback? onCallAgain;

  @override
  State<CallSummaryCard> createState() => _CallSummaryCardState();
}

class _CallSummaryCardState extends State<CallSummaryCard> {
  bool _expanded = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final summary = widget.summary;
    final lineCount = summary.transcript.length;
    final title = summary.isVideo ? 'Video call' : 'Voice call';
    final metaParts = <String>[
      summary.formattedDuration,
      if (summary.participantCount > 0)
        '${summary.participantCount} ${summary.participantCount == 1 ? 'participant' : 'participants'}',
    ];

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 520),
      child: Container(
        key: ValueKey('call-summary-card:${summary.callId}'),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.sm(c),
        ),
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            Row(
              children: [
                Container(
                  width: 34,
                  height: 34,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(UiRadius.sm),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(
                    summary.isVideo ? LucideIcons.video : LucideIcons.phone,
                    size: 16,
                    color: c.accent,
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text(
                        title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          14,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                      const SizedBox(height: 2),
                      Text(
                        metaParts.join(' · '),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.tabularStyle(12.5, color: c.textMuted),
                      ),
                    ],
                  ),
                ),
                if (summary.canCallAgain && widget.onCallAgain != null) ...[
                  const SizedBox(width: 10),
                  UiMixButton.preset(
                    key: ValueKey('call-again:${summary.callId}'),
                    label: 'Call again',
                    iconData: summary.isVideo
                        ? LucideIcons.video
                        : LucideIcons.phone,
                    style: UiMixButtonStyle.secondary,
                    compact: true,
                    onPressed: widget.onCallAgain,
                  ),
                ],
              ],
            ),
            if (summary.summaryText != null &&
                summary.summaryText!.trim().isNotEmpty) ...[
              const SizedBox(height: 10),
              Text(
                summary.summaryText!.trim(),
                style: UiType.textStyle(13.5, color: c.textBody, height: 1.45),
              ),
            ],
            if (summary.toolsUsed.isNotEmpty) ...[
              const SizedBox(height: 10),
              Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  for (final tool in summary.toolsUsed)
                    TagPill(
                      label: tool,
                      tone: TagTone.done,
                      icon: LucideIcons.check,
                    ),
                ],
              ),
            ],
            if (lineCount > 0) ...[
              const SizedBox(height: 10),
              Container(height: 1, color: c.borderHairline),
              const SizedBox(height: 8),
              InkWell(
                key: ValueKey('call-transcript-toggle:${summary.callId}'),
                onTap: () => setState(() => _expanded = !_expanded),
                borderRadius: BorderRadius.circular(UiRadius.sm),
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    vertical: 4,
                    horizontal: 2,
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.fileText, size: 14, color: c.textMuted),
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          'Transcript ($lineCount ${lineCount == 1 ? 'line' : 'lines'})',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.tabularStyle(
                            12.5,
                            weight: FontWeight.w600,
                            color: c.textBody,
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
              AnimatedSize(
                duration: UiMotion.effectiveDuration(context, tokens.base),
                curve: tokens.ease,
                alignment: Alignment.topCenter,
                child: _expanded
                    ? Padding(
                        padding: const EdgeInsets.only(top: 6),
                        child: Container(
                          key: ValueKey(
                            'call-transcript-body:${summary.callId}',
                          ),
                          padding: const EdgeInsets.all(10),
                          decoration: BoxDecoration(
                            color: c.surfaceSunk,
                            borderRadius: BorderRadius.circular(UiRadius.sm),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              for (
                                var i = 0;
                                i < summary.transcript.length;
                                i++
                              ) ...[
                                if (i > 0) const SizedBox(height: 6),
                                _TranscriptLineRow(line: summary.transcript[i]),
                              ],
                            ],
                          ),
                        ),
                      )
                    : const SizedBox.shrink(),
              ),
            ],
          ],
        ),
      ),
    );
  }
}

class _TranscriptLineRow extends StatelessWidget {
  const _TranscriptLineRow({required this.line});

  final CallTranscriptLineDto line;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 96),
          child: Text(
            '${line.speaker}:',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(
              12.5,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
        ),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            line.text,
            style: UiType.textStyle(12.5, color: c.textBody, height: 1.4),
          ),
        ),
      ],
    );
  }
}
