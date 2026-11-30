// Ported from the design prototype (E:\intochat\design, packages/ui). Copied, not depended on.
import 'package:flutter/widgets.dart';

import '../../primitives/display_primitives.dart';

import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/ui_colors.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import '../keys.dart';

/// Focused composer surface (`DESIGN.md §13.3` / `§14.8`): `UiRadius.panel`,
/// `surfaceCard`, `accent` border and `ring` spread shadow while focused.
class UiComposerFrame extends StatelessWidget {
  const UiComposerFrame({
    super.key,
    required this.focused,
    required this.child,
    this.padding = const EdgeInsets.all(8),
  });

  final bool focused;
  final Widget child;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return AnimatedContainer(
      duration: UiMotionTokens.fast,
      padding: padding,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.panel),
        border: Border.all(
          color: focused ? c.accent : c.borderInput,
          width: focused ? 1.5 : 1,
        ),
        boxShadow: [
          if (focused) BoxShadow(color: c.ring, spreadRadius: 3),
          ...UiShadows.lg(c),
        ],
      ),
      child: child,
    );
  }
}

/// One-line banner above the composer (`DESIGN.md §14.8`):
/// - Waiting prompt set aside ("↑ to answer" in `accentTint`), or
/// - Running job that can be stopped ("Esc to stop" with a spinner).
class UiPromptWaitingBanner extends StatelessWidget {
  const UiPromptWaitingBanner({
    super.key,
    required this.text,
    required this.onTap,
    this.keyHint = '↑ to answer',
    this.icon = LucideIcons.hand,
    this.working = false,
  });

  final String text;
  final String keyHint;
  final VoidCallback onTap;
  final IconData icon;
  final bool working;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: GestureDetector(
          onTap: onTap,
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            decoration: BoxDecoration(
              color: working ? c.surfaceCard : c.accentTint,
              borderRadius: BorderRadius.circular(UiRadius.button),
              border: Border.all(
                color: working
                    ? c.borderHairline
                    : c.accent.withValues(alpha: 0.45),
              ),
            ),
            child: Row(
              children: [
                if (working)
                  WorkingSpinner(size: 13, color: c.textBody)
                else
                  Icon(icon, size: 14, color: c.accent),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    text,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                const SizedBox(width: 10),
                Text(
                  keyHint,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: working ? c.textMuted : c.accent,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// Shared `DESIGN.md §14.8` docked-prompt + waiting-banner + composer engine.
///
/// When [dockedPrompt] is non-null, it replaces the composer and is wrapped in
/// [PromptScope] (`docked: true`) and [PromptKeys]. Otherwise, renders
/// [aboveComposer], optional [banner], and [composer] inside a [UiComposerFrame].
class UiDockedPromptComposer extends StatelessWidget {
  const UiDockedPromptComposer({
    super.key,
    required this.composer,
    required this.composerFocused,
    this.dockedPrompt,
    this.dockedKey,
    this.dockFocusNode,
    this.dockAutofocus = false,
    this.dockedSemanticLabel,
    this.onChatAboutDocked,
    this.maxDockedHeight,
    this.banner,
    this.aboveComposer = const [],
    this.composerPadding = const EdgeInsets.all(8),
  });

  /// The card standing in for the composer while awaiting a decision.
  final Widget? dockedPrompt;

  /// Optional identity key for the docked [PromptKeys] scope.
  final Key? dockedKey;

  /// Focus node owned by the host for the docked prompt.
  final FocusNode? dockFocusNode;
  final bool dockAutofocus;

  /// Accessibility announcement when the prompt is docked.
  final String? dockedSemanticLabel;

  /// "Chat about this" callback wired into [PromptScope.onChat].
  final VoidCallback? onChatAboutDocked;

  /// Optional max height constraint for a scrollable docked prompt.
  final double? maxDockedHeight;

  /// Optional banner above the composer (typically [UiPromptWaitingBanner]).
  final Widget? banner;

  /// Additional widgets above the banner/composer (pickers, settled results).
  final List<Widget> aboveComposer;

  /// Whether the composer text field currently has focus.
  final bool composerFocused;

  /// Inner padding of the [UiComposerFrame].
  final EdgeInsetsGeometry composerPadding;

  /// The composer content placed inside [UiComposerFrame].
  final Widget composer;

  @override
  Widget build(BuildContext context) {
    if (dockedPrompt != null) {
      Widget body = PromptScope(
        docked: true,
        onChat: onChatAboutDocked,
        child: PromptKeys(
          key: dockedKey,
          focusNode: dockFocusNode,
          autofocus: dockAutofocus,
          child: dockedPrompt!,
        ),
      );
      if (dockedSemanticLabel != null) {
        body = Semantics(
          liveRegion: true,
          label: dockedSemanticLabel,
          child: body,
        );
      }
      if (maxDockedHeight != null) {
        body = ConstrainedBox(
          constraints: BoxConstraints(maxHeight: maxDockedHeight!),
          child: SingleChildScrollView(child: body),
        );
      }
      return body;
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        ...aboveComposer,
        ?banner,
        UiComposerFrame(
          focused: composerFocused,
          padding: composerPadding,
          child: composer,
        ),
      ],
    );
  }
}
