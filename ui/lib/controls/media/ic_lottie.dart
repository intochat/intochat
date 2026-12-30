import 'dart:convert';

import 'package:dotlottie_loader/dotlottie_loader.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lottie/lottie.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// First-class 60fps Bodymovin v5.7.4 & dotLottie widget for IntoChat OS.
/// Supports EffectCraft JSON normalization (`ty`/`d` hoisting + `fillEnabled`),
/// intro -> loop marker chaining (`loopMarkerName`), extended mood fallbacks,
/// and runtime Lottie color-palette theming (`adaptThemeColors` / `colorPalette`).
final class IcLottie extends StatefulWidget {
  const IcLottie({
    super.key,
    required this.asset,
    this.width = 48,
    this.height = 48,
    this.loop = true,
    this.autoplay = true,
    this.speed = 1.0,
    this.markerName,
    this.loopMarkerName,
    this.adaptThemeColors = false,
    this.colorPalette,
    this.fallbackIcon = 'sparkles',
    this.semanticsLabel,
  });

  final String asset;
  final double width;
  final double height;
  final bool loop;
  final bool autoplay;
  final double speed;
  final String? markerName;
  final String? loopMarkerName;
  final bool adaptThemeColors;
  final Map<String, Color>? colorPalette;
  final String fallbackIcon;
  final String? semanticsLabel;

  @visibleForTesting
  static bool debugAllowAnimationInTests = false;

  static const Map<String, String> _extendedMoodFallbacks = {
    'curious': 'thinking',
    'wink': 'happy',
    'excited': 'happy',
    'celebrating': 'happy',
    'sad': 'error',
    'alert': 'listening',
    'surprised': 'listening',
    'skeptical': 'thinking',
    'protective': 'error',
  };

  /// Parses a `#RRGGBB` or `#AARRGGBB` hex palette map into Flutter [Color]s.
  static Map<String, Color>? parseColorPalette(Map<String, String>? raw) {
    if (raw == null || raw.isEmpty) return null;
    final out = <String, Color>{};
    for (final entry in raw.entries) {
      final hex = entry.value.trim().replaceFirst('#', '');
      if (hex.length == 6) {
        final v = int.tryParse('FF$hex', radix: 16);
        if (v != null) out[entry.key] = Color(v);
      } else if (hex.length == 8) {
        final v = int.tryParse(hex, radix: 16);
        if (v != null) out[entry.key] = Color(v);
      }
    }
    return out.isEmpty ? null : out;
  }

  /// Builds [LottieDelegates] binding IntoChat's canonical semantic color slots
  /// (`SlotInk`, `SlotAccent`, `SlotAccentSoft`, `SlotAccentDeep`, `SlotSurface`,
  /// `SlotDone`, `SlotWarn`, `SlotFault`) to the active [IcThemeData] plus any
  /// explicit runtime [colorPalette] overrides.
  static LottieDelegates? buildThemeDelegates(
    IcThemeData t, {
    bool adaptThemeColors = false,
    Map<String, Color>? colorPalette,
  }) {
    if (!adaptThemeColors && (colorPalette == null || colorPalette.isEmpty)) {
      return null;
    }
    final slots = <String, Color>{
      if (adaptThemeColors) ...{
        'SlotInk': t.colors.ink,
        'SlotAccent': t.colors.accent,
        'SlotAccentSoft':
            Color.lerp(t.colors.accent, t.colors.surface, 0.62) ??
            t.colors.accentSoft,
        'SlotAccentDeep':
            Color.lerp(t.colors.accent, const Color(0xFF000000), 0.30) ??
            t.colors.accent,
        'SlotSurface': t.colors.surface,
        'SlotDone': t.colors.done,
        'SlotWarn': t.colors.thinking,
        'SlotFault': t.colors.fault,
      },
      ...?colorPalette,
    };
    if (slots.isEmpty) return null;
    final delegates = <ValueDelegate<dynamic>>[];
    for (final entry in slots.entries) {
      final slot = entry.key;
      final color = entry.value;
      delegates.addAll([
        ValueDelegate.color([slot, '**'], value: color),
        ValueDelegate.strokeColor([slot, '**'], value: color),
        ValueDelegate.color(['**', slot, '**'], value: color),
        ValueDelegate.strokeColor(['**', slot, '**'], value: color),
      ]);
    }
    return LottieDelegates(values: delegates);
  }

  /// Normalizes EffectCraft-exported Lottie JSON for `package:lottie`'s
  /// single-pass parser:
  /// 1. Hoists `"ty"` and `"d"` first in every JSON object.
  /// 2. Injects `"fillEnabled": true` on `"ty": "fl"` when omitted.
  static Uint8List normalizeLottieBytes(Uint8List raw) {
    try {
      final decoded = jsonDecode(utf8.decode(raw));
      if (decoded is! Map<String, dynamic>) return raw;
      Object? visit(Object? node) {
        if (node is Map<String, dynamic>) {
          final out = <String, dynamic>{};
          if (node.containsKey('ty')) {
            out['ty'] = node['ty'];
            if (!node.containsKey('nm') || node['nm'] == null) {
              out['nm'] = '${node['ty']}';
            }
          }
          if (node.containsKey('d')) out['d'] = visit(node['d']);
          if (node['ty'] == 'fl' && !node.containsKey('fillEnabled')) {
            out['fillEnabled'] = true;
          }
          for (final entry in node.entries) {
            if (entry.key == 'ty' || entry.key == 'd') continue;
            out[entry.key] = visit(entry.value);
          }
          return out;
        } else if (node is List) {
          return node.map(visit).toList(growable: false);
        }
        return node;
      }

      return Uint8List.fromList(utf8.encode(jsonEncode(visit(decoded))));
    } catch (_) {
      return raw;
    }
  }

  /// Resolves a normalized `[start, end]` range in `[0.0, 1.0]` for [markerName].
  /// Supports duration markers (`dr > 0`), point markers (`dr == 0`, extending
  /// to the next sorted marker's start frame or `1.0`), and extended-mood fallbacks.
  static (double start, double end) resolveMarkerRange(
    LottieComposition comp,
    String? markerName,
  ) {
    final trimmed = markerName?.trim();
    if (trimmed == null || trimmed.isEmpty) {
      return (0.0, 1.0);
    }
    var marker = comp.getMarker(trimmed);
    if (marker == null) {
      final fallback = _extendedMoodFallbacks[trimmed.toLowerCase()];
      if (fallback != null) {
        marker = comp.getMarker(fallback);
      }
    }
    if (marker == null) {
      return (0.0, 1.0);
    }
    final start = marker.start.clamp(0.0, 1.0);
    if (marker.end > marker.start) {
      return (start, marker.end.clamp(start, 1.0));
    }
    final sorted = List<Marker>.of(comp.markers)
      ..sort((a, b) => a.start.compareTo(b.start));
    for (final candidate in sorted) {
      if (candidate.start > marker.start + 1e-6) {
        return (start, candidate.start.clamp(start, 1.0));
      }
    }
    return (start, 1.0);
  }

  @override
  State<IcLottie> createState() => _IcLottieState();
}

final class _IcLottieState extends State<IcLottie>
    with TickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(vsync: this);
  late final AnimationController _transitionController = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 160),
    value: 1.0,
  );
  late final Animation<double> _transitionScale = TweenSequence<double>([
    TweenSequenceItem(
      tween: Tween(
        begin: 0.93,
        end: 1.03,
      ).chain(CurveTween(curve: Curves.easeOutCubic)),
      weight: 60,
    ),
    TweenSequenceItem(
      tween: Tween(
        begin: 1.03,
        end: 1.0,
      ).chain(CurveTween(curve: Curves.easeInOut)),
      weight: 40,
    ),
  ]).animate(_transitionController);
  late final Animation<double> _transitionOpacity =
      Tween<double>(begin: 0.78, end: 1.0).animate(
        CurvedAnimation(parent: _transitionController, curve: Curves.easeOut),
      );
  LottieComposition? _composition;
  Uint8List? _normalizedBytes;
  Uint8List? _cachedDotLottieRaw;
  Uint8List? _cachedDotLottieNorm;
  bool _failed = false;
  bool? _lastReducedMotion;
  int _playbackGen = 0;

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  @override
  void initState() {
    super.initState();
    _loadAsset();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final reduced = IcTheme.maybeOf(context)?.motion.isReduced ?? false;
    if (_lastReducedMotion != reduced) {
      _lastReducedMotion = reduced;
      if (_composition != null) {
        _applyPlayback(_composition!, isTransition: true);
      }
    }
  }

  @override
  void didUpdateWidget(covariant IcLottie oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.asset != widget.asset) {
      _composition = null;
      _cachedDotLottieRaw = null;
      _cachedDotLottieNorm = null;
      _playbackGen++;
      _controller.reset();
      _loadAsset();
      return;
    }
    if (_composition != null &&
        (oldWidget.markerName != widget.markerName ||
            oldWidget.loopMarkerName != widget.loopMarkerName ||
            oldWidget.loop != widget.loop ||
            oldWidget.autoplay != widget.autoplay ||
            oldWidget.speed != widget.speed)) {
      _applyPlayback(_composition!, isTransition: true);
    }
  }

  Future<void> _loadAsset() async {
    if (widget.asset.endsWith('.lottie')) return;
    try {
      final data = await rootBundle.load(widget.asset);
      final normalized = IcLottie.normalizeLottieBytes(
        data.buffer.asUint8List(),
      );
      if (!mounted) return;
      setState(() {
        _normalizedBytes = normalized;
        _failed = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() => _failed = true);
    }
  }

  Duration _segmentPeriod(LottieComposition comp, double start, double end) {
    final fraction = (end - start).clamp(0.01, 1.0);
    final segmentMs =
        (comp.duration.inMilliseconds * fraction / widget.speed.clamp(0.1, 4.0))
            .round()
            .clamp(16, 60000);
    return Duration(milliseconds: segmentMs);
  }

  void _onLoaded(LottieComposition comp) {
    _composition = comp;
    _applyPlayback(comp, isTransition: false);
  }

  void _applyPlayback(LottieComposition comp, {required bool isTransition}) {
    final gen = ++_playbackGen;
    final t = IcTheme.maybeOf(context);
    final themeReduced = t != null && t.motion.isReduced;
    final suppressPlayback =
        themeReduced ||
        (_isTestBinding && !IcLottie.debugAllowAnimationInTests);
    final (start, end) = IcLottie.resolveMarkerRange(comp, widget.markerName);
    final period = _segmentPeriod(comp, start, end);
    _controller.duration = period;

    if (suppressPlayback || !widget.autoplay) {
      _controller.stop();
      _controller.value = themeReduced ? 0.0 : (widget.loop ? start : end);
      _transitionController.value = 1.0;
      return;
    }
    if (isTransition) {
      _transitionController.forward(from: 0.0);
    }
    if (widget.loop) {
      _controller.repeat(min: start, max: end, period: period);
      return;
    }
    if (!isTransition || _controller.value < start || _controller.value > end) {
      _controller.value = start;
    }
    _controller.animateTo(end, duration: period).then((_) {
      if (!mounted || gen != _playbackGen || _composition == null) return;
      final loopName = widget.loopMarkerName?.trim();
      if (loopName == null || loopName.isEmpty) return;
      final (lStart, lEnd) = IcLottie.resolveMarkerRange(
        _composition!,
        loopName,
      );
      final lPeriod = _segmentPeriod(_composition!, lStart, lEnd);
      _controller.repeat(min: lStart, max: lEnd, period: lPeriod);
    });
  }

  @override
  void dispose() {
    _playbackGen++;
    _transitionController.dispose();
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final delegates = IcLottie.buildThemeDelegates(
      t,
      adaptThemeColors: widget.adaptThemeColors,
      colorPalette: widget.colorPalette,
    );

    Widget fallback() => SizedBox(
      width: widget.width,
      height: widget.height,
      child: Center(
        child: IcIcon(
          name: widget.fallbackIcon,
          size: widget.width * 0.55,
          color: t.colors.accent,
        ),
      ),
    );

    Widget child;
    if (_failed) {
      child = fallback();
    } else if (widget.asset.endsWith('.lottie')) {
      child = DotLottieLoader.fromAsset(
        widget.asset,
        frameBuilder: (_, dotlottie) {
          if (dotlottie == null || dotlottie.animations.isEmpty) {
            return fallback();
          }
          final rawAnim =
              (widget.markerName != null &&
                  dotlottie.animations.containsKey(widget.markerName))
              ? dotlottie.animations[widget.markerName]!
              : dotlottie.animations.values.first;
          if (!identical(rawAnim, _cachedDotLottieRaw)) {
            _cachedDotLottieRaw = rawAnim;
            _cachedDotLottieNorm = IcLottie.normalizeLottieBytes(rawAnim);
          }
          return Lottie.memory(
            _cachedDotLottieNorm!,
            controller: _controller,
            delegates: delegates,
            width: widget.width,
            height: widget.height,
            fit: BoxFit.contain,
            onLoaded: _onLoaded,
            errorBuilder: (_, _, _) => fallback(),
          );
        },
      );
    } else if (_normalizedBytes != null) {
      child = Lottie.memory(
        _normalizedBytes!,
        controller: _controller,
        delegates: delegates,
        width: widget.width,
        height: widget.height,
        fit: BoxFit.contain,
        onLoaded: _onLoaded,
        errorBuilder: (_, _, _) => fallback(),
      );
    } else {
      child = fallback();
    }

    final animated = AnimatedBuilder(
      animation: _transitionController,
      builder: (_, inner) => Opacity(
        opacity: _transitionOpacity.value,
        child: Transform.scale(scale: _transitionScale.value, child: inner),
      ),
      child: child,
    );

    if (widget.semanticsLabel != null) {
      return Semantics(label: widget.semanticsLabel, child: animated);
    }
    return animated;
  }
}
