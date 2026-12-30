import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_frame_exporter.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcRootApp extends StatefulWidget {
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
  State<IcRootApp> createState() => _IcRootAppState();
}

final class _IcRootAppState extends State<IcRootApp>
    with WidgetsBindingObserver {
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  void didChangePlatformBrightness() {
    if (mounted) setState(() {});
  }

  @override
  void didChangeAccessibilityFeatures() {
    if (mounted) setState(() {});
  }

  @override
  Widget build(BuildContext context) {
    final controller = widget.themeController;
    Widget buildWithTheme(IcThemeData theme) => IcTheme(
      data: theme,
      child: WidgetsApp(
        title: widget.title,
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
            color: widget.transparentCanvas
                ? const Color(0x00000000)
                : theme.colors.canvas,
            child: DefaultTextStyle(
              style: theme.type.body,
              child: child ?? const SizedBox.shrink(),
            ),
          ),
        ),
        home: widget.home,
      ),
    );

    if (widget.themeOverride != null) {
      return buildWithTheme(widget.themeOverride!);
    }
    final dispatcher = WidgetsBinding.instance.platformDispatcher;
    final osReducedMotion =
        MediaQuery.maybeDisableAnimationsOf(context) ??
        dispatcher.accessibilityFeatures.disableAnimations;
    if (controller == null) {
      final platform = dispatcher.platformBrightness;
      return buildWithTheme(
        IcThemeData.fromBrightness(platform, reducedMotion: osReducedMotion),
      );
    }
    return ListenableBuilder(
      listenable: controller,
      builder: (ctx, _) {
        final liveDispatcher = WidgetsBinding.instance.platformDispatcher;
        final platform = liveDispatcher.platformBrightness;
        final liveOsReduced =
            MediaQuery.maybeDisableAnimationsOf(ctx) ??
            liveDispatcher.accessibilityFeatures.disableAnimations;
        return buildWithTheme(
          controller.resolve(platform, osReducedMotion: liveOsReduced),
        );
      },
    );
  }
}
