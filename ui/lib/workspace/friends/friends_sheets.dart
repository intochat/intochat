import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/primitives/feedback/friendly_error_banner.dart';
import '../../src/primitives/media/ui_avatar.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'friends_client.dart';
import 'friends_controller.dart';

part 'friends_sheets_add.dart';
part 'friends_sheets_share.dart';

Widget _sheetFrame(
  BuildContext context, {
  required Key sheetKey,
  required String title,
  String? subtitle,
  required Widget body,
  required List<Widget> actions,
  double maxWidth = 520,
}) {
  final c = UiColors.of(context);
  final tokens = UiTokens.of(context);
  return Center(
    child: Padding(
      padding: const EdgeInsets.all(20),
      child: Container(
        key: sheetKey,
        constraints: BoxConstraints(maxWidth: maxWidth, maxHeight: 540),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.panel),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.xl(c),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 18, 16, 12),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Text(
                          title,
                          style: UiType.displayStyle(
                            20,
                            weight: FontWeight.w700,
                            color: c.textStrong,
                          ),
                        ),
                        if (subtitle != null && subtitle.isNotEmpty) ...[
                          const SizedBox(height: 4),
                          Text(
                            subtitle,
                            style: UiType.textStyle(
                              13,
                              color: c.textMuted,
                              height: 1.4,
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                  UiMixIconButton(
                    key: const ValueKey('friends-sheet-close'),
                    icon: LucideIcons.x,
                    tooltip: 'Close',
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Flexible(
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(24, 16, 24, 18),
                child: body,
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 12, 24, 14),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  for (var i = 0; i < actions.length; i++) ...[
                    if (i > 0) const SizedBox(width: 8),
                    actions[i],
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    ),
  );
}

Color _friendsSheetBarrier(BuildContext context) {
  final c = UiColors.of(context);
  final isDark = c.surfacePage.computeLuminance() < 0.5;
  return c.surfaceInk.withValues(alpha: isDark ? 0.5 : 0.28);
}

Future<void> showAddFriendSheet(
  BuildContext context, {
  required FriendsController controller,
  bool startOnRedeem = false,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) =>
      _AddFriendSheet(controller: controller, startOnRedeem: startOnRedeem),
);

Future<void> showShareFriendCodeSheet(
  BuildContext context, {
  required FriendsController controller,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) => _ShareFriendCodeSheet(controller: controller),
);

Future<void> showUnfriendConfirmSheet(
  BuildContext context, {
  required FriendEntryDto friend,
  required Future<void> Function() onConfirm,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) => _UnfriendConfirmSheet(friend: friend, onConfirm: onConfirm),
);

class _SegmentChip extends StatelessWidget {
  const _SegmentChip({
    super.key,
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Expanded(
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: onTap,
          child: AnimatedContainer(
            duration: tokens.fast,
            height: 30,
            alignment: Alignment.center,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: selected ? c.surfaceCard : UiColors.transparent,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: selected ? Border.all(color: c.borderHairline) : null,
              boxShadow: selected ? UiShadows.sm(c) : null,
            ),
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: selected ? FontWeight.w600 : FontWeight.w500,
                color: selected ? c.textStrong : c.textMuted,
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _FriendSuggestionsList extends StatelessWidget {
  const _FriendSuggestionsList({
    required this.suggestions,
    required this.onSelect,
  });

  final List<FriendHandleLookupDto> suggestions;
  final ValueChanged<FriendHandleLookupDto> onSelect;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        children: [
          for (final suggestion in suggestions)
            NakedButton(
              key: ValueKey('friend-suggestion:${suggestion.handle}'),
              onPressed: () => onSelect(suggestion),
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 8,
                ),
                child: Row(
                  children: [
                    UiAvatar(
                      name: suggestion.displayName ?? suggestion.handle,
                      imageUrl: suggestion.avatarUrl,
                      size: 26,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        suggestion.displayName ?? suggestion.atHandle,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13.5, color: c.textStrong),
                      ),
                    ),
                    Text(
                      suggestion.atHandle,
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                    if (suggestion.alreadyFriend) ...[
                      const SizedBox(width: 8),
                      Text(
                        'Friend',
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w600,
                          color: c.done,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
