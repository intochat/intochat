import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcListRowItem {
  const IcListRowItem({
    required this.id,
    required this.title,
    this.trailing,
    this.subtitle,
    this.selected = false,
  });

  final String id;
  final String title;
  final String? trailing;
  final String? subtitle;
  final bool selected;
}

/// Compact grouped list view card (UI Kit V8 Page 08).
final class IcListView extends StatelessWidget {
  const IcListView({
    super.key,
    required this.items,
    this.onSelect,
  });

  final List<IcListRowItem> items;
  final ValueChanged<String>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p6),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 2,
        children: [
          for (final item in items)
            NakedButton(
              onPressed: onSelect != null ? () => onSelect!(item.id) : null,
              builder: (_, state, _) => Container(
                padding: EdgeInsets.symmetric(
                  horizontal: t.space.p8,
                  vertical: t.space.p6,
                ),
                decoration: BoxDecoration(
                  color: item.selected
                      ? t.colors.accentSoft
                      : state.isHovered
                      ? t.colors.overlayHover
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.sm),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Row(
                  spacing: t.space.p8,
                  children: [
                    Expanded(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            item.title,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: t.type.bodyStrong.copyWith(fontSize: 12),
                          ),
                          if (item.subtitle != null &&
                              item.subtitle!.isNotEmpty)
                            Text(
                              item.subtitle!,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: t.type.caption,
                            ),
                        ],
                      ),
                    ),
                    if (item.trailing != null && item.trailing!.isNotEmpty)
                      Text(
                        item.trailing!,
                        style: t.type.caption.copyWith(
                          color: t.colors.inkMuted,
                        ),
                      ),
                    if (onSelect != null)
                      IcIcon(
                        name: 'caret-right',
                        size: 12,
                        color: t.colors.inkMuted,
                      ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
