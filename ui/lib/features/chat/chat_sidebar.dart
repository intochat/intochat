import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_glyph.dart';
import '../../core/design/ic_icon.dart';
import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_text_box.dart';
import 'chat_models.dart';

/// Clean 264px WarmPaper sidebar (DESIGN.md §13).
/// Zero tacked-on app buttons above Owner; apps & settings launch from
/// the Owner profile popover or Ctrl+K Console.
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
    this.onToggleCompanion,
    this.userName = 'Owner',
  });

  final List<ChatThreadSummary> threads;
  final String activeThreadId;
  final ValueChanged<String> onSelectThread;
  final VoidCallback onNewChat;
  final ValueChanged<String> onOpenApp;
  final ValueChanged<String?> onOpenSettings;
  final VoidCallback onToggleTheme;
  final VoidCallback? onToggleCompanion;
  final String userName;

  @override
  State<ChatSidebar> createState() => _ChatSidebarState();
}

final class _ChatSidebarState extends State<ChatSidebar> {
  bool _profileMenuOpen = false;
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

    return Container(
      width: 264,
      decoration: BoxDecoration(
        color: t.colors.rail,
        border: Border(right: BorderSide(color: t.colors.border)),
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
                const IcGlyph(kind: IcGlyphKind.brainMark, size: 22),
                Expanded(child: Text('IntoChat', style: t.type.h3)),
                IcIconButton(
                  icon: 'plus',
                  tooltip: 'New chat (Ctrl+N)',
                  size: 28,
                  onPressed: widget.onNewChat,
                ),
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
                    ),
              ],
            ),
          ),
          if (_profileMenuOpen)
            Container(
              margin: EdgeInsets.fromLTRB(
                t.space.p8,
                0,
                t.space.p8,
                t.space.p6,
              ),
              padding: EdgeInsets.all(t.space.p6),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.card),
                border: Border.all(color: t.colors.borderStrong),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: 2,
                children: [
                  _SidebarRow(
                    icon: 'store',
                    label: 'Apps & Marketplace',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onOpenApp('marketplace');
                    },
                  ),
                  _SidebarRow(
                    icon: 'table',
                    label: 'GridCraft Studio',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onOpenApp('gridcraft');
                    },
                  ),
                  _SidebarRow(
                    icon: 'layers',
                    label: 'FigCraft Studio',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onOpenApp('figcraft');
                    },
                  ),
                  _SidebarRow(
                    icon: 'phone',
                    label: 'Calls',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onOpenApp('calls');
                    },
                  ),
                  _SidebarRow(
                    icon: 'sliders',
                    label: 'Settings',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onOpenSettings(null);
                    },
                  ),
                  _SidebarRow(
                    icon: t.brightness == Brightness.dark ? 'sun' : 'moon',
                    label: t.brightness == Brightness.dark
                        ? 'WarmPaper Light'
                        : 'WarmPaper Dark',
                    onPressed: () {
                      setState(() => _profileMenuOpen = false);
                      widget.onToggleTheme();
                    },
                  ),
                  if (widget.onToggleCompanion != null)
                    _SidebarRow(
                      icon: 'sparkles',
                      label: 'Floating Companion',
                      onPressed: () {
                        setState(() => _profileMenuOpen = false);
                        widget.onToggleCompanion!();
                      },
                    ),
                ],
              ),
            ),
          Container(
            padding: EdgeInsets.all(t.space.p8),
            decoration: BoxDecoration(
              border: Border(top: BorderSide(color: t.colors.border)),
            ),
            child: _SidebarRow(
              icon: 'user',
              label: widget.userName,
              selected: _profileMenuOpen,
              onPressed: () =>
                  setState(() => _profileMenuOpen = !_profileMenuOpen),
            ),
          ),
        ],
      ),
    );
  }
}

final class _SidebarRow extends StatelessWidget {
  const _SidebarRow({
    required this.icon,
    required this.label,
    required this.onPressed,
    this.selected = false,
  });

  final String icon;
  final String label;
  final VoidCallback onPressed;
  final bool selected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: selected
              ? t.colors.surface
              : state.isHovered
              ? t.colors.surface.withValues(alpha: 0.6)
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.button),
          border: selected ? Border.all(color: t.colors.border) : null,
        ),
        child: Row(
          spacing: t.space.p8,
          children: [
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
                  color: selected ? t.colors.ink : t.colors.inkMuted,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
