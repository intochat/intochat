import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcButtonGroupItem {
  const IcButtonGroupItem({
    required this.id,
    required this.label,
    this.icon,
    this.disabled = false,
  });

  final String id, label;
  final String? icon;
  final bool disabled;
}

final class IcButtonGroup extends StatelessWidget {
  const IcButtonGroup({
    super.key,
    required this.items,
    this.selectedId,
    this.onSelected,
    this.size = IcControlSize.md,
    this.enabled = true,
    this.semanticsId,
  });

  final List<IcButtonGroupItem> items;
  final String? selectedId, semanticsId;
  final ValueChanged<String>? onSelected;
  final IcControlSize size;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final height = icControlHeight(t, size);
    return Semantics(
      identifier: semanticsId,
      container: true,
      child: Container(
        height: height,
        decoration: BoxDecoration(
          color: t.colors.surface,
          borderRadius: BorderRadius.circular(t.radii.button),
          border: Border.all(color: t.colors.border),
        ),
        clipBehavior: Clip.antiAlias,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            for (var i = 0; i < items.length; i++) ...[
              if (i > 0)
                Container(width: 1, height: height, color: t.colors.border),
              _segment(t, items[i], items[i].id == selectedId, height),
            ],
          ],
        ),
      ),
    );
  }

  Widget _segment(
    IcThemeData t,
    IcButtonGroupItem item,
    bool selected,
    double height,
  ) {
    final segEnabled = enabled && !item.disabled && onSelected != null;
    return NakedButton(
      enabled: segEnabled,
      onPressed: segEnabled ? () => onSelected?.call(item.id) : null,
      semanticLabel: item.label,
      builder: (_, state, _) {
        final fill = selected
            ? t.colors.accentSoft
            : state.isPressed && segEnabled
            ? t.colors.overlaySelected
            : state.isHovered && segEnabled
            ? t.colors.overlayHover
            : const Color(0x00000000);
        final ink = !segEnabled
            ? t.colors.inkSubtle
            : selected
            ? t.colors.accent
            : t.colors.ink;
        return AnimatedContainer(
          duration: t.motion.micro,
          curve: t.motion.easeOut,
          height: height,
          padding: EdgeInsets.symmetric(horizontal: t.space.p10),
          color: fill,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p6,
            children: [
              if (item.icon != null && item.icon!.isNotEmpty)
                IcIcon(name: item.icon!, size: 15, color: ink),
              Text(
                item.label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: t.type.controlLabel.copyWith(
                  color: ink,
                  fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}
