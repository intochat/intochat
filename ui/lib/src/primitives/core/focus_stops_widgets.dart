part of 'focus_stops.dart';

class _Notifier extends ChangeNotifier {
  void ping() => notifyListeners();
}

class _GroupScope extends InheritedNotifier<_Notifier> {
  const _GroupScope({
    required this.state,
    required super.notifier,
    required super.child,
  });

  final PromptKeysState state;
}

class StopView {
  const StopView({this.selected = false, this.groupFocused = false});

  final bool selected;
  final bool groupFocused;
}

class Stop extends StatefulWidget {
  const Stop({
    super.key,
    required this.builder,
    this.onActivate,
    this.number,
    this.isDefault = false,
    this.chat = false,
    this.onArrow,
  });

  final Widget Function(BuildContext context, StopView view) builder;
  final VoidCallback? onActivate;
  final int? number;
  final bool isDefault;
  final bool chat;
  final ValueChanged<int>? onArrow;

  @override
  State<Stop> createState() => _StopState();
}

class _StopState extends State<Stop> {
  PromptKeysState? _group;

  bool get enabled => widget.onActivate != null || widget.onArrow != null;

  void run() => widget.onActivate?.call();

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final g = PromptKeys.maybeOf(context);
    if (g != _group) {
      _group?._unregister(this);
      _group = g;
      g?._register(this);
    }
  }

  @override
  void dispose() {
    _group?._unregister(this);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final g = PromptKeys.maybeOf(context);
    final focused = g != null && g.focused;
    final selected = focused && g._selected == this;
    return Semantics(
      button: widget.onActivate != null,
      selected: selected,
      focused: selected,
      onTap: widget.onActivate,
      child: widget.builder(
        context,
        StopView(selected: selected, groupFocused: focused),
      ),
    );
  }
}

class SelectionRing extends StatelessWidget {
  const SelectionRing({
    super.key,
    required this.on,
    required this.child,
    this.radius,
  });

  final bool on;
  final Widget child;
  final double? radius;

  @override
  Widget build(BuildContext context) {
    if (!on) return child;
    final c = UiColors.of(context);
    return CustomPaint(
      foregroundPainter: _RingPainter(
        accent: c.accent,
        ring: c.ring,
        radius: radius ?? UiTokens.of(context).button,
      ),
      child: child,
    );
  }
}

class _RingPainter extends CustomPainter {
  _RingPainter({
    required this.accent,
    required this.ring,
    required this.radius,
  });

  final Color accent;
  final Color ring;
  final double radius;

  @override
  void paint(Canvas canvas, Size size) {
    final r = RRect.fromRectAndRadius(
      Offset.zero & size,
      Radius.circular(radius),
    );
    canvas.drawRRect(
      r.inflate(2.25),
      Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 3
        ..color = ring,
    );
    canvas.drawRRect(
      r.deflate(0.75),
      Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 1.5
        ..color = accent,
    );
  }

  @override
  bool shouldRepaint(_RingPainter old) =>
      old.accent != accent || old.ring != ring || old.radius != radius;
}
