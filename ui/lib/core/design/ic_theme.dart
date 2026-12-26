import 'package:flutter/widgets.dart';

import 'ic_palette.dart';
import 'ic_tokens.dart';
import 'ic_typography.dart';

enum IcThemeMode { auto, light, dark }

@immutable
final class IcThemeData {
  const IcThemeData({
    required this.brightness,
    required this.colors,
    required this.type,
    required this.space,
    required this.radii,
    required this.motion,
  });

  final Brightness brightness;
  final IcPalette colors;
  final IcTypography type;
  final IcSpacing space;
  final IcRadii radii;
  final IcMotion motion;

  factory IcThemeData.warmPaper({bool reducedMotion = false}) => IcThemeData(
    brightness: Brightness.light,
    colors: IcPalette.warmPaper,
    type: IcTypography.forPalette(IcPalette.warmPaper),
    space: IcSpacing.standard,
    radii: IcRadii.standard,
    motion: reducedMotion ? IcMotion.reduced : IcMotion.standard,
  );

  factory IcThemeData.obsidianInk({bool reducedMotion = false}) => IcThemeData(
    brightness: Brightness.dark,
    colors: IcPalette.obsidianInk,
    type: IcTypography.forPalette(IcPalette.obsidianInk),
    space: IcSpacing.standard,
    radii: IcRadii.standard,
    motion: reducedMotion ? IcMotion.reduced : IcMotion.standard,
  );

  factory IcThemeData.fromBrightness(
    Brightness brightness, {
    bool reducedMotion = false,
  }) => brightness == Brightness.dark
      ? IcThemeData.obsidianInk(reducedMotion: reducedMotion)
      : IcThemeData.warmPaper(reducedMotion: reducedMotion);
}

final class IcTheme extends InheritedWidget {
  const IcTheme({super.key, required this.data, required super.child});

  final IcThemeData data;

  static IcThemeData of(BuildContext context) {
    final found = context.dependOnInheritedWidgetOfExactType<IcTheme>();
    assert(found != null, 'No IcTheme ancestor found in widget tree.');
    return found!.data;
  }

  static IcThemeData? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<IcTheme>()?.data;

  @override
  bool updateShouldNotify(IcTheme old) =>
      old.data.brightness != data.brightness ||
      old.data.colors != data.colors ||
      old.data.motion != data.motion;
}

final class IcThemeController extends ChangeNotifier {
  IcThemeController({IcThemeMode initialMode = IcThemeMode.auto})
    : _mode = initialMode;

  IcThemeMode _mode;
  bool _reducedMotion = false;

  IcThemeMode get mode => _mode;
  bool get reducedMotion => _reducedMotion;

  void setMode(IcThemeMode next) {
    if (_mode == next) return;
    _mode = next;
    notifyListeners();
  }

  void toggleBrightness(Brightness current) {
    setMode(current == Brightness.dark ? IcThemeMode.light : IcThemeMode.dark);
  }

  void setReducedMotion(bool value) {
    if (_reducedMotion == value) return;
    _reducedMotion = value;
    notifyListeners();
  }

  IcThemeData resolve(Brightness platformBrightness) {
    final brightness = switch (_mode) {
      IcThemeMode.light => Brightness.light,
      IcThemeMode.dark => Brightness.dark,
      IcThemeMode.auto => platformBrightness,
    };
    return IcThemeData.fromBrightness(brightness, reducedMotion: _reducedMotion);
  }
}

final class IcRootApp extends StatelessWidget {
  const IcRootApp({
    super.key,
    required this.home,
    this.title = 'IntoChat',
    this.themeController,
    this.themeOverride,
  });

  final Widget home;
  final String title;
  final IcThemeController? themeController;
  final IcThemeData? themeOverride;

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
        builder: (ctx, child) => ColoredBox(
          color: theme.colors.canvas,
          child: DefaultTextStyle(
            style: theme.type.body,
            child: child ?? const SizedBox.shrink(),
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
