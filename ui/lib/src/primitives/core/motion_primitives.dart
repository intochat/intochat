import 'package:flutter/widgets.dart';

import '../../theme/tokens/ui_tokens.dart';

/// Minimal spacing helper replacing ad-hoc `SizedBox(width/height)` calls.
class IcGap extends StatelessWidget {
  const IcGap(this.size, {super.key});

  const IcGap.xs({super.key}) : size = 6;
  const IcGap.sm({super.key}) : size = 8;
  const IcGap.md({super.key}) : size = 12;
  const IcGap.lg({super.key}) : size = 16;
  const IcGap.xl({super.key}) : size = 20;

  final double size;

  @override
  Widget build(BuildContext context) => SizedBox(width: size, height: size);
}

/// Lightweight tactile spring-scale wrapper for cards, pills, and buttons.
class IcPressable extends StatefulWidget {
  const IcPressable({
    super.key,
    required this.child,
    required this.onTap,
    this.pressedScale = 0.97,
  });

  final Widget child;
  final VoidCallback? onTap;
  final double pressedScale;

  @override
  State<IcPressable> createState() => _IcPressableState();
}

class _IcPressableState extends State<IcPressable> {
  bool _pressed = false;

  @override
  Widget build(BuildContext context) {
    final t = UiTokens.of(context);
    return GestureDetector(
      behavior: HitTestBehavior.opaque,
      onTapDown: widget.onTap == null
          ? null
          : (_) => setState(() => _pressed = true),
      onTapUp: widget.onTap == null
          ? null
          : (_) => setState(() => _pressed = false),
      onTapCancel: widget.onTap == null
          ? null
          : () => setState(() => _pressed = false),
      onTap: widget.onTap,
      child: AnimatedScale(
        scale: _pressed ? widget.pressedScale : 1.0,
        duration: t.fast,
        curve: t.spring,
        child: widget.child,
      ),
    );
  }
}
