// Ported from the design prototype (E:\intochat\design, apps/os chat/conversation.dart). Copied, not depended on.
import 'package:flutter/material.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/ui_colors.dart';
import '../../theme/wire_node_values.dart' show UiNodeTone;
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import '../../primitives/breakpoints.dart';
import '../../primitives/display_primitives.dart';
import 'controls.dart';
import 'ui_avatar.dart';

/// The conversation column is 760 wide; Ino's text 680 (DESIGN.md §13.3).
const double kUiConversationColumn = 760;
const double kUiAssistantTextWidth = 680;

/// Centres a message in the 760 px column; 28 between messages (14 above and below).
class UiMessageFrame extends StatelessWidget {
  const UiMessageFrame({super.key, required this.isMine, required this.child});

  final bool isMine;
  final Widget child;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 14),
    child: Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: kUiConversationColumn),
        child: Align(
          alignment: isMine ? Alignment.centerRight : Alignment.centerLeft,
          child: child,
        ),
      ),
    ),
  );
}

/// The person's own message: an ink bubble (paper in dark), radius 18 with 6
/// on the speaker's corner, at most 78% of the column.
class UiUserBubble extends StatelessWidget {
  const UiUserBubble({super.key, required this.child});

  final Widget child;

  /// The text style a bubble's text uses.
  static TextStyle textStyleOf(BuildContext context) {
    final c = UiColors.of(context);
    return UiType.textStyle(
      14,
      color: c.isDark ? c.surfacePage : c.onInk,
      height: 1.5,
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return LayoutBuilder(
      builder: (context, box) => ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 560,
        ),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
          decoration: BoxDecoration(
            color: c.isDark ? c.textStrong : c.surfaceInk,
            borderRadius: const BorderRadius.only(
              topLeft: Radius.circular(UiRadius.bubble),
              topRight: Radius.circular(UiRadius.bubble),
              bottomLeft: Radius.circular(UiRadius.bubble),
              bottomRight: Radius.circular(6),
            ),
          ),
          child: DefaultTextStyle.merge(
            style: textStyleOf(context),
            child: child,
          ),
        ),
      ),
    );
  }
}

/// One hover action under a reply (Copy, Retry).
class UiMessageAction {
  const UiMessageAction({
    required this.icon,
    required this.hint,
    required this.onTap,
    this.key,
  });

  final IconData icon;
  final String hint;
  final VoidCallback onTap;
  final Key? key;
}

/// Ino's reply: no bubble. The text (14/1.6, at most 680 wide), then a 28 px
/// line with the model's name in muted 12 and the actions at the right, shown
/// on hover.
class UiAssistantMessage extends StatefulWidget {
  const UiAssistantMessage({
    super.key,
    required this.body,
    this.above = const [],
    this.below = const [],
    this.model,
    this.modelIcon,
    this.modelKey,
    this.actions = const [],
    this.keepActionsVisible = false,
  });

  final Widget body;

  /// What comes before the text (the folded tool line).
  final List<Widget> above;

  /// What comes after it (cards, attachments, an error line).
  final List<Widget> below;
  final String? model;

  /// The provider's mark before the model's name.
  final Widget? modelIcon;
  final Key? modelKey;
  final List<UiMessageAction> actions;
  final bool keepActionsVisible;

  /// The text style a reply's text uses.
  static TextStyle textStyleOf(BuildContext context) =>
      UiType.textStyle(14, color: UiColors.of(context).textBody, height: 1.6);

  @override
  State<UiAssistantMessage> createState() => _UiAssistantMessageState();
}

class _UiAssistantMessageState extends State<UiAssistantMessage> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final touch = MediaQuery.sizeOf(context).width < UiBreakpoints.compact;
    final model = widget.model?.trim();
    final showFooter =
        (model != null && model.isNotEmpty) || widget.actions.isNotEmpty;
    return MouseRegion(
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: kUiAssistantTextWidth),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            for (final w in widget.above) ...[w, const SizedBox(height: 8)],
            DefaultTextStyle.merge(
              style: UiAssistantMessage.textStyleOf(context),
              child: widget.body,
            ),
            for (final w in widget.below) ...[const SizedBox(height: 10), w],
            if (showFooter) ...[
              const SizedBox(height: 6),
              SizedBox(
                height: 28,
                child: Row(
                  children: [
                    if (model != null && model.isNotEmpty)
                      Flexible(
                        child: Row(
                          key: widget.modelKey,
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            if (widget.modelIcon != null) ...[
                              widget.modelIcon!,
                              const SizedBox(width: 6),
                            ],
                            Flexible(
                              child: Text(
                                model,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: UiType.textStyle(12, color: c.textMuted),
                              ),
                            ),
                          ],
                        ),
                      ),
                    const Spacer(),
                    AnimatedOpacity(
                      duration: UiMotionTokens.fast,
                      opacity: touch || _hover || widget.keepActionsVisible
                          ? 1
                          : 0,
                      // Faded until hover, but still reachable by keyboard and screen readers.
                      alwaysIncludeSemantics: true,
                      child: Row(
                        children: [
                          for (final a in widget.actions)
                            UiIconBtn(
                              key: a.key,
                              icon: a.icon,
                              hint: a.hint,
                              iconSize: 14,
                              onTap: a.onTap,
                            ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ],
        ),
      ),
    );
  }
}

/// A conversation's header: 52 px, the thread's face and name, a status word
/// with its icon (never a coloured dot), and icon actions at the right.
class UiThreadHeader extends StatelessWidget {
  const UiThreadHeader({
    super.key,
    required this.title,
    required this.leading,
    this.status,
    this.statusIcon,
    this.actions = const [],
  });

  final String title;
  final Widget leading;
  final String? status;
  final IconData? statusIcon;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = this.status?.trim();
    return Container(
      height: 52,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      decoration: BoxDecoration(
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          leading,
          const SizedBox(width: 10),
          Expanded(
            child: Row(
              children: [
                Flexible(
                  child: Text(
                    title,
                    key: const ValueKey('thread-header-title'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                if (status != null && status.isNotEmpty) ...[
                  const SizedBox(width: 8),
                  if (statusIcon != null) ...[
                    Icon(statusIcon, size: 13, color: c.textMuted),
                    const SizedBox(width: 4),
                  ],
                  Flexible(
                    child: Text(
                      status,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  ),
                ],
              ],
            ),
          ),
          ...actions,
        ],
      ),
    );
  }
}

/// The icon and colour a status tone draws with (DESIGN.md §1.6: the tone picks
/// the icon, never a coloured dot).
(IconData, Color) uiStatusLook(UiNodeTone tone, UiColors c) => switch (tone) {
  UiNodeTone.done => (LucideIcons.circleCheck, c.done),
  UiNodeTone.working => (LucideIcons.loaderCircle, c.working),
  UiNodeTone.error => (LucideIcons.circleAlert, c.error),
  UiNodeTone.accent => (LucideIcons.hand, c.accent),
  UiNodeTone.neutral => (LucideIcons.circleDashed, c.textMuted),
};

/// Icon + word for a status (DESIGN.md §1.6); the tone picks the icon.
class UiStatusWord extends StatelessWidget {
  const UiStatusWord({
    super.key,
    required this.tone,
    required this.label,
    this.size = 12.5,
  });

  final UiNodeTone tone;
  final String label;
  final double size;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (icon, color) = uiStatusLook(tone, c);
    return Semantics(
      label: label,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (tone == UiNodeTone.working)
            WorkingSpinner(size: size, color: color)
          else
            Icon(icon, size: size + 0.5, color: color),
          const SizedBox(width: 6),
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                size,
                weight: FontWeight.w500,
                color: color,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Shared Warm Ink & Paper Markdown body for assistant replies across SDUI and
/// headless Chat threads.
class UiAssistantMarkdown extends StatelessWidget {
  const UiAssistantMarkdown(this.text, {super.key});

  final String text;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    return GptMarkdownTheme(
      gptThemeData: GptMarkdownThemeData(
        brightness: Theme.of(context).brightness,
        h1: textTheme.headlineSmall?.copyWith(
          color: c.textStrong,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h2: textTheme.titleLarge?.copyWith(
          color: c.textStrong,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h3: textTheme.titleMedium?.copyWith(
          color: c.textStrong,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        h4: textTheme.titleSmall?.copyWith(
          color: c.textStrong,
          fontFamily: 'Inter',
          fontWeight: FontWeight.w600,
        ),
        hrLineColor: c.borderHairline,
        highlightColor: c.surfaceSunk,
      ),
      child: GptMarkdown(text, style: UiAssistantMessage.textStyleOf(context)),
    );
  }
}

/// Other human participant's message in a DM or shared room: initials avatar,
/// speaker label, `surfaceCard` bubble, and optional cards below.
class UiPeerMessageBubble extends StatelessWidget {
  const UiPeerMessageBubble({
    super.key,
    required this.senderName,
    this.senderAvatarUrl,
    this.body,
    this.below = const [],
    this.avatarKey,
    this.speakerKey,
    this.bubbleKey,
    this.bubbleWrapper,
  });

  final String senderName;
  final String? senderAvatarUrl;
  final Widget? body;
  final List<Widget> below;
  final Key? avatarKey;
  final Key? speakerKey;
  final Key? bubbleKey;
  final Widget Function(Widget bubble)? bubbleWrapper;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    Widget? bubble;
    if (body != null) {
      bubble = Container(
        key: bubbleKey,
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          border: Border.all(color: c.borderHairline),
          borderRadius: BorderRadius.only(
            topLeft: Radius.circular(tokens.bubble),
            topRight: Radius.circular(tokens.bubble),
            bottomRight: Radius.circular(tokens.bubble),
            bottomLeft: const Radius.circular(6),
          ),
        ),
        child: DefaultTextStyle.merge(
          style: UiType.textStyle(14, color: c.textStrong, height: 1.48),
          child: body!,
        ),
      );
      if (bubbleWrapper != null) {
        bubble = bubbleWrapper!(bubble);
      }
    }

    return LayoutBuilder(
      builder: (context, box) => ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 560,
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.only(top: 18, right: 10),
              child: UiAvatar(
                key: avatarKey,
                name: senderName,
                imageUrl: senderAvatarUrl,
                size: 28,
              ),
            ),
            Flexible(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  if (senderName.isNotEmpty)
                    Padding(
                      padding: const EdgeInsets.only(left: 2, bottom: 4),
                      child: Text(
                        senderName,
                        key: speakerKey,
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.textMuted,
                        ),
                      ),
                    ),
                  ?bubble,
                  if (below.isNotEmpty) ...[
                    if (bubble != null) const SizedBox(height: 8),
                    for (var i = 0; i < below.length; i++) ...[
                      if (i > 0) const SizedBox(height: 8),
                      below[i],
                    ],
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
