import 'package:flutter/material.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Shared centered reading-column wrapper for message timelines.
class UiCenteredTimelineColumn extends StatelessWidget {
  const UiCenteredTimelineColumn({
    super.key,
    required this.child,
    this.maxWidth = 760,
  });

  final Widget child;
  final double maxWidth;

  @override
  Widget build(BuildContext context) => Center(
    child: ConstrainedBox(
      constraints: BoxConstraints(maxWidth: maxWidth),
      child: child,
    ),
  );
}

/// Shared centered pill for system notices inside a chat timeline.
class UiSystemNoticePill extends StatelessWidget {
  const UiSystemNoticePill({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Center(
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.pill),
          border: Border.all(color: c.borderHairline),
        ),
        child: Text(
          text,
          style: UiType.textStyle(12, color: c.textMuted),
        ),
      ),
    );
  }
}

/// Shared "Ino is thinking…" indicator bubble for active assistant turns.
class UiThinkingBubble extends StatelessWidget {
  const UiThinkingBubble({
    super.key,
    this.label = 'Ino is thinking…',
  });

  final String label;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Align(
      alignment: Alignment.centerLeft,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: const BorderRadius.only(
            topLeft: Radius.circular(UiRadius.bubble),
            topRight: Radius.circular(UiRadius.bubble),
            bottomRight: Radius.circular(UiRadius.bubble),
            bottomLeft: Radius.circular(6),
          ),
          border: Border.all(color: c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            UiLottie(
              asset: 'assets/lottie/ino_thinking.json',
              width: 22,
              height: 22,
              fallbackIcon: 'sparkles',
              fallbackColor: c.accent,
            ),
            const SizedBox(width: 8),
            Text(
              label,
              style: UiType.textStyle(
                13.5,
                weight: FontWeight.w500,
                color: c.textMuted,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Shared typing indicator row for multi-participant chats.
class UiTypingIndicator extends StatelessWidget {
  const UiTypingIndicator({super.key, required this.names});

  final List<String> names;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(top: 4),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          WorkingSpinner(size: 12, color: c.textMuted),
          const SizedBox(width: 6),
          Text(
            '${names.join(', ')} typing…',
            style: UiType.textStyle(12.5, color: c.textMuted),
          ),
        ],
      ),
    );
  }
}

/// Shared inline error callout rendered beneath an assistant reply.
class UiInlineErrorBanner extends StatelessWidget {
  const UiInlineErrorBanner({super.key, required this.message});

  final String message;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: c.errorBg,
        borderRadius: BorderRadius.circular(UiRadius.sm),
        border: Border.all(color: c.error.withValues(alpha: 0.35)),
      ),
      child: Text(
        message,
        maxLines: 3,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(12.5, color: c.error, height: 1.35),
      ),
    );
  }
}

/// Shared wrapping row for attachment chips (staged in composer or rendered
/// above a message bubble).
class UiAttachmentChipWrap extends StatelessWidget {
  const UiAttachmentChipWrap({
    super.key,
    required this.children,
    this.alignment = WrapAlignment.start,
    this.spacing = 6,
  });

  final List<Widget> children;
  final WrapAlignment alignment;
  final double spacing;

  @override
  Widget build(BuildContext context) => Wrap(
    spacing: spacing,
    runSpacing: 6,
    alignment: alignment,
    children: children,
  );
}
