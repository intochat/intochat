import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcModalOverlay extends StatelessWidget {
  const IcModalOverlay({
    super.key,
    required this.title,
    required this.content,
    this.width = 520,
    this.secureCaptureGuard = false,
    this.onClose,
  });

  final String title;
  final Widget content;
  final double width;
  final bool secureCaptureGuard;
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
          behavior: HitTestBehavior.opaque,
          onTap: onClose,
          child: Container(
            padding: EdgeInsets.all(t.space.p16),
            decoration: BoxDecoration(
              color: t.colors.scrim,
              borderRadius: BorderRadius.circular(t.radii.card),
            ),
            child: Center(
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
                              child: Text(title, style: t.type.bodyStrong),
                            ),
                            if (secureCaptureGuard)
                              const IcBadge(
                                label: 'Capture Guard',
                                icon: 'shield-check',
                                tone: IcStatusTone.accent,
                              ),
                            if (onClose != null)
                              IcIconButton(
                                icon: 'x',
                                tooltip: 'Close',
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

/// Compact confirmation / content dialog card (UI Kit V8 Page 06b).
final class IcContentDialog extends StatelessWidget {
  const IcContentDialog({
    super.key,
    required this.title,
    this.body,
    this.content,
    this.actions = const [],
    this.width = 360,
  });

  final String title;
  final String? body;
  final Widget? content;
  final List<Widget> actions;
  final double width;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: width),
      child: Container(
        padding: EdgeInsets.all(t.space.p16),
        decoration: BoxDecoration(
          color: t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.xl,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p8,
          children: [
            Text(title, style: t.type.bodyStrong),
            if (body != null && body!.isNotEmpty)
              Text(body!, style: t.type.caption),
            ?content,
            if (actions.isNotEmpty)
              Padding(
                padding: EdgeInsets.only(top: t.space.p4),
                child: Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  spacing: t.space.p8,
                  children: actions,
                ),
              ),
          ],
        ),
      ),
    );
  }
}
