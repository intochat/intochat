import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'package:intochat_os_flutter_shell/src/primitives/app_icon/ic_app_icon.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../actions/button_nodes.dart';
import '../node_context.dart';

Widget renderNavItem(NavItemNode node, NodeContext ctx) => Builder(
  builder: (context) => Semantics(
    button: true,
    selected: node.selected,
    enabled: ctx.interactive,
    label: controlNameOf(node.automationName, node.label, node.key),
    child: UiListItem(
      key: ValueKey('nav:${node.key}'),
      title: node.label,
      subtitle: node.subtitle,
      icon: node.icon.isEmpty ? 'circle-dot' : node.icon,
      leading: IcAppIcon.maybeLeadingForListItem(
        rawIcon: node.icon.isEmpty ? 'circle-dot' : node.icon,
        showAppIcon: false,
        hasSubtitle: node.subtitle != null && node.subtitle!.trim().isNotEmpty,
      ),
      selected: node.selected,
      enabled: ctx.interactive,
      badge: node.badge,
      badgeTone: node.selected ? 'accent' : 'neutral',
      onTap: ctx.interactive
          ? () => pressCommand(node.key, node.command, ctx, context)
          : null,
    ),
  ),
);

Widget renderAppTile(AppTileNode node, NodeContext ctx) =>
    _AppTileCard(key: ValueKey('appTile:${node.key}'), node: node, ctx: ctx);

class _AppTileCard extends StatefulWidget {
  const _AppTileCard({super.key, required this.node, required this.ctx});

  final AppTileNode node;
  final NodeContext ctx;

  @override
  State<_AppTileCard> createState() => _AppTileCardState();
}

class _AppTileCardState extends State<_AppTileCard> {
  bool _hover = false;
  bool _focused = false;

  void _activate() {
    if (widget.ctx.interactive) {
      pressCommand(widget.node.key, widget.node.command, widget.ctx, context);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final disableAnimations = MediaQuery.disableAnimationsOf(context);
    final duration = disableAnimations ? Duration.zero : tokens.fast;
    final node = widget.node;
    final interactive = widget.ctx.interactive;
    final iconData = (node.icon != null && node.icon!.isNotEmpty
        ? uiIcon(node.icon!)
        : null);

    return Semantics(
      button: true,
      enabled: interactive,
      excludeSemantics: true,
      label: controlNameOf(node.automationName, node.title, node.key),
      child: FocusableActionDetector(
        enabled: interactive,
        mouseCursor: interactive ? SystemMouseCursors.click : MouseCursor.defer,
        onShowFocusHighlight: (f) => setState(() => _focused = f),
        onShowHoverHighlight: (h) => setState(() => _hover = h),
        actions: {
          ActivateIntent: CallbackAction<ActivateIntent>(
            onInvoke: (_) {
              _activate();
              return null;
            },
          ),
        },
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: interactive ? _activate : null,
          child: AnimatedContainer(
            duration: duration,
            curve: tokens.ease,
            padding: EdgeInsets.symmetric(
              horizontal: tokens.p12,
              vertical: tokens.p10,
            ),
            decoration: BoxDecoration(
              color: _hover && interactive ? c.accentTint : c.surface,
              borderRadius: BorderRadius.circular(tokens.card),
              border: Border.all(
                color: _focused
                    ? c.focus
                    : _hover && interactive
                    ? c.accent.withValues(alpha: 0.45)
                    : c.hairline,
                width: _focused ? 2 : 1,
              ),
            ),
            child: Row(
              children: [
                IcAppIcon(appId: node.appId, icon: iconData, size: 38),
                SizedBox(width: tokens.p10),
                Expanded(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        node.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          13.5,
                          weight: FontWeight.w600,
                          color: c.strong,
                        ),
                      ),
                      if (node.description case final desc?
                          when desc.trim().isNotEmpty) ...[
                        const SizedBox(height: 1),
                        Text(
                          desc.trim(),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(11.5, color: c.muted),
                        ),
                      ],
                      if (node.category case final category?
                          when category.trim().isNotEmpty) ...[
                        const SizedBox(height: 2),
                        Text(
                          category.trim(),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.tabularStyle(
                            11.5,
                            weight: FontWeight.w500,
                            color: _hover && interactive ? c.accent : c.subtle,
                          ),
                        ),
                      ],
                    ],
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
