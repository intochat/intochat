import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/patterns/patterns.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

/// P4.1 Apple-minimalist dark utility card (`#2a2a2c`, `18px` radius) shown
/// when a local model stalls or times out, offering 1-click failover to Free
/// Spark (`#0066cc`), Retry, and a collapsed Details disclosure.
class ChatStallRecoveryCard extends StatefulWidget {
  const ChatStallRecoveryCard({
    super.key,
    required this.error,
    this.onSwitchToSpark,
    this.onRetry,
  });

  final ErrorLineNode error;
  final VoidCallback? onSwitchToSpark;
  final VoidCallback? onRetry;

  @override
  State<ChatStallRecoveryCard> createState() => _ChatStallRecoveryCardState();
}

class _ChatStallRecoveryCardState extends State<ChatStallRecoveryCard> {
  static final Color _cardBg = UiColors.linearCarbonDark.elevated;
  static final Color _sparkBlue = UiColors.linearCarbonDark.accent;
  static final Color _cardBorder = Colors.white.withValues(alpha: 0.15);
  static final Color _secondaryBg = Colors.white.withValues(alpha: 0.10);
  static final Color _titleInk = UiColors.linearCarbonDark.strong;
  static final Color _mutedInk = UiColors.linearCarbonDark.muted;

  bool _detailsOpen = false;

  @override
  Widget build(BuildContext context) {
    final detailText = [
      if (widget.error.what.trim().isNotEmpty) widget.error.what.trim(),
      if (widget.error.detail != null && widget.error.detail!.trim().isNotEmpty)
        widget.error.detail!.trim(),
    ].join('\n');

    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: _cardBg,
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: _cardBorder),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Row(
            children: [
              Icon(LucideIcons.clockAlert, size: 16, color: _mutedInk),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  'Local model took too long',
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: _titleInk,
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              if (widget.onSwitchToSpark != null)
                Semantics(
                  button: true,
                  label: 'Switch to Free Spark',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-switch-to-spark'),
                      onTap: widget.onSwitchToSpark,
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 8,
                        ),
                        decoration: BoxDecoration(
                          color: _sparkBlue,
                          borderRadius: BorderRadius.circular(980),
                        ),
                        child: Text(
                          'Switch to Free Spark',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w600,
                            color: Colors.white,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              if (widget.onRetry != null)
                Semantics(
                  button: true,
                  label: 'Retry',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-retry'),
                      onTap: widget.onRetry,
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 8,
                        ),
                        decoration: BoxDecoration(
                          color: _secondaryBg,
                          borderRadius: BorderRadius.circular(980),
                        ),
                        child: Text(
                          'Retry',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w500,
                            color: _titleInk,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              if (detailText.isNotEmpty)
                Semantics(
                  button: true,
                  expanded: _detailsOpen,
                  label: 'Details',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-details-toggle'),
                      onTap: () => setState(() => _detailsOpen = !_detailsOpen),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 6,
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text(
                              'Details',
                              style: UiType.textStyle(
                                12,
                                weight: FontWeight.w500,
                                color: _mutedInk,
                              ),
                            ),
                            const SizedBox(width: 4),
                            Icon(
                              _detailsOpen
                                  ? LucideIcons.chevronUp
                                  : LucideIcons.chevronDown,
                              size: 13,
                              color: _mutedInk,
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
            ],
          ),
          if (_detailsOpen && detailText.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              key: const ValueKey('stall-details-body'),
              width: double.infinity,
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: UiColors.linearCarbonDark.page,
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: _cardBorder),
              ),
              child: SelectableText(
                detailText,
                style: UiType.tabularStyle(11.5, color: _mutedInk),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

/// P4.4 Quiet inline actions on a compounded GI reply (`Learned · 0 tokens`):
/// - "Do it differently" (`#2997ff`) -> 1-turn `-1.0f` inhibition + LLM re-run
/// - "Export skill" (`#2997ff`) -> 1-click open `CreatorApp` pre-filled with
///   the crystallized `.intochatskill` bundle
class ChatGiReceiptInlineActions extends StatelessWidget {
  const ChatGiReceiptInlineActions({
    super.key,
    required this.messageId,
    required this.receipt,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  final String messageId;
  final UiGiTurnReceipt receipt;
  final VoidCallback? onInhibitAndRetry;
  final VoidCallback? onExportSkill;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final summaryLabel = receipt.usedSystemOneFastPath
        ? 'Learned · 0 tokens'
        : 'Learned · ${receipt.estimatedTokensOffloaded} tokens offloaded';

    return Wrap(
      key: ValueKey('gi-receipt-actions:$messageId'),
      spacing: 12,
      runSpacing: 6,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        Text(summaryLabel, style: UiType.textStyle(12, color: c.textMuted)),
        if (onInhibitAndRetry != null)
          Semantics(
            button: true,
            label: 'Do it differently',
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: ValueKey('gi-receipt-inhibit:$messageId'),
                onTap: onInhibitAndRetry,
                child: Text(
                  'Do it differently',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.accent,
                  ),
                ),
              ),
            ),
          ),
        if (onExportSkill != null)
          Semantics(
            button: true,
            label: 'Export skill',
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: ValueKey('gi-receipt-export:$messageId'),
                onTap: onExportSkill,
                child: Text(
                  'Export skill',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.accent,
                  ),
                ),
              ),
            ),
          ),
      ],
    );
  }
}
