import 'package:flutter/material.dart';

import '../../theme/mix/mix_tokens.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Shared motion helpers and reduced-motion duration resolver (`ITransitions`).
///
/// Wraps [UiMotion] (cross-fade / identity swapper) alongside [effectiveDuration]
/// so animations collapse cleanly to [Duration.zero] whenever platform
/// reduced motion (`MediaQuery.disableAnimationsOf`) or user `motion == 'reduced'`
/// is active (`DESIGN.md` §7).
class UiMotion extends StatefulWidget {
  const UiMotion({
    super.key,
    required this.contentKey,
    required this.child,
    this.animate = true,
  });

  final Object contentKey;
  final Widget child;
  final bool animate;

  /// Resolves [base] duration while honouring platform `disableAnimations` and
  /// explicit or inherited user `motion == 'reduced'` preferences.
  static Duration effectiveDuration(
    BuildContext context,
    Duration base, {
    String? motionPreference,
  }) {
    if (MediaQuery.maybeDisableAnimationsOf(context) ?? false) {
      return Duration.zero;
    }
    final pref = motionPreference?.trim().toLowerCase();
    if (pref == 'reduced' || pref == 'none' || pref == 'off') {
      return Duration.zero;
    }
    final seeds = UiThemeSeedsController.maybeOf(context)?.seeds;
    if (seeds != null) {
      if (seeds.motion == UiMotionMode.reduced) return Duration.zero;
      if (seeds.motion == UiMotionMode.snappy && pref != 'spring') {
        return Duration(
          milliseconds: (base.inMilliseconds * seeds.motion.durationFactor)
              .round(),
        );
      }
    }
    return base;
  }

  /// Resolves a wire curve token (`"ease-out-cubic"`, `"ease"`, `"spring"`)
  /// into its canonical Flutter [Curve].
  static Curve resolveCurve(String? curve) =>
      switch (curve?.trim().toLowerCase()) {
        'spring' => UiMotionTokens.spring,
        'ease' => UiMotionTokens.ease,
        _ => Curves.easeOutCubic,
      };

  @override
  State<UiMotion> createState() => _UiMotionState();
}

class _UiMotionState extends State<UiMotion>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    value: 1,
  );
  late final Animation<double> _opacity = _controller.drive(
    CurveTween(curve: Curves.easeOutCubic),
  );

  bool get _enabled =>
      widget.animate &&
      UiMotion.effectiveDuration(context, UiTokens.of(context).standard) >
          Duration.zero;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _controller.duration = UiMotion.effectiveDuration(
      context,
      UiTokens.of(context).standard,
    );
    if (!_enabled) _controller.value = 1;
  }

  @override
  void didUpdateWidget(UiMotion oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!_enabled) {
      _controller.value = 1;
    } else if (widget.contentKey != oldWidget.contentKey) {
      _controller.forward(from: 0);
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => FadeTransition(
    opacity: _opacity,
    child: KeyedSubtree(key: ValueKey(widget.contentKey), child: widget.child),
  );
}

/// Fade-through transition (`DESIGN.md` §7, `ViewTransition.FadeThrough`):
/// fades in with a subtle `0.97 -> 1.0` scale, starting settled on mount and
/// collapsing cleanly under reduced motion.
class UiFadeThroughTransition extends StatefulWidget {
  const UiFadeThroughTransition({
    super.key,
    required this.contentKey,
    required this.child,
    this.duration = const Duration(milliseconds: 220),
    this.curve = Curves.easeOutCubic,
    this.motionPreference,
  });

  final Object contentKey;
  final Widget child;
  final Duration duration;
  final Curve curve;
  final String? motionPreference;

  @override
  State<UiFadeThroughTransition> createState() =>
      _UiFadeThroughTransitionState();
}

class _UiFadeThroughTransitionState extends State<UiFadeThroughTransition>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: widget.duration,
    value: 1,
  );
  late CurvedAnimation _curved = CurvedAnimation(
    parent: _controller,
    curve: widget.curve,
  );

  Duration get _effective => UiMotion.effectiveDuration(
    context,
    widget.duration,
    motionPreference: widget.motionPreference,
  );

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final effective = _effective;
    _controller.duration = effective;
    if (effective == Duration.zero) {
      _controller.value = 1;
    }
  }

  @override
  void didUpdateWidget(covariant UiFadeThroughTransition oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.curve != widget.curve) {
      _curved.dispose();
      _curved = CurvedAnimation(parent: _controller, curve: widget.curve);
    }
    final effective = _effective;
    _controller.duration = effective;
    if (effective == Duration.zero) {
      if (_controller.isAnimating) _controller.stop();
      _controller.value = 1;
    } else if (widget.contentKey != oldWidget.contentKey) {
      _controller.forward(from: 0);
    }
  }

  @override
  void dispose() {
    _curved.dispose();
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final keyed = KeyedSubtree(
      key: ValueKey(widget.contentKey),
      child: widget.child,
    );
    if (_effective == Duration.zero) return keyed;
    return FadeTransition(
      opacity: _curved,
      child: ScaleTransition(
        scale: Tween<double>(begin: 0.97, end: 1.0).animate(_curved),
        child: keyed,
      ),
    );
  }
}

/// Shared-axis transition (`ViewTransition.SharedAxisX` / `SharedAxisZ`):
/// horizontal slide or depth scale paired with fade, collapsing to instant swap
/// under reduced motion.
class UiSharedAxisTransition extends StatefulWidget {
  const UiSharedAxisTransition({
    super.key,
    required this.contentKey,
    required this.child,
    this.axis = Axis.horizontal,
    this.reverse = false,
    this.duration = const Duration(milliseconds: 220),
    this.curve = Curves.easeOutCubic,
    this.motionPreference,
  });

  final Object contentKey;
  final Widget child;
  final Axis axis;
  final bool reverse;
  final Duration duration;
  final Curve curve;
  final String? motionPreference;

  @override
  State<UiSharedAxisTransition> createState() => _UiSharedAxisTransitionState();
}

class _UiSharedAxisTransitionState extends State<UiSharedAxisTransition>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: widget.duration,
    value: 1,
  );
  late CurvedAnimation _curved = CurvedAnimation(
    parent: _controller,
    curve: widget.curve,
  );

  Duration get _effective => UiMotion.effectiveDuration(
    context,
    widget.duration,
    motionPreference: widget.motionPreference,
  );

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final effective = _effective;
    _controller.duration = effective;
    if (effective == Duration.zero) {
      _controller.value = 1;
    }
  }

  @override
  void didUpdateWidget(covariant UiSharedAxisTransition oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.curve != widget.curve) {
      _curved.dispose();
      _curved = CurvedAnimation(parent: _controller, curve: widget.curve);
    }
    final effective = _effective;
    _controller.duration = effective;
    if (effective == Duration.zero) {
      if (_controller.isAnimating) _controller.stop();
      _controller.value = 1;
    } else if (widget.contentKey != oldWidget.contentKey) {
      _controller.forward(from: 0);
    }
  }

  @override
  void dispose() {
    _curved.dispose();
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final keyed = KeyedSubtree(
      key: ValueKey(widget.contentKey),
      child: widget.child,
    );
    if (_effective == Duration.zero) return keyed;
    final sign = widget.reverse ? -1.0 : 1.0;
    final offsetBegin = widget.axis == Axis.horizontal
        ? Offset(0.035 * sign, 0)
        : Offset(0, 0.035 * sign);
    return FadeTransition(
      opacity: _curved,
      child: SlideTransition(
        position: Tween<Offset>(
          begin: offsetBegin,
          end: Offset.zero,
        ).animate(_curved),
        child: keyed,
      ),
    );
  }
}

/// Shared-element hero/morph wrapper (`ViewTransition.HeroMorph`) tagging
/// matching shells, tiles, or cards across navigation/window boundaries while
/// staying a transparent pass-through when [sharedElementKey] is empty or
/// reduced motion is active.
class UiHeroShellWrapper extends StatelessWidget {
  const UiHeroShellWrapper({
    super.key,
    required this.sharedElementKey,
    required this.child,
    this.motionPreference,
  });

  final String? sharedElementKey;
  final Widget child;
  final String? motionPreference;

  @override
  Widget build(BuildContext context) {
    final tag = sharedElementKey?.trim();
    if (tag == null || tag.isEmpty) return child;
    final effective = UiMotion.effectiveDuration(
      context,
      UiTokens.of(context).motionMorph,
      motionPreference: motionPreference,
    );
    if (effective == Duration.zero) return child;
    return Hero(
      tag: 'intochat-hero:$tag',
      flightShuttleBuilder:
          (
            flightContext,
            animation,
            flightDirection,
            fromHeroContext,
            toHeroContext,
          ) => Material(
            type: MaterialType.transparency,
            child: toHeroContext.widget,
          ),
      child: child,
    );
  }
}
