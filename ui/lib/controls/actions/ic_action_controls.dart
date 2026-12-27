import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_flyout.dart';

double _controlHeight(IcThemeData t, IcControlSize size) => switch (size) {
  IcControlSize.sm => t.densityTokens.controlHeightSm,
  IcControlSize.md => t.densityTokens.controlHeightMd,
  IcControlSize.lg => t.densityTokens.controlHeightLg,
};

final class _IcMenuAnchor extends StatefulWidget {
  const _IcMenuAnchor({
    required this.items,
    required this.onSelected,
    required this.builder,
  });

  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final Widget Function(BuildContext context, bool isOpen, VoidCallback toggle)
  builder;

  @override
  State<_IcMenuAnchor> createState() => _IcMenuAnchorState();
}

final class _IcMenuAnchorState extends State<_IcMenuAnchor> {
  final _link = LayerLink();
  final _portal = OverlayPortalController();

  void _close() {
    if (_portal.isShowing) setState(() => _portal.hide());
  }

  void _toggle() {
    setState(() {
      if (_portal.isShowing) {
        _portal.hide();
      } else {
        _portal.show();
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portal,
        overlayChildBuilder: (_) => Stack(
          children: [
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.translucent,
                onTap: _close,
              ),
            ),
            CompositedTransformFollower(
              link: _link,
              targetAnchor: Alignment.bottomLeft,
              followerAnchor: Alignment.topLeft,
              offset: Offset(0, t.space.p4),
              child: IcMenuFlyout(
                items: widget.items,
                onSelected: (item) {
                  _close();
                  widget.onSelected?.call(item);
                },
              ),
            ),
          ],
        ),
        child: widget.builder(context, _portal.isShowing, _toggle),
      ),
    );
  }
}

final class IcToggleButton extends StatelessWidget {
  const IcToggleButton({
    super.key,
    required this.label,
    required this.isPressed,
    required this.onChanged,
    this.icon,
    this.size = IcControlSize.md,
    this.tooltip,
    this.semanticsId,
  });

  final String label;
  final bool isPressed;
  final ValueChanged<bool>? onChanged;
  final String? icon, tooltip, semanticsId;
  final IcControlSize size;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onChanged != null;
    final height = _controlHeight(t, size);

    return Semantics(
      identifier: semanticsId,
      button: true,
      toggled: isPressed,
      enabled: enabled,
      label: label,
      child: NakedButton(
        enabled: enabled,
        tooltip: tooltip,
        onPressed: enabled ? () => onChanged!(!isPressed) : null,
        builder: (_, state, _) {
          final fill = !enabled
              ? (isPressed ? t.colors.accentSoft : t.colors.surface)
                    .withValues(alpha: 0.5)
              : isPressed
              ? t.colors.accentSoft
              : state.isHovered
              ? t.colors.recessed
              : t.colors.surface;
          final border = !enabled
              ? t.colors.border.withValues(alpha: 0.45)
              : isPressed
              ? t.colors.accent
              : state.isHovered
              ? t.colors.borderStrong
              : t.colors.border;
          final ink = !enabled
              ? t.colors.inkSubtle
              : isPressed
              ? t.colors.accent
              : t.colors.ink;
          return AnimatedScale(
            scale: !t.motion.isReduced && state.isPressed ? 0.97 : 1.0,
            duration: t.motion.micro,
            curve: t.motion.easeOut,
            child: AnimatedContainer(
              duration: t.motion.micro,
              curve: t.motion.easeOut,
              height: height,
              padding: EdgeInsets.symmetric(
                horizontal: size == IcControlSize.sm
                    ? t.space.p10
                    : t.space.p12,
              ),
              decoration: BoxDecoration(
                color: fill,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: Border.all(color: border),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                mainAxisAlignment: MainAxisAlignment.center,
                spacing: t.space.p6,
                children: [
                  if (icon != null && icon!.isNotEmpty)
                    IcIcon(name: icon!, size: 15, color: ink),
                  Text(
                    label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel.copyWith(color: ink),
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

final class IcSplitButton extends StatelessWidget {
  const IcSplitButton({
    super.key,
    required this.label,
    required this.onPressed,
    required this.items,
    this.onSelected,
    this.icon,
    this.tone = IcButtonTone.secondary,
    this.size = IcControlSize.md,
    this.loading = false,
    this.semanticsId,
  });

  final String label;
  final VoidCallback? onPressed;
  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final String? icon, semanticsId;
  final IcButtonTone tone;
  final IcControlSize size;
  final bool loading;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onPressed != null && !loading;
    final menuEnabled = items.isNotEmpty && !loading;
    final height = _controlHeight(t, size);
    final base = t.colors.buttonSurface(
      tone,
      hovered: false,
      pressed: false,
      enabled: enabled || menuEnabled,
    );
    final dividerColor =
        tone == IcButtonTone.primary || tone == IcButtonTone.dangerPrimary
        ? base.ink.withValues(alpha: 0.28)
        : t.colors.border;

    return _IcMenuAnchor(
      items: items,
      onSelected: onSelected,
      builder: (_, isOpen, toggle) => Container(
        height: height,
        decoration: BoxDecoration(
          color: base.fill,
          borderRadius: BorderRadius.circular(t.radii.button),
          border: base.border != null ? Border.all(color: base.border!) : null,
        ),
        clipBehavior: Clip.antiAlias,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Semantics(
              identifier: semanticsId,
              button: true,
              enabled: enabled,
              label: label,
              child: NakedButton(
                enabled: enabled,
                onPressed: onPressed,
                builder: (_, state, _) {
                  final s = t.colors.buttonSurface(
                    tone,
                    hovered: state.isHovered,
                    pressed: state.isPressed,
                    enabled: enabled,
                  );
                  return AnimatedContainer(
                    duration: t.motion.micro,
                    height: height,
                    padding: EdgeInsets.symmetric(horizontal: t.space.p10),
                    color: s.fill,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: t.space.p6,
                      children: [
                        if (icon != null && icon!.isNotEmpty)
                          IcIcon(name: icon!, size: 15, color: s.ink),
                        Text(
                          loading ? 'Working…' : label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.controlLabel.copyWith(color: s.ink),
                        ),
                      ],
                    ),
                  );
                },
              ),
            ),
            Container(width: 1, height: height, color: dividerColor),
            NakedButton(
              enabled: menuEnabled,
              onPressed: menuEnabled ? toggle : null,
              semanticLabel: '$label menu',
              builder: (_, state, _) {
                final s = t.colors.buttonSurface(
                  tone,
                  hovered: state.isHovered || isOpen,
                  pressed: state.isPressed,
                  enabled: menuEnabled,
                );
                return AnimatedContainer(
                  duration: t.motion.micro,
                  width: height,
                  height: height,
                  alignment: Alignment.center,
                  color: s.fill,
                  child: IcIcon(name: 'caret-down', size: 14, color: s.ink),
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}

final class IcDropDownButton extends StatelessWidget {
  const IcDropDownButton({
    super.key,
    required this.label,
    required this.items,
    this.onSelected,
    this.icon,
    this.tone = IcButtonTone.secondary,
    this.size = IcControlSize.md,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final String? icon, semanticsId;
  final IcButtonTone tone;
  final IcControlSize size;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isEnabled = enabled && items.isNotEmpty;
    final height = _controlHeight(t, size);

    return _IcMenuAnchor(
      items: items,
      onSelected: onSelected,
      builder: (_, isOpen, toggle) => Semantics(
        identifier: semanticsId,
        button: true,
        enabled: isEnabled,
        label: label,
        child: NakedButton(
          enabled: isEnabled,
          onPressed: isEnabled ? toggle : null,
          builder: (_, state, _) {
            final surface = t.colors.buttonSurface(
              tone,
              hovered: state.isHovered || isOpen,
              pressed: state.isPressed,
              enabled: isEnabled,
            );
            return AnimatedScale(
              scale: !t.motion.isReduced && state.isPressed ? 0.97 : 1.0,
              duration: t.motion.micro,
              curve: t.motion.easeOut,
              child: AnimatedContainer(
                duration: t.motion.micro,
                curve: t.motion.easeOut,
                height: height,
                padding: EdgeInsets.symmetric(horizontal: t.space.p10),
                decoration: BoxDecoration(
                  color: surface.fill,
                  borderRadius: BorderRadius.circular(t.radii.button),
                  border: surface.border != null
                      ? Border.all(color: surface.border!)
                      : null,
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: t.space.p6,
                  children: [
                    if (icon != null && icon!.isNotEmpty)
                      IcIcon(name: icon!, size: 15, color: surface.ink),
                    Text(
                      label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.controlLabel.copyWith(color: surface.ink),
                    ),
                    IcIcon(name: 'caret-down', size: 14, color: surface.ink),
                  ],
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}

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
    final height = _controlHeight(t, size);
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
            : state.isHovered && segEnabled
            ? t.colors.recessed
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
