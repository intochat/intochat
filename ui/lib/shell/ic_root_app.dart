import 'package:flutter/foundation.dart' show defaultTargetPlatform;
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_frame_exporter.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

Map<ShortcutActivator, VoidCallback> buildChatShellShortcuts({
  VoidCallback? onNewChat,
  VoidCallback? onToggleConsole,
  TargetPlatform? platform,
}) {
  final isMac = (platform ?? defaultTargetPlatform) == TargetPlatform.macOS;
  return <ShortcutActivator, VoidCallback>{
    SingleActivator(LogicalKeyboardKey.keyN, meta: isMac, control: !isMac):
        ?onNewChat,
    const SingleActivator(LogicalKeyboardKey.keyK, meta: true):
        ?onToggleConsole,
    const SingleActivator(LogicalKeyboardKey.keyK, control: true):
        ?onToggleConsole,
    const SingleActivator(LogicalKeyboardKey.slash, control: true):
        ?onToggleConsole,
  };
}

final class IcRootApp extends StatelessWidget {
  const IcRootApp({
    super.key,
    required this.home,
    this.title = 'IntoChat',
    this.themeController,
    this.themeOverride,
    this.transparentCanvas = false,
    this.shortcuts = const <ShortcutActivator, VoidCallback>{},
  });

  final Widget home;
  final String title;
  final IcThemeController? themeController;
  final IcThemeData? themeOverride;
  final bool transparentCanvas;
  final Map<ShortcutActivator, VoidCallback> shortcuts;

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
        builder: (ctx, child) {
          final content = IcDesktopFrameExporter(
            child: ColoredBox(
              color: transparentCanvas
                  ? const Color(0x00000000)
                  : theme.colors.canvas,
              child: DefaultTextStyle(
                style: theme.type.body,
                child: child ?? const SizedBox.shrink(),
              ),
            ),
          );
          if (shortcuts.isEmpty) {
            return content;
          }
          return CallbackShortcuts(bindings: shortcuts, child: content);
        },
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
