import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Shared attachment chip used in both staged composer previews and sent
/// message bubbles across [ChatThreadView] and [ConversationView].
class UiAttachmentChip extends StatelessWidget {
  const UiAttachmentChip({
    super.key,
    required this.label,
    required this.icon,
    this.onRemove,
    this.compact = false,
  });

  factory UiAttachmentChip.fromKind({
    Key? key,
    required String kind,
    required String fileName,
    VoidCallback? onRemove,
    bool compact = false,
  }) {
    final normalized = kind.trim().toLowerCase();
    final isVoice = normalized == 'voice-note' || normalized == 'voicenote';
    final isImage = normalized == 'image';
    final icon = isVoice
        ? LucideIcons.mic
        : (isImage ? LucideIcons.image : LucideIcons.fileText);
    final label = isVoice && fileName.trim().isEmpty ? 'Voice note' : fileName;
    return UiAttachmentChip(
      key: key,
      label: label,
      icon: icon,
      onRemove: onRemove,
      compact: compact,
    );
  }

  final String label;
  final IconData icon;
  final VoidCallback? onRemove;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Container(
      padding: EdgeInsets.symmetric(horizontal: 10, vertical: compact ? 5 : 6),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(compact ? UiRadius.sm : t.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: compact ? 13 : 14, color: c.accent),
          const SizedBox(width: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 180),
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
          if (onRemove != null) ...[
            const SizedBox(width: 6),
            InkWell(
              onTap: onRemove,
              child: Icon(LucideIcons.x, size: 13, color: c.textMuted),
            ),
          ],
        ],
      ),
    );
  }
}

/// Shared Send / Stop submit button for chat composers.
///
/// When [onStop] is provided and [busy] is true, renders a Stop square button.
/// When [onStop] is null and [busy] is true, renders a [WorkingSpinner].
class UiComposerSubmitButton extends StatelessWidget {
  const UiComposerSubmitButton({
    super.key,
    required this.enabled,
    required this.busy,
    required this.onSend,
    this.onStop,
    this.submitLabel,
  });

  final bool enabled;
  final bool busy;
  final VoidCallback onSend;
  final VoidCallback? onStop;
  final String? submitLabel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final canStop = busy && onStop != null;
    final active = canStop || enabled;
    final customLabel =
        (!busy && submitLabel != null && submitLabel!.isNotEmpty)
        ? submitLabel
        : null;
    final tooltip = canStop ? 'Stop reply' : (customLabel ?? 'Send message');

    return Semantics(
      container: true,
      button: true,
      enabled: active,
      label: tooltip,
      child: Tooltip(
        message: tooltip,
        child: MouseRegion(
          cursor: active ? SystemMouseCursors.click : MouseCursor.defer,
          child: Opacity(
            opacity: (canStop || onStop != null) ? (active ? 1.0 : 0.45) : 1.0,
            child: InkWell(
              onTap: canStop ? onStop : (enabled ? onSend : null),
              borderRadius: BorderRadius.circular(t.button),
              child: AnimatedContainer(
                duration: UiMotion.effectiveDuration(context, t.fast),
                width: customLabel != null ? null : 38,
                height: 38,
                padding: customLabel != null
                    ? const EdgeInsets.symmetric(horizontal: 12)
                    : null,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: canStop
                      ? c.surfaceInk
                      : (active ? c.accent : c.surfaceSunk),
                  borderRadius: BorderRadius.circular(t.button),
                ),
                child: customLabel != null
                    ? Text(
                        customLabel,
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.onAccent,
                        ),
                      )
                    : canStop
                    ? Icon(LucideIcons.square, size: 14, color: c.onInk)
                    : busy
                    ? WorkingSpinner(size: 16, color: c.onAccent)
                    : Icon(
                        LucideIcons.arrowUp,
                        size: 18,
                        color: active ? c.onAccent : c.textSubtle,
                      ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Shared bottom dock container that centers the composer or docked prompt
/// inside a constrained reading column with either a soft gradient fade or a
/// hairline top divider.
class UiComposerDockSurface extends StatelessWidget {
  const UiComposerDockSurface({
    super.key,
    required this.child,
    this.contentKey,
    this.maxWidth = 760,
    this.padding = const EdgeInsets.fromLTRB(16, 10, 16, 14),
    this.gradientFade = true,
  });

  final Widget child;
  final Object? contentKey;
  final double maxWidth;
  final EdgeInsetsGeometry padding;
  final bool gradientFade;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final inner = contentKey != null
        ? UiFadeThroughTransition(contentKey: contentKey!, child: child)
        : child;
    return Container(
      padding: padding,
      decoration: gradientFade
          ? BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [c.surfacePage.withValues(alpha: 0), c.surfacePage],
                stops: const [0.0, 0.35],
              ),
            )
          : BoxDecoration(
              color: c.surfacePage,
              border: Border(
                top: BorderSide(color: c.borderHairline, width: 0.5),
              ),
            ),
      child: Align(
        alignment: Alignment.bottomCenter,
        heightFactor: 1.0,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: maxWidth),
          child: inner,
        ),
      ),
    );
  }
}
