import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

/// Clean 264px sidebar with official IntoChat SVG mark, single New Chat CTA,
/// deletable history rows, and 2-item footer (Command Center + Owner Profile).
final class ChatSidebar extends StatefulWidget {
  const ChatSidebar({
    super.key,
    required this.threads,
    required this.activeThreadId,
    required this.onSelectThread,
    required this.onNewChat,
    required this.onOpenApp,
    required this.onOpenSettings,
    required this.onToggleTheme,
    this.onDeleteThread,
    this.onToggleCompanion,
    this.onOpenConsole,
    this.userName = 'Owner',
  });

  final List<ChatThreadSummary> threads;
  final String activeThreadId;
  final ValueChanged<String> onSelectThread;
  final ValueChanged<String>? onDeleteThread;
  final VoidCallback onNewChat;
  final ValueChanged<String> onOpenApp;
  final ValueChanged<String?> onOpenSettings;
  final VoidCallback onToggleTheme;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onOpenConsole;
  final String userName;

  @override
  State<ChatSidebar> createState() => _ChatSidebarState();
}

final class _ChatSidebarState extends State<ChatSidebar> {
  String _search = '';

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final query = _search.trim().toLowerCase();
    final filtered = query.isEmpty
        ? widget.threads
        : widget.threads
              .where((th) => th.title.toLowerCase().contains(query))
              .toList();

    return ClipRRect(
      borderRadius: BorderRadius.circular(t.radii.shellPane),
      child: Container(
        width: 264,
        decoration: BoxDecoration(
          color: t.colors.vellumSidebar,
          borderRadius: BorderRadius.circular(t.radii.shellPane),
          border: Border.all(color: t.colors.borderSpecular),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: EdgeInsets.fromLTRB(
                t.space.p14,
                t.space.p14,
                t.space.p12,
                t.space.p10,
              ),
              child: Row(
                spacing: t.space.p8,
                children: [
                  const IcBrandIcon(
                    assetId: 'assets/icons/svg/intochat.svg',
                    size: 24,
                  ),
                  Expanded(child: Text('IntoChat', style: t.type.h3)),
                ],
              ),
            ),
            Padding(
              padding: EdgeInsets.symmetric(horizontal: t.space.p10),
              child: IcButton(
                semanticsId: 'sidebar/btn:new-chat',
                label: 'New chat',
                icon: 'plus',
                tone: IcButtonTone.secondary,
                size: IcControlSize.sm,
                expand: true,
                onPressed: widget.onNewChat,
              ),
            ),
            Padding(
              padding: EdgeInsets.fromLTRB(
                t.space.p10,
                t.space.p10,
                t.space.p10,
                t.space.p4,
              ),
              child: IcTextBox(
                semanticsId: 'sidebar/textbox:search',
                kind: IcTextBoxKind.search,
                placeholder: 'Search chats…',
                onChanged: (v) => setState(() => _search = v),
              ),
            ),
            Padding(
              padding: EdgeInsets.fromLTRB(
                t.space.p14,
                t.space.p10,
                t.space.p14,
                t.space.p6,
              ),
              child: Text('HISTORY', style: t.type.caption),
            ),
            Expanded(
              child: ListView(
                padding: EdgeInsets.symmetric(horizontal: t.space.p8),
                children: [
                  if (filtered.isEmpty)
                    Padding(
                      padding: EdgeInsets.all(t.space.p10),
                      child: Text(
                        query.isEmpty
                            ? 'No conversations yet'
                            : 'No matching chats',
                        style: t.type.caption,
                      ),
                    )
                  else
                    for (final thread in filtered)
                      _SidebarRow(
                        icon: 'messages-square',
                        label: thread.title,
                        selected: thread.id == widget.activeThreadId,
                        onPressed: () => widget.onSelectThread(thread.id),
                        onDelete: widget.onDeleteThread != null
                            ? () => widget.onDeleteThread!(thread.id)
                            : null,
                      ),
                ],
              ),
            ),
            Container(
              padding: EdgeInsets.all(t.space.p8),
              decoration: BoxDecoration(
                border: Border(top: BorderSide(color: t.colors.border)),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: 4,
                children: [
                  NakedButton(
                    semanticLabel: 'sidebar/btn:command-center',
                    onPressed: widget.onOpenConsole,
                    builder: (_, state, _) => Container(
                      padding: EdgeInsets.symmetric(
                        horizontal: t.space.p10,
                        vertical: t.space.p8,
                      ),
                      decoration: BoxDecoration(
                        color: state.isHovered
                            ? t.colors.surface
                            : const Color(0x00000000),
                        borderRadius: BorderRadius.circular(t.radii.button),
                      ),
                      child: Row(
                        spacing: t.space.p8,
                        children: [
                          const IcAppTile(
                            brandAsset: 'assets/icons/svg/command_center.svg',
                            icon: 'terminal',
                            size: 22,
                          ),
                          Expanded(
                            child: Text(
                              'Command Center',
                              style: t.type.controlLabel,
                            ),
                          ),
                          const IcKeyCap(label: 'Ctrl + /'),
                        ],
                      ),
                    ),
                  ),
                  NakedButton(
                    semanticLabel: 'sidebar/btn:owner-profile',
                    onPressed: () => widget.onOpenSettings(null),
                    builder: (_, state, _) => Container(
                      padding: EdgeInsets.symmetric(
                        horizontal: t.space.p10,
                        vertical: t.space.p8,
                      ),
                      decoration: BoxDecoration(
                        color: state.isHovered
                            ? t.colors.surface
                            : const Color(0x00000000),
                        borderRadius: BorderRadius.circular(t.radii.button),
                      ),
                      child: Row(
                        spacing: t.space.p8,
                        children: [
                          const IcAppTile(
                            brandAsset: 'assets/icons/svg/profile.svg',
                            icon: 'user',
                            size: 24,
                          ),
                          Expanded(
                            child: Column(
                              mainAxisSize: MainAxisSize.min,
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  widget.userName,
                                  style: t.type.controlLabel,
                                ),
                                Text(
                                  'Profile & Settings',
                                  style: t.type.caption,
                                ),
                              ],
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

final class _SidebarRow extends StatelessWidget {
  const _SidebarRow({
    required this.icon,
    required this.label,
    required this.onPressed,
    this.onDelete,
    this.selected = false,
  });

  final String icon, label;
  final VoidCallback onPressed;
  final VoidCallback? onDelete;
  final bool selected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p8,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: selected
              ? t.colors.accentSoft
              : state.isHovered
              ? t.colors.overlayHover
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.controlV81),
        ),
        child: Row(
          spacing: t.space.p8,
          children: [
            AnimatedContainer(
              duration: t.motion.micro,
              width: 3,
              height: 18,
              decoration: BoxDecoration(
                color: selected ? t.colors.accent : const Color(0x00000000),
                borderRadius: BorderRadius.circular(2),
              ),
            ),
            IcIcon(
              name: icon,
              size: 15,
              color: selected ? t.colors.accent : t.colors.inkMuted,
            ),
            Expanded(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: t.type.controlLabel.copyWith(
                  color: selected ? t.colors.accent : t.colors.inkMuted,
                  fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
                ),
              ),
            ),
            if (onDelete != null && (state.isHovered || selected))
              IcIconButton(
                icon: 'trash-2',
                tooltip: 'Delete chat',
                size: 22,
                onPressed: onDelete,
              ),
          ],
        ),
      ),
    );
  }
}
