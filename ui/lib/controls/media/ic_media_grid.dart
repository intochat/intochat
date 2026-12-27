import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcMediaGrid extends StatelessWidget {
  const IcMediaGrid({
    super.key,
    required this.items,
    this.columns = 3,
    this.onSelect,
  });

  final List<MediaGridItemUiModel> items;
  final int columns;
  final ValueChanged<MediaGridItemUiModel>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return IcGrid(
      columns: columns,
      gap: t.space.p10,
      children: [
        for (final item in items)
          NakedButton(
            onPressed: onSelect != null ? () => onSelect!(item) : null,
            builder: (_, state, _) => Container(
              padding: EdgeInsets.all(t.space.p10),
              decoration: BoxDecoration(
                color: state.isHovered
                    ? t.colors.overlayHover
                    : t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.card),
                border: Border.all(
                  color: state.isFocused ? t.colors.accent : t.colors.border,
                ),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: t.space.p6,
                children: [
                  Container(
                    height: 76,
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: t.colors.recessed,
                      borderRadius: BorderRadius.circular(t.radii.button),
                    ),
                    child: item.thumbnailUri.startsWith('assets/')
                        ? Image.asset(
                            item.thumbnailUri,
                            fit: BoxFit.cover,
                            errorBuilder: (_, _, _) =>
                                const IcIcon(name: 'image', size: 22),
                          )
                        : const IcIcon(name: 'image', size: 22),
                  ),
                  Text(
                    item.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel,
                  ),
                  if (item.subtitle != null && item.subtitle!.isNotEmpty)
                    Text(
                      item.subtitle!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                ],
              ),
            ),
          ),
      ],
    );
  }
}
