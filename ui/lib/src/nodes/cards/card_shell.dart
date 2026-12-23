import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/prompt_keys.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_shadows.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

part 'card_shell_states.dart';

class CardSource {
  const CardSource(this.name, this.icon);

  final String name;
  final Widget icon;
}

typedef CardFrame = CardShell;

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

  final Widget? status;
  final double width;
  final bool showSourceHeader;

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
