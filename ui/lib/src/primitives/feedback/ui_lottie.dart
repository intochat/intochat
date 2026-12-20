import 'dart:convert';
import 'dart:typed_data';

import 'package:dotlottie_loader/dotlottie_loader.dart';
import 'package:flutter/material.dart';
import 'package:lottie/lottie.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../core/transition_primitives.dart';

final class UiLottie extends StatefulWidget {
  const UiLottie({
    super.key,
    required this.asset,
    this.width = 48,
    this.height = 48,
    this.loop = true,
    this.autoplay = true,
    this.speed = 1.0,
    this.markerName,
    this.delegates,
    this.fallbackIcon,
    this.fallbackColor,
    this.semanticsLabel,
  });

  final String asset;
  final double width;
  final double height;
  final bool loop;
  final bool autoplay;
  final double speed;
  final String? markerName;
  final LottieDelegates? delegates;
  final String? fallbackIcon;
  final Color? fallbackColor;
  final String? semanticsLabel;

  /// Spec-compliant Lottie 5.x shim for `lottie-flutter`:
  /// 1. `ContentModelParser` is a single-pass streaming reader that discards
  ///    all keys before `"ty"`. EffectCraft serializes keys alphabetically,
  ///    placing `"ty"` near the end — so we hoist `"ty"` (and `"d"`) first.
  /// 2. `ShapeFillParser` defaults `fillEnabled` to `false` when omitted on
  ///    `"ty": "fl"`, whereas EffectCraft omits it to mean enabled (`true`).
  static Uint8List normalizeLottieBytes(Uint8List raw) {
    try {
      final decoded = jsonDecode(utf8.decode(raw));
      if (decoded is! Map<String, dynamic>) return raw;
      Object? visit(Object? node) {
        if (node is Map<String, dynamic>) {
          final out = <String, dynamic>{};
          if (node.containsKey('ty')) {
            out['ty'] = node['ty'];
          }
          if (node.containsKey('d')) {
            out['d'] = visit(node['d']);
          }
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

      final normalized = visit(decoded);
      return Uint8List.fromList(utf8.encode(jsonEncode(normalized)));
    } catch (_) {
      return raw;
    }
  }

  @override
  State<UiLottie> createState() => _UiLottieState();
}

class _UiLottieState extends State<UiLottie>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(vsync: this);
  LottieComposition? _composition;
  bool _loaded = false;

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  bool _animationsDisabled(BuildContext context) {
    if (_isTestBinding) return true;
    return UiMotion.effectiveDuration(
          context,
          const Duration(milliseconds: 100),
        ) ==
        Duration.zero;
  }

  void _syncPlayback(BuildContext context) {
    final disabled = _animationsDisabled(context);
    if (disabled) {
      if (_controller.isAnimating) _controller.stop();
      if (_controller.value != 0) _controller.reset();
      return;
    }
    if (!_loaded) return;
    if (!widget.autoplay) {
      if (_controller.isAnimating) _controller.stop();
      return;
    }
    final range = _resolveMarkerRange();
    if (range != null) {
      final (minVal, maxVal) = range;
      if (widget.loop) {
        _controller.repeat(min: minVal, max: maxVal);
      } else {
        _controller.value = minVal;
        _controller.animateTo(maxVal, duration: _controller.duration);
      }
      return;
    }
    if (widget.loop) {
      if (!_controller.isAnimating) _controller.repeat();
    } else if (!_controller.isAnimating && _controller.value == 0) {
      _controller.forward();
    }
  }

  (double, double)? _resolveMarkerRange() {
    final comp = _composition;
    final name = widget.markerName?.trim();
    if (comp == null || name == null || name.isEmpty) return null;
    final marker = comp.getMarker(name);
    if (marker == null) return null;
    final minVal = marker.start.clamp(0.0, 1.0);
    double maxVal = marker.end.clamp(minVal, 1.0);
    if (maxVal <= minVal + 0.0001) {
      // Point marker (dr == 0): span to the next marker's start, or 1.0 if last.
      final nextStarts =
          comp.markers
              .map((m) => m.start)
              .where((s) => s > minVal + 0.0001)
              .toList()
            ..sort();
      maxVal = nextStarts.isNotEmpty
          ? nextStarts.first.clamp(minVal, 1.0)
          : 1.0;
    }
    if (maxVal <= minVal + 0.0001) return null;
    return (minVal, maxVal);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncPlayback(context);
  }

  @override
  void didUpdateWidget(covariant UiLottie oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.asset != widget.asset) {
      _loaded = false;
      _controller.reset();
    }
    _syncPlayback(context);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  Widget _buildFallback(BuildContext context) {
    final c = UiColors.of(context);
    final iconName = widget.fallbackIcon?.trim();
    final glyph = (iconName != null && iconName.isNotEmpty)
        ? (uiIcon(iconName) ?? LucideIcons.sparkles)
        : LucideIcons.sparkles;
    final size = (widget.width < widget.height ? widget.width : widget.height)
        .clamp(14.0, 48.0);
    return SizedBox(
      width: widget.width,
      height: widget.height,
      child: Center(
        child: Icon(
          glyph,
          size: size * 0.6,
          color: widget.fallbackColor ?? c.accent,
        ),
      ),
    );
  }

  void _onLoaded(LottieComposition composition) {
    _composition = composition;
    final safeSpeed = widget.speed <= 0 ? 1.0 : widget.speed;
    final scaledMs = (composition.duration.inMilliseconds / safeSpeed)
        .round()
        .clamp(1, 600000);
    _controller.duration = Duration(milliseconds: scaledMs);
    _loaded = true;
    if (mounted) {
      _syncPlayback(context);
    }
  }

  @override
  Widget build(BuildContext context) {
    final asset = widget.asset.trim();
    final disabled = _animationsDisabled(context);
    final label = (widget.semanticsLabel ?? '').trim();

    Widget content;
    if (asset.isEmpty || disabled) {
      content = _buildFallback(context);
    } else if (asset.toLowerCase().endsWith('.lottie')) {
      content = SizedBox(
        width: widget.width,
        height: widget.height,
        child: DotLottieLoader.fromAsset(
          asset,
          frameBuilder: (ctx, dotlottie) {
            if (dotlottie == null || dotlottie.animations.isEmpty) {
              return _buildFallback(ctx);
            }
            return Lottie.memory(
              UiLottie.normalizeLottieBytes(dotlottie.animations.values.first),
              width: widget.width,
              height: widget.height,
              controller: _controller,
              delegates: widget.delegates,
              onLoaded: _onLoaded,
              errorBuilder: (c, _, _) => _buildFallback(c),
            );
          },
          errorBuilder: (ctx, _, _) => _buildFallback(ctx),
        ),
      );
    } else {
      content = Lottie.asset(
        asset,
        width: widget.width,
        height: widget.height,
        controller: _controller,
        delegates: widget.delegates,
        onLoaded: _onLoaded,
        errorBuilder: (c, _, _) => _buildFallback(c),
      );
    }

    if (label.isEmpty) return content;
    return Semantics(label: label, image: true, child: content);
  }
}
