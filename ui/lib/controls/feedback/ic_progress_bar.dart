import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Determinate or indeterminate progress bar (UI Kit V8 Page 06b).
final class IcProgressBar extends StatefulWidget {
  const IcProgressBar({
    super.key,
    this.value,
    this.label,
    this.showLabel = true,
    this.tone = IcStatusTone.accent,
    this.height = 6,
    this.animate = true,
  });

  final double? value;
  final String? label;
  final bool showLabel;
  final IcStatusTone tone;
  final double height;
  final bool animate;

  @override
  State<IcProgressBar> createState() => _IcProgressBarState();
}

final class _IcProgressBarState extends State<IcProgressBar>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 1400),
  );

  void _syncAnimation(bool reduced) {
    final shouldRun = widget.value == null && widget.animate && !reduced;
    if (shouldRun && !_controller.isAnimating) {
      _controller.repeat();
    } else if (!shouldRun) {
      if (_controller.isAnimating) _controller.stop();
      if (reduced || !widget.animate) _controller.value = 0.0;
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncAnimation(IcTheme.of(context).motion.isReduced);
  }

  @override
  void didUpdateWidget(IcProgressBar old) {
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
    final (_, fg, _) = t.colors.toneColors(widget.tone);
    final radius = BorderRadius.circular(widget.height / 2);
    final determinate = widget.value != null;
    final clamped = (widget.value ?? 0.0).clamp(0.0, 1.0);
    final trailingText = determinate
        ? (widget.label ?? '${(clamped * 100).round()}%')
        : (widget.label ?? 'Syncing...');

    return Semantics(
      label: widget.showLabel ? null : trailingText,
      value: determinate ? '${(clamped * 100).round()}%' : null,
      child: Row(
        spacing: t.space.p12,
        children: [
          Expanded(
            child: ClipRRect(
              borderRadius: radius,
              child: Container(
                height: widget.height,
                color: t.colors.recessed,
                child: determinate
                    ? Align(
                        alignment: Alignment.centerLeft,
                        child: FractionallySizedBox(
                          widthFactor: clamped,
                          child: Container(
                            height: widget.height,
                            decoration: BoxDecoration(
                              color: fg,
                              borderRadius: radius,
                            ),
                          ),
                        ),
                      )
                    : AnimatedBuilder(
                        animation: _controller,
                        builder: (_, _) {
                          final pos = _controller.isAnimating
                              ? (_controller.value * 2.0 - 1.0)
                              : 0.0;
                          return Align(
                            alignment: Alignment(pos, 0),
                            child: FractionallySizedBox(
                              widthFactor: 0.26,
                              child: Container(
                                height: widget.height,
                                decoration: BoxDecoration(
                                  color: fg,
                                  borderRadius: radius,
                                ),
                              ),
                            ),
                          );
                        },
                      ),
              ),
            ),
          ),
          if (widget.showLabel)
            Text(
              trailingText,
              style: determinate
                  ? t.type.codeInline.copyWith(
                      fontSize: 11,
                      fontWeight: FontWeight.w600,
                      color: t.colors.ink,
                    )
                  : t.type.codeInline.copyWith(
                      fontSize: 11,
                      color: t.colors.inkMuted,
                    ),
            ),
        ],
      ),
    );
  }
}
