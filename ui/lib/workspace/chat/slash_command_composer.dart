import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'spaces_client.dart';

final class ComposerAutocompleteItem {
  const ComposerAutocompleteItem({
    required this.token,
    required this.title,
    required this.subtitle,
    required this.icon,
    this.isSlashCommand = true,
  });

  final String token;
  final String title;
  final String subtitle;
  final IconData icon;
  final bool isSlashCommand;
}

/// Slash command (`/ino`, `/ci`, `/poll`, `/crystallize`, `/call`) &
/// `@mention` (`@ino`, `@here`, `@owner`, `@builder`, Space members)
/// autocomplete overlay for Space and DM composers.
class SlashCommandComposerOverlay extends StatelessWidget {
  const SlashCommandComposerOverlay({
    super.key,
    required this.draftText,
    required this.onSelect,
    this.members = const [],
    this.selectedIndex = 0,
  });

  static const List<ComposerAutocompleteItem> builtInCommands = [
    ComposerAutocompleteItem(
      token: '/ino ',
      title: '/ino',
      subtitle: 'Ask @Ino to reason, search memory, or draft in this channel',
      icon: LucideIcons.sparkles,
    ),
    ComposerAutocompleteItem(
      token: '/ci ',
      title: '/ci',
      subtitle: 'Trigger or inspect an ephemeral self-hosted CI runner job',
      icon: LucideIcons.cpu,
    ),
    ComposerAutocompleteItem(
      token: '/poll ',
      title: '/poll',
      subtitle: 'Create an inline team decision poll card',
      icon: LucideIcons.chartBar,
    ),
    ComposerAutocompleteItem(
      token: '/crystallize ',
      title: '/crystallize',
      subtitle: 'Package this solved thread into a reusable .intochatskill',
      icon: LucideIcons.packageCheck,
    ),
    ComposerAutocompleteItem(
      token: '/call',
      title: '/call',
      subtitle: 'Join or summon the LiveKit voice & 60fps screen lounge',
      icon: LucideIcons.phoneCall,
    ),
  ];

  final String draftText;
  final ValueChanged<ComposerAutocompleteItem> onSelect;
  final List<SpaceMemberDto> members;
  final int selectedIndex;

  static List<ComposerAutocompleteItem> resolveSuggestions(
    String rawDraft, {
    List<SpaceMemberDto> members = const [],
  }) {
    final trimmedLeft = rawDraft.trimLeft();
    if (trimmedLeft.startsWith('/') && !trimmedLeft.contains(' ')) {
      final q = trimmedLeft.toLowerCase();
      return [
        for (final cmd in builtInCommands)
          if (cmd.title.toLowerCase().startsWith(q)) cmd,
      ];
    }

    final atIdx = rawDraft.lastIndexOf('@');
    if (atIdx >= 0 && (atIdx == 0 || rawDraft[atIdx - 1] == ' ')) {
      final query = rawDraft.substring(atIdx + 1);
      if (!query.contains(' ')) {
        final q = query.toLowerCase();
        final candidates = <ComposerAutocompleteItem>[
          const ComposerAutocompleteItem(
            token: '@ino ',
            title: '@ino',
            subtitle: 'Room & Space AI teammate',
            icon: LucideIcons.sparkles,
            isSlashCommand: false,
          ),
          const ComposerAutocompleteItem(
            token: '@here ',
            title: '@here',
            subtitle: 'Notify active members currently online',
            icon: LucideIcons.bell,
            isSlashCommand: false,
          ),
          const ComposerAutocompleteItem(
            token: '@builder ',
            title: '@builder',
            subtitle: 'Mention Space Builders & Agents role',
            icon: LucideIcons.wrench,
            isSlashCommand: false,
          ),
          for (final m in members)
            if (m.account != 'agent:ino')
              ComposerAutocompleteItem(
                token: '@${_handleOf(m)} ',
                title: '@${_handleOf(m)}',
                subtitle: '${m.displayName} · ${m.role.name}',
                icon: m.isAgent ? LucideIcons.bot : LucideIcons.user,
                isSlashCommand: false,
              ),
        ];
        return [
          for (final item in candidates)
            if (q.isEmpty || item.title.substring(1).toLowerCase().contains(q))
              item,
        ];
      }
    }
    return const [];
  }

  static String applySelection(
    String currentDraft,
    ComposerAutocompleteItem selected,
  ) {
    if (selected.isSlashCommand) {
      return selected.token;
    }
    final atIdx = currentDraft.lastIndexOf('@');
    if (atIdx < 0) return '$currentDraft${selected.token}';
    return '${currentDraft.substring(0, atIdx)}${selected.token}';
  }

  static String _handleOf(SpaceMemberDto m) => m.account
      .replaceFirst('person:', '')
      .replaceFirst('agent:', '')
      .replaceFirst(RegExp(r'^@+'), '');

  @override
  Widget build(BuildContext context) {
    final items = resolveSuggestions(draftText, members: members);
    if (items.isEmpty) return const SizedBox.shrink();

    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return Container(
      key: const ValueKey('slash-command-composer-overlay'),
      constraints: const BoxConstraints(maxHeight: 230, maxWidth: 520),
      margin: EdgeInsets.only(bottom: tokens.p8),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.lg(c),
      ),
      child: ListView.builder(
        shrinkWrap: true,
        padding: EdgeInsets.all(tokens.p6),
        itemCount: items.length,
        itemBuilder: (context, index) {
          final item = items[index];
          final active = index == (selectedIndex % items.length);
          return InkWell(
            key: ValueKey('composer-autocomplete:${item.title}'),
            onTap: () => onSelect(item),
            borderRadius: BorderRadius.circular(tokens.sm),
            child: Container(
              padding: EdgeInsets.symmetric(
                horizontal: tokens.p10,
                vertical: tokens.p8,
              ),
              decoration: BoxDecoration(
                color: active ? c.selectedOverlay : UiColors.transparent,
                borderRadius: BorderRadius.circular(tokens.sm),
              ),
              child: Row(
                children: [
                  Icon(item.icon, size: 15, color: c.accent),
                  SizedBox(width: tokens.p10),
                  Text(
                    item.title,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w700,
                      color: c.textStrong,
                    ),
                  ),
                  SizedBox(width: tokens.p10),
                  Expanded(
                    child: Text(
                      item.subtitle,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}
