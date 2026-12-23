part of 'card_shell.dart';

class CardWorking extends StatelessWidget {
  const CardWorking({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      children: [
        WorkingSpinner(size: 15, color: c.textStrong),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            text,
            style: UiType.textStyle(
              13,
              weight: FontWeight.w500,
              color: c.textBody,
            ),
          ),
        ),
      ],
    );
  }
}

class CardError extends StatelessWidget {
  const CardError({
    super.key,
    required this.text,
    this.onRetry,
    this.retryLabel = 'Try again',
  });

  final String text;
  final VoidCallback? onRetry;
  final String retryLabel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.errorBg,
        borderRadius: BorderRadius.circular(UiTokens.of(context).button),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.only(top: 1),
            child: Icon(LucideIcons.triangleAlert, size: 15, color: c.error),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              text,
              style: UiType.textStyle(13, color: c.textBody, height: 1.45),
            ),
          ),
          if (onRetry != null) ...[
            const SizedBox(width: 10),
            UiMixButton.preset(
              label: retryLabel,
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: onRetry,
            ),
          ],
        ],
      ),
    );
  }
}

class Skeleton extends StatefulWidget {
  const Skeleton({super.key, required this.width, this.height = 12});

  final double width;
  final double height;

  @override
  State<Skeleton> createState() => _SkeletonState();
}

class _SkeletonState extends State<Skeleton>
    with SingleTickerProviderStateMixin {
  late final AnimationController _a = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 1100),
  )..repeat(reverse: true);

  @override
  void dispose() {
    _a.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final box = Container(
      width: widget.width,
      height: widget.height,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
      ),
    );
    if (MediaQuery.disableAnimationsOf(context)) return box;
    return FadeTransition(
      opacity: Tween(begin: 0.55, end: 1.0).animate(_a),
      child: box,
    );
  }
}
