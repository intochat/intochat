import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Shimmering skeleton placeholder block (UI Kit V8 Page 06b).
final class IcSkeleton extends StatefulWidget {
  const IcSkeleton({
    super.key,
    this.width,
    this.height = 12,
    this.borderRadius,
    this.circle = false,
    this.animate = true,
  });

  final double? width;
  final double height;
  final double? borderRadius;
  final bool circle;
  final bool animate;

  @override
  State<IcSkeleton> createState() => _IcSkeletonState();
}

final class _IcSkeletonState extends State<IcSkeleton>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 1100),
  );

  void _syncAnimation(bool reduced) {
    final shouldRun = widget.animate && !reduced;
    if (shouldRun && !_controller.isAnimating) {
      _controller.repeat(reverse: true);
    } else if (!shouldRun && _controller.isAnimating) {
      _controller.stop();
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncAnimation(IcTheme.of(context).motion.isReduced);
  }

  @override
  void didUpdateWidget(IcSkeleton old) {
    super.didUpdateWidget(old);
    _syncAnimation(IcTheme.of(context).motion.isReduced);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final box = Container(
      width: widget.circle ? widget.height : widget.width,
      height: widget.height,
      decoration: BoxDecoration(
        color: t.colors.border,
        shape: widget.circle ? BoxShape.circle : BoxShape.rectangle,
        borderRadius: widget.circle
            ? null
            : BorderRadius.circular(widget.borderRadius ?? t.radii.bar),
      ),
    );
    if (!widget.animate || t.motion.isReduced) return box;

    return AnimatedBuilder(
      animation: _controller,
      builder: (_, child) => Opacity(
        opacity: 0.55 + (_controller.value * 0.45),
        child: child,
      ),
      child: box,
    );
  }
}

/// Framed skeleton list-row placeholder card (UI Kit V8 Page 06b).
final class IcSkeletonRow extends StatelessWidget {
  const IcSkeletonRow({super.key, this.animate = true});

  final bool animate;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        spacing: t.space.p12,
        children: [
          IcSkeleton(height: 36, circle: true, animate: animate),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: t.space.p6,
              children: [
                IcSkeleton(width: 180, height: 10, animate: animate),
                IcSkeleton(width: 260, height: 8, animate: animate),
              ],
            ),
          ),
          IcSkeleton(
            width: 52,
            height: 22,
            borderRadius: t.radii.sm,
            animate: animate,
          ),
        ],
      ),
    );
  }
}
