import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_frame_exporter.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcRootApp extends StatelessWidget {
  const IcRootApp({
    super.key,
    required this.home,
    this.title = 'IntoChat',
    this.themeController,
    this.themeOverride,
    this.transparentCanvas = false,
  });

  final Widget home;
  final String title;
  final IcThemeController? themeController;
  final IcThemeData? themeOverride;
  final bool transparentCanvas;

  @override
  Widget build(BuildContext context) {
    final controller = themeController;
    Widget buildWithTheme(IcThemeData theme) => IcTheme(
      data: theme,
      child: WidgetsApp(
        title: title,
        color: theme.colors.accent,
        debugShowCheckedModeBanner: false,
        textStyle: theme.type.body,
        pageRouteBuilder: <T>(RouteSettings settings, WidgetBuilder builder) =>
            PageRouteBuilder<T>(
              settings: settings,
              transitionDuration: theme.motion.panel,
              reverseTransitionDuration: theme.motion.micro,
              pageBuilder: (ctx, _, _) => builder(ctx),
              transitionsBuilder: (ctx, anim, _, child) => FadeTransition(
                opacity: CurvedAnimation(
                  parent: anim,
                  curve: theme.motion.easeOut,
                ),
                child: child,
              ),
            ),
        builder: (ctx, child) => IcDesktopFrameExporter(
          child: ColoredBox(
            color: transparentCanvas
                ? const Color(0x00000000)
                : theme.colors.canvas,
            child: DefaultTextStyle(
              style: theme.type.body,
              child: child ?? const SizedBox.shrink(),
            ),
          ),
        ),
        home: home,
      ),
    );

    if (themeOverride != null) {
      return buildWithTheme(themeOverride!);
    }
    if (controller == null) {
      final platform =
          WidgetsBinding.instance.platformDispatcher.platformBrightness;
      return buildWithTheme(IcThemeData.fromBrightness(platform));
    }
    return ListenableBuilder(
      listenable: controller,
      builder: (ctx, _) {
        final platform =
            WidgetsBinding.instance.platformDispatcher.platformBrightness;
        return buildWithTheme(controller.resolve(platform));
      },
    );
  }
}
