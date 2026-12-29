import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcDrawer extends StatelessWidget {
  const IcDrawer({
    super.key,
    required this.title,
    required this.content,
    this.subtitle,
    this.width = 380,
    this.onClose,
  });

  final String title;
  final String? subtitle;
  final Widget content;
  final double width;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final surfaceBg = t.brightness == Brightness.dark
        ? t.colors.surfaceElevated
        : t.colors.surface;
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.escape): () {
          onClose?.call();
        },
      },
      child: Focus(
        autofocus: true,
        child: GestureDetector(
          behavior: HitTestBehavior.translucent,
          onTap: onClose,
          child: Container(
            color: onClose != null ? t.colors.scrim : const Color(0x00000000),
            child: Align(
              alignment: Alignment.centerRight,
              child: GestureDetector(
                onTap: () {},
                child: ConstrainedBox(
                  constraints: BoxConstraints(maxWidth: width),
                  child: Container(
                    padding: EdgeInsets.all(t.space.p16),
                    decoration: BoxDecoration(
                      color: surfaceBg,
                      borderRadius: BorderRadius.circular(t.radii.card),
                      border: Border.all(color: t.colors.border),
                      boxShadow: t.elevation.xl,
                    ),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      spacing: t.space.p12,
                      children: [
                        Row(
                          spacing: t.space.p8,
                          children: [
                            Expanded(
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                spacing: 2,
                                children: [
                                  Text(title, style: t.type.bodyStrong),
                                  if (subtitle != null && subtitle!.isNotEmpty)
                                    Text(subtitle!, style: t.type.caption),
                                ],
                              ),
                            ),
                            if (onClose != null)
                              IcIconButton(
                                icon: 'x',
                                tooltip: 'Close drawer',
                                size: 26,
                                onPressed: onClose,
                              ),
                          ],
                        ),
                        content,
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
