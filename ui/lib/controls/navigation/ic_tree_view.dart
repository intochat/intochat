import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcTreeView extends StatelessWidget {
  const IcTreeView({
    super.key,
    required this.items,
    this.selectedId,
    this.onSelect,
    this.framed = true,
  });

  final List<TreeItemUiModel> items;
  final String? selectedId;
  final ValueChanged<String>? onSelect;
  final bool framed;

  List<Widget> _buildNodes(
    IcThemeData t,
    List<TreeItemUiModel> list,
    int depth,
  ) {
    final out = <Widget>[];
    for (final item in list) {
      final isSel = item.id == selectedId;
      final hasChildren = item.children.isNotEmpty;
      out.add(
        NakedButton(
          onPressed: onSelect != null ? () => onSelect!(item.id) : null,
          builder: (_, state, _) => Container(
            padding: EdgeInsets.fromLTRB(
              t.space.p6 + depth * 14.0,
              t.space.p4,
              t.space.p6,
              t.space.p4,
            ),
            decoration: BoxDecoration(
              color: isSel
                  ? t.colors.accentSoft
                  : state.isHovered
                  ? t.colors.overlayHover
                  : const Color(0x00000000),
              borderRadius: BorderRadius.circular(t.radii.sm),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: Row(
              spacing: t.space.p6,
              children: [
                if (hasChildren)
                  IcIcon(
                    name: item.expanded ? 'caret-down' : 'caret-right',
                    size: 12,
                    color: t.colors.inkMuted,
                  )
                else if (item.brandAsset != null &&
                    item.brandAsset!.isNotEmpty)
                  IcBrandIcon(assetId: item.brandAsset!, size: 15)
                else if (item.icon != null && item.icon!.isNotEmpty)
                  IcIcon(
                    name: item.icon!,
                    size: 13,
                    color: isSel ? t.colors.accent : t.colors.inkMuted,
                  ),
                Expanded(
                  child: Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.codeInline.copyWith(
                      fontSize: 12,
                      color: isSel ? t.colors.accent : t.colors.ink,
                      fontWeight: isSel ? FontWeight.w600 : FontWeight.w400,
                    ),
                  ),
                ),
                if (item.badge != null && item.badge!.isNotEmpty)
                  IcBadge(label: item.badge!),
              ],
            ),
          ),
        ),
      );
      if (item.expanded && hasChildren) {
        out.addAll(_buildNodes(t, item.children, depth + 1));
      }
    }
    return out;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final tree = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 2,
      children: _buildNodes(t, items, 0),
    );
    if (!framed) return tree;
    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: tree,
    );
  }
}
