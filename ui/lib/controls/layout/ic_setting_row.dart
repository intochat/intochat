import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class _IcSettingSectionScope extends InheritedWidget {
  const _IcSettingSectionScope({required super.child});

  static bool of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<_IcSettingSectionScope>() !=
      null;

  @override
  bool updateShouldNotify(_IcSettingSectionScope oldWidget) => false;
}

/// Apple/Fluent inset-grouped settings section (UI Kit V8 Page 06a).
final class IcSettingSection extends StatelessWidget {
  const IcSettingSection({
    super.key,
    required this.children,
    this.eyebrow,
    this.footer,
  });

  final List<Widget> children;
  final String? eyebrow;
  final Widget? footer;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (eyebrow != null && eyebrow!.isNotEmpty)
          IcHeading(
            text: eyebrow!.toUpperCase(),
            level: 3,
            style: t.type.overline,
          ),
        Container(
          padding: EdgeInsets.symmetric(horizontal: t.space.p16),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.cardV81),
            border: Border.all(color: t.colors.border),
          ),
          child: _IcSettingSectionScope(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                for (var i = 0; i < children.length; i++) ...[
                  if (i > 0) Container(height: 1, color: t.colors.border),
                  children[i],
                ],
              ],
            ),
          ),
        ),
        ?footer,
      ],
    );
  }
}

final class IcSettingRow extends StatelessWidget {
  const IcSettingRow({
    super.key,
    required this.title,
    required this.control,
    this.description,
    this.icon,
    this.leading,
    this.showDivider = true,
  });

  final String title;
  final Widget control;
  final String? description;
  final String? icon;
  final Widget? leading;
  final bool showDivider;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (_, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 720.0;
        final controlMaxW = math.max(160.0, math.min(440.0, maxW * 0.58));
        final leadingWidget =
            leading ??
            (icon != null && icon!.isNotEmpty
                ? Container(
                    width: 32,
                    height: 32,
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: t.colors.recessed,
                      borderRadius: BorderRadius.circular(t.radii.md),
                      border: Border.all(color: t.colors.border),
                    ),
                    child: IcIcon(
                      name: icon!,
                      size: 16,
                      color: t.colors.inkMuted,
                    ),
                  )
                : null);

        final textBlock = Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 2,
          children: [
            Text(title, style: t.type.bodyStrong),
            if (description != null && description!.isNotEmpty)
              Text(description!, style: t.type.caption),
          ],
        );

        final effectiveDivider =
            showDivider && !_IcSettingSectionScope.of(context);
        return Container(
          padding: EdgeInsets.symmetric(vertical: t.space.p12),
          decoration: effectiveDivider
              ? BoxDecoration(
                  border: Border(bottom: BorderSide(color: t.colors.border)),
                )
              : null,
          child: maxW < 520
              ? Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: t.space.p8,
                  children: [
                    Row(
                      spacing: t.space.p10,
                      children: [
                        ?leadingWidget,
                        Expanded(child: textBlock),
                      ],
                    ),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: maxW),
                      child: control,
                    ),
                  ],
                )
              : Row(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  spacing: t.space.p12,
                  children: [
                    ?leadingWidget,
                    Expanded(child: textBlock),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: controlMaxW),
                      child: control,
                    ),
                  ],
                ),
        );
      },
    );
  }
}
