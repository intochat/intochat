import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/button.dart';
import '../../primitives/display_primitives.dart';
import '../keys.dart';
import '../../theme/ui_colors.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_tokens.dart';

/// The app a card comes from, shown small at the top of the card.
class CardSource {
  const CardSource(this.name, this.icon);

  final String name;
  final Widget icon;
}

/// Alias for [CardShell].
typedef CardFrame = CardShell;

/// Frame shared by every inline card: radius 14, padding 18, hairline, shadow sm.
/// With keyboard focus: accent edge and ring. Docked in place of the composer
/// (see [PromptScope]): the composer's width and shadow.
class CardShell extends StatelessWidget {
  const CardShell({
    super.key,
    required this.source,
    required this.child,
    this.status,
    this.width = 560,
    this.showSourceHeader = true,
  });

  final CardSource source;
  final Widget child;

  /// Optional chip on the right of the source line.
  final Widget? status;
  final double width;
  final bool showSourceHeader;

  /// The box around a value being edited in place: accent edge and ring.
  static BoxDecoration editingDecoration(
    UiColors c, {
    double radius = UiRadius.xs,
  }) => BoxDecoration(
    color: c.surfaceCard,
    borderRadius: BorderRadius.circular(radius),
    border: Border.all(color: c.accent),
    boxShadow: [BoxShadow(color: c.ring, spreadRadius: 2)],
  );

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final focused = PromptKeys.maybeOf(context)?.focused ?? false;
    final docked = PromptScope.maybeOf(context)?.docked ?? false;
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: docked ? double.infinity : width),
      child: AnimatedContainer(
        duration: tokens.fast,
        padding: EdgeInsets.all(
          focused ? tokens.cardPad - 0.5 : tokens.cardPad,
        ),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(
            docked ? UiTokens.of(context).panel : UiTokens.of(context).card,
          ),
          border: Border.all(
            color: focused
                ? c.accent
                : (docked ? c.borderInput : c.borderHairline),
            width: focused ? 1.5 : 1,
          ),
          boxShadow: [
            if (focused) BoxShadow(color: c.ring, spreadRadius: docked ? 3 : 2),
            ...(docked ? UiShadows.lg(c) : UiShadows.sm(c)),
          ],
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (showSourceHeader) ...[
              Row(
                children: [
                  SizedBox(width: 16, height: 16, child: source.icon),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      source.name,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w600,
                        color: c.textMuted,
                      ),
                    ),
                  ),
                  if (status != null) ...[const SizedBox(width: 8), status!],
                ],
              ),
              const SizedBox(height: 12),
            ] else if (status != null) ...[
              Align(alignment: Alignment.centerRight, child: status!),
              const SizedBox(height: 8),
            ],
            child,
          ],
        ),
      ),
    );
  }
}

/// Small status pill.
class CardChip extends StatelessWidget {
  const CardChip({
    super.key,
    required this.label,
    required this.fg,
    required this.bg,
    this.icon,
  });

  final String label;
  final Color fg;
  final Color bg;
  final Widget? icon;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
    decoration: BoxDecoration(
      color: bg,
      borderRadius: BorderRadius.circular(UiTokens.of(context).pill),
    ),
    child: Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (icon != null) ...[icon!, const SizedBox(width: 5)],
        Text(
          label,
          style: UiType.textStyle(12, weight: FontWeight.w600, color: fg),
        ),
      ],
    ),
  );
}

enum ResultTone { done, rejected, error, neutral }

/// An answered card collapses to one line. Click it to see what was decided.
class CardResult extends StatefulWidget {
  const CardResult({
    super.key,
    required this.source,
    required this.text,
    required this.tone,
    this.detail,
    this.expanded,
    this.width = 560,
  });

  final CardSource source;
  final String text;
  final String? detail;
  final ResultTone tone;

  /// Read-only view of the card, shown when the line is opened.
  final Widget? expanded;
  final double width;

  @override
  State<CardResult> createState() => _CardResultState();
}

class _CardResultState extends State<CardResult> {
  bool _open = false;
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (icon, fg, bg) = switch (widget.tone) {
      ResultTone.done => (LucideIcons.check, c.done, c.doneBg),
      ResultTone.rejected => (LucideIcons.x, c.textMuted, c.surfaceSunk),
      ResultTone.error => (LucideIcons.triangleAlert, c.error, c.errorBg),
      ResultTone.neutral => (
        LucideIcons.circleCheck,
        c.textMuted,
        c.surfaceSunk,
      ),
    };
    final canOpen = widget.expanded != null;
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: widget.width),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Stop(
            onActivate: canOpen ? () => setState(() => _open = !_open) : null,
            builder: (context, v) => SelectionRing(
              on: v.selected,
              radius: UiTokens.of(context).input,
              child: MouseRegion(
                cursor: canOpen ? SystemMouseCursors.click : MouseCursor.defer,
                onEnter: (_) => setState(() => _hover = true),
                onExit: (_) => setState(() => _hover = false),
                child: GestureDetector(
                  onTap: canOpen ? () => setState(() => _open = !_open) : null,
                  child: AnimatedContainer(
                    duration: UiTokens.of(context).fast,
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).input,
                      ),
                      border: Border.all(
                        color: _hover && canOpen
                            ? c.borderInput
                            : c.borderHairline,
                      ),
                    ),
                    child: Row(
                      children: [
                        Container(
                          width: 22,
                          height: 22,
                          decoration: BoxDecoration(
                            color: bg,
                            shape: BoxShape.circle,
                          ),
                          child: Icon(icon, size: 13, color: fg),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text.rich(
                            TextSpan(
                              children: [
                                TextSpan(
                                  text: widget.text,
                                  style: UiType.textStyle(
                                    13,
                                    weight: FontWeight.w600,
                                    color: c.textStrong,
                                  ),
                                ),
                                if (widget.detail != null)
                                  TextSpan(
                                    text: '  ·  ${widget.detail}',
                                    style: UiType.textStyle(
                                      13,
                                      color: c.textMuted,
                                    ),
                                  ),
                              ],
                            ),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ),
                        const SizedBox(width: 8),
                        SizedBox(
                          width: 14,
                          height: 14,
                          child: widget.source.icon,
                        ),
                        if (canOpen) ...[
                          const SizedBox(width: 8),
                          Icon(
                            _open
                                ? LucideIcons.chevronUp
                                : LucideIcons.chevronDown,
                            size: 14,
                            color: c.textMuted,
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
          if (_open && widget.expanded != null) ...[
            const SizedBox(height: 8),
            widget.expanded!,
          ],
        ],
      ),
    );
  }
}

/// A line of text with a spinner, for "saving" and "loading" states.
class CardWorking extends StatelessWidget {
  const CardWorking({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      children: [
        WorkingSpinner(size: 15, color: c.textStrong),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            text,
            style: UiType.textStyle(
              13,
              weight: FontWeight.w500,
              color: c.textBody,
            ),
          ),
        ),
      ],
    );
  }
}

/// Error message with an optional Retry button.
class CardError extends StatelessWidget {
  const CardError({
    super.key,
    required this.text,
    this.onRetry,
    this.retryLabel = 'Try again',
  });

  final String text;
  final VoidCallback? onRetry;
  final String retryLabel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.errorBg,
        borderRadius: BorderRadius.circular(UiTokens.of(context).button),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.only(top: 1),
            child: Icon(LucideIcons.triangleAlert, size: 15, color: c.error),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              text,
              style: UiType.textStyle(13, color: c.textBody, height: 1.45),
            ),
          ),
          if (onRetry != null) ...[
            const SizedBox(width: 10),
            UiMixButton.preset(
              label: retryLabel,
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: onRetry,
            ),
          ],
        ],
      ),
    );
  }
}

/// Grey bars standing in for text while a card loads.
class Skeleton extends StatefulWidget {
  const Skeleton({super.key, required this.width, this.height = 12});

  final double width;
  final double height;

  @override
  State<Skeleton> createState() => _SkeletonState();
}

class _SkeletonState extends State<Skeleton>
    with SingleTickerProviderStateMixin {
  late final AnimationController _a = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 1100),
  )..repeat(reverse: true);

  @override
  void dispose() {
    _a.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final box = Container(
      width: widget.width,
      height: widget.height,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
      ),
    );
    if (MediaQuery.disableAnimationsOf(context)) return box;
    return FadeTransition(
      opacity: Tween(begin: 0.55, end: 1.0).animate(_a),
      child: box,
    );
  }
}
