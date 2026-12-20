import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart' hide Focus;
import 'package:flutter/scheduler.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/living_mascot.dart';

part 'presence_layer_view.dart';

const presenceFlight = Duration(milliseconds: 420);

class PresenceLayer extends StatefulWidget {
  const PresenceLayer({
    super.key,
    required this.presence,
    required this.enabled,
    required this.onAction,
    required this.onOpenIno,
    this.onHoldToTalkChanged,
    this.registry,
  });

  final Stream<Presence> presence;
  final bool enabled;
  final void Function(FocusAction) onAction;
  final VoidCallback onOpenIno;
  final ValueChanged<bool>? onHoldToTalkChanged;

  final FocusRegistry? registry;

  @override
  State<PresenceLayer> createState() => PresenceLayerState();
}

class PresenceLayerState extends State<PresenceLayer>
    with SingleTickerProviderStateMixin {
  static const double sphereRadius = 28;

  StreamSubscription<Presence>? _sub;
  Presence? _presence;
  bool _dropped = false;
  late final Ticker _ticker = createTicker(_tick);
  Duration _lastTick = Duration.zero;

  final ValueNotifier<Offset?> _center = ValueNotifier(null);
  Size _size = Size.zero;
  double _clock = 0;
  Offset? _anchor;

  Offset? _flightFrom, _flightTo;
  double _flightElapsed = 0;

  Rect? _ring;
  FocusTone _tone = FocusTone.info;
  String? _toast;
  Timer? _toastTimer;
  bool _holdingToTalk = false;

  FocusRegistry get _registry => widget.registry ?? FocusRegistry.instance;

  PresenceState get state => _dropped
      ? PresenceState.disconnected
      : (_presence?.state ?? PresenceState.idle);
  String? get neuronKind => _presence?.neuronKind;

  bool get _isFloatingActive => true;

  Offset? get sphereCenter => _center.value;

  Rect? get ringRect => _ring;
  bool get reducedMotion =>
      UiMotion.effectiveDuration(context, presenceFlight) == Duration.zero;

  Offset get _dockAnchor => Offset(
    (_size.width - sphereRadius - 20).clamp(sphereRadius, _size.width),
    (_size.height - sphereRadius - IcFoundation.osBarHeight - 28).clamp(
      0.0,
      _size.height,
    ),
  );

  @override
  void initState() {
    super.initState();
    _listen();
  }

  void _syncTicker() {
    final needsTick =
        !reducedMotion &&
        (_flightTo != null ||
            (_ring == null && state == PresenceState.searching));
    if (needsTick) {
      if (!_ticker.isActive) {
        _lastTick = Duration.zero;
        _ticker.start();
      }
    } else if (_ticker.isActive) {
      _ticker.stop();
    }
  }

  @override
  void didUpdateWidget(PresenceLayer oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.presence != widget.presence) _listen();
  }

  void _listen() {
    _sub?.cancel();
    _dropped = false;
    _sub = widget.presence.listen(
      _apply,
      onError: (Object _) => _drop(),
      onDone: _drop,
    );
  }

  void _drop() {
    if (!mounted) return;
    setState(() => _dropped = true);
  }

  void _apply(Presence next) {
    if (!mounted) return;
    final focusChanged =
        _presence?.focus?.target != next.focus?.target ||
        _presence?.focus?.tone != next.focus?.tone;
    setState(() {
      _presence = next;
      _dropped = false;
    });
    if (!_isFloatingActive) {
      _anchor = null;
      _center.value = null;
    } else if (_center.value == null && !_size.isEmpty) {
      _center.value = _dockAnchor;
    }
    _syncTicker();
    if (focusChanged || next.focus == null) {
      SchedulerBinding.instance.addPostFrameCallback((_) => _focus(next.focus));
    }
  }

  void _focus(Focus? focus) {
    if (!mounted) return;
    if (focus == null) {
      setState(() {
        _ring = null;
        _flightFrom = _flightTo = null;
      });
      if (!_isFloatingActive) _center.value = null;
      _syncTicker();
      return;
    }
    final rect = _resolve(focus.target);
    if (rect == null) {
      setState(() => _ring = null);
      _showToast(focus.reason);
      _syncTicker();
      return;
    }
    final from = _center.value ?? (_size.isEmpty ? rect.center : _dockAnchor);
    final corner = _nearestCorner(rect, from);
    setState(() {
      _ring = rect;
      _tone = focus.tone;
    });
    if (reducedMotion) {
      _flightFrom = _flightTo = null;
      _center.value = corner;
    } else {
      _flightFrom = from;
      _flightTo = corner;
      _flightElapsed = 0;
    }
    _syncTicker();
  }

  Rect? _resolve(String target) {
    final direct = _local(_registry.resolve(target));
    if (direct != null || target.startsWith('window:')) return direct;
    final app = RegExp(r'apps/([^/]+)').firstMatch(target)?.group(1);
    return app == null ? null : _local(_registry.resolve('window:$app'));
  }

  Rect? _local(Rect? global) {
    if (global == null) return null;
    final box = context.findRenderObject();
    if (box is! RenderBox || !box.hasSize) return global;
    return global.shift(box.globalToLocal(Offset.zero));
  }

  Offset _nearestCorner(Rect rect, Offset from) {
    final corners = [
      rect.topLeft,
      rect.topRight,
      rect.bottomLeft,
      rect.bottomRight,
    ];
    corners.sort(
      (a, b) =>
          (a - from).distanceSquared.compareTo((b - from).distanceSquared),
    );
    return corners.first;
  }

  void _showToast(String reason) {
    _toastTimer?.cancel();
    setState(() => _toast = reason);
    _toastTimer = Timer(const Duration(seconds: 4), () {
      if (mounted) setState(() => _toast = null);
    });
  }

  void _tick(Duration elapsed) {
    final dt = (elapsed - _lastTick).inMicroseconds / 1e6;
    _lastTick = elapsed;
    if (!mounted || _size.isEmpty) return;
    _clock += dt;
    if (_flightFrom != null && _flightTo != null) {
      _flightElapsed += dt;
      final t = (_flightElapsed / (presenceFlight.inMicroseconds / 1e6)).clamp(
        0.0,
        1.0,
      );
      _center.value = Offset.lerp(
        _flightFrom,
        _flightTo,
        Curves.easeOutCubic.transform(t),
      );
      if (t >= 1) {
        _flightFrom = _flightTo = null;
        _syncTicker();
      }
      return;
    }
    if (_ring != null || reducedMotion) {
      _syncTicker();
      return;
    }
    if (state == PresenceState.searching) {
      _anchor ??= _center.value ?? _dockAnchor;
      _center.value = _anchor! + Offset(math.sin(_clock * 0.8) * 14, 0);
    } else {
      _anchor = null;
      _syncTicker();
    }
  }

  @override
  void dispose() {
    _sub?.cancel();
    _toastTimer?.cancel();
    _ticker.dispose();
    _center.dispose();
    super.dispose();
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildPresence(context);

  static List<Rect> _edges(Rect r) {
    const band = 10.0;
    return [
      Rect.fromLTRB(r.left - band, r.top - band, r.right + band, r.top + band),
      Rect.fromLTRB(
        r.left - band,
        r.bottom - band,
        r.right + band,
        r.bottom + band,
      ),
      Rect.fromLTRB(
        r.left - band,
        r.top + band,
        r.left + band,
        r.bottom - band,
      ),
      Rect.fromLTRB(
        r.right - band,
        r.top + band,
        r.right + band,
        r.bottom - band,
      ),
    ];
  }
}
