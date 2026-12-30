import 'dart:convert';

import 'package:dotlottie_loader/dotlottie_loader.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lottie/lottie.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// First-class 60fps Bodymovin v5.7.4 & dotLottie widget for IntoChat OS.
/// Preserves EffectCraft JSON normalization (`ty`/`d` hoisting + `fillEnabled`).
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
  final String fallbackIcon;
  final String? semanticsLabel;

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
          if (node.containsKey('ty')) out['ty'] = node['ty'];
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
  /// Supports both duration markers (`dr > 0`) and point markers (`dr == 0`,
  /// extending to the next sorted marker's start frame or `1.0`).
  static (double start, double end) resolveMarkerRange(
    LottieComposition comp,
    String? markerName,
  ) {
    final trimmed = markerName?.trim();
    if (trimmed == null || trimmed.isEmpty) {
      return (0.0, 1.0);
    }
    final marker = comp.getMarker(trimmed);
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
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(vsync: this);
  LottieComposition? _composition;
  Uint8List? _normalizedBytes;
  bool _failed = false;

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  @override
  void initState() {
    super.initState();
    _loadAsset();
  }

  @override
  void didUpdateWidget(covariant IcLottie oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.asset != widget.asset) {
      _composition = null;
      _controller.reset();
      _loadAsset();
      return;
    }
    if (_composition != null &&
        (oldWidget.markerName != widget.markerName ||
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

  void _onLoaded(LottieComposition comp) {
    _composition = comp;
    _applyPlayback(comp, isTransition: false);
  }

  void _applyPlayback(LottieComposition comp, {required bool isTransition}) {
    final t = IcTheme.maybeOf(context);
    final reduced =
        _isTestBinding || (t != null && t.motion.micro == Duration.zero);
    final (start, end) = IcLottie.resolveMarkerRange(comp, widget.markerName);
    final fraction = (end - start).clamp(0.01, 1.0);
    final segmentMs =
        (comp.duration.inMilliseconds * fraction / widget.speed.clamp(0.1, 4.0))
            .round()
            .clamp(16, 60000);
    final period = Duration(milliseconds: segmentMs);
    _controller.duration = period;

    if (reduced || !widget.autoplay) {
      _controller.stop();
      _controller.value = widget.loop ? start : end;
      return;
    }
    if (widget.loop) {
      _controller.repeat(min: start, max: end, period: period);
      return;
    }
    if (!isTransition || _controller.value < start || _controller.value > end) {
      _controller.value = start;
    }
    _controller.animateTo(end, duration: period);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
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
          final rawAnim = (widget.markerName != null &&
                  dotlottie.animations.containsKey(widget.markerName))
              ? dotlottie.animations[widget.markerName]!
              : dotlottie.animations.values.first;
          final bytes = IcLottie.normalizeLottieBytes(rawAnim);
          return Lottie.memory(
            bytes,
            controller: _controller,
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
        width: widget.width,
        height: widget.height,
        fit: BoxFit.contain,
        onLoaded: _onLoaded,
        errorBuilder: (_, _, _) => fallback(),
      );
    } else {
      child = fallback();
    }

    if (widget.semanticsLabel != null) {
      return Semantics(label: widget.semanticsLabel, child: child);
    }
    return child;
  }
}
