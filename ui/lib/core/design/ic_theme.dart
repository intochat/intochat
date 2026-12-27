import 'package:flutter/widgets.dart';

import '../window/desktop_frame_exporter.dart';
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
    this.density = IcDensityMode.comfortable,
    this.densityTokens = IcDensityTokens.comfortable,
    this.elevation = IcElevation.standard,
  });

  final Brightness brightness;
  final IcPalette colors;
  final IcTypography type;
  final IcSpacing space;
  final IcRadii radii;
  final IcMotion motion;
  final IcDensityMode density;
  final IcDensityTokens densityTokens;
  final IcElevation elevation;

  List<BoxShadow> get focusRing => IcFocusRing.forColors(
    inner: colors.focusRingInner,
    outer: colors.focusRingOuter,
  );

  factory IcThemeData.warmPaper({
    bool reducedMotion = false,
    IcDensityMode density = IcDensityMode.comfortable,
  }) => IcThemeData(
    brightness: Brightness.light,
    colors: IcPalette.warmPaper,
    type: IcTypography.forPalette(IcPalette.warmPaper, density: density),
    space: IcSpacing.forDensity(density),
    radii: IcRadii.standard,
    motion: reducedMotion ? IcMotion.reduced : IcMotion.standard,
    density: density,
    densityTokens: IcDensityTokens.forMode(density),
  );

  factory IcThemeData.obsidianInk({
    bool reducedMotion = false,
    IcDensityMode density = IcDensityMode.comfortable,
  }) => IcThemeData(
    brightness: Brightness.dark,
    colors: IcPalette.obsidianInk,
    type: IcTypography.forPalette(IcPalette.obsidianInk, density: density),
    space: IcSpacing.forDensity(density),
    radii: IcRadii.standard,
    motion: reducedMotion ? IcMotion.reduced : IcMotion.standard,
    density: density,
    densityTokens: IcDensityTokens.forMode(density),
  );

  factory IcThemeData.fromBrightness(
    Brightness brightness, {
    bool reducedMotion = false,
    IcDensityMode density = IcDensityMode.comfortable,
  }) => brightness == Brightness.dark
      ? IcThemeData.obsidianInk(reducedMotion: reducedMotion, density: density)
      : IcThemeData.warmPaper(reducedMotion: reducedMotion, density: density);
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
      old.data.density != data.density ||
      old.data.motion != data.motion;
}

final class IcThemeController extends ChangeNotifier {
  IcThemeController({
    IcThemeMode initialMode = IcThemeMode.auto,
    String initialPreset = 'warm-paper',
    IcDensityMode initialDensity = IcDensityMode.comfortable,
  }) : _mode = initialMode,
       _preset = initialPreset,
       _density = initialDensity;

  IcThemeMode _mode;
  String _preset;
  IcDensityMode _density;
  bool _reducedMotion = false;

  IcThemeMode get mode => _mode;
  String get preset => _preset;
  IcDensityMode get density => _density;
  bool get reducedMotion => _reducedMotion;

  void setMode(IcThemeMode next) {
    if (_mode == next) return;
    _mode = next;
    notifyListeners();
  }

  void setPreset(String next) {
    final norm = next.trim().toLowerCase();
    if (_preset == norm || norm.isEmpty) return;
    _preset = norm;
    notifyListeners();
  }

  void setDensity(String next) => setDensityMode(IcDensityMode.parse(next));

  void setDensityMode(IcDensityMode next) {
    if (_density == next) return;
    _density = next;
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
    final palette = IcPalette.forPreset(_preset, brightness);
    return IcThemeData(
      brightness: brightness,
      colors: palette,
      type: IcTypography.forPalette(palette, density: _density),
      space: IcSpacing.forDensity(_density),
      radii: IcRadii.standard,
      motion: _reducedMotion ? IcMotion.reduced : IcMotion.standard,
      density: _density,
      densityTokens: IcDensityTokens.forMode(_density),
    );
  }
}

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
