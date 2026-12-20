part of 'neuron_ref.dart';

class _LiveChildMountTracker extends StatefulWidget {
  const _LiveChildMountTracker({
    super.key,
    required this.root,
    required this.childPath,
    required this.child,
  });

  final String root;
  final String childPath;
  final Widget child;

  @override
  State<_LiveChildMountTracker> createState() => _LiveChildMountTrackerState();
}

class _LiveChildMountTrackerState extends State<_LiveChildMountTracker> {
  @override
  void initState() {
    super.initState();
    LiveChildNeurons.instance.mount(widget.root, widget.childPath);
  }

  @override
  void didUpdateWidget(covariant _LiveChildMountTracker oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.root != widget.root ||
        oldWidget.childPath != widget.childPath) {
      LiveChildNeurons.instance.unmount(oldWidget.root, oldWidget.childPath);
      LiveChildNeurons.instance.mount(widget.root, widget.childPath);
    }
  }

  @override
  void dispose() {
    LiveChildNeurons.instance.unmount(widget.root, widget.childPath);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}

class _NeuronUriChip extends StatelessWidget {
  const _NeuronUriChip({required this.neuronUri});

  final String neuronUri;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      decoration: BoxDecoration(
        color: c.recessed,
        borderRadius: BorderRadius.circular(tokens.xs),
        border: Border.all(color: c.hairline),
      ),
      child: SelectableText(
        neuronUri,
        style: UiType.tabularStyle(
          12,
          weight: FontWeight.w600,
          color: c.accent,
        ).copyWith(letterSpacing: -0.1),
      ),
    );
  }
}

class EmbedGuardNotice extends StatelessWidget {
  const EmbedGuardNotice({
    super.key,
    required this.neuronUri,
    required this.message,
  });

  final String neuronUri;
  final String message;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: ValueKey('embed-guard:$neuronUri'),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.sm),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(LucideIcons.triangleAlert, size: 14, color: c.textMuted),
          const SizedBox(width: 8),
          Flexible(
            child: Text(
              message,
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ),
        ],
      ),
    );
  }
}

class EmbedSkeleton extends StatefulWidget {
  const EmbedSkeleton({super.key, this.compact = false});

  final bool compact;

  @override
  State<EmbedSkeleton> createState() => _EmbedSkeletonState();
}

class _EmbedSkeletonState extends State<EmbedSkeleton>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: UiTokens.defaults.skeleton,
  );

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  @override
  void initState() {
    super.initState();
    if (!_isTestBinding) {
      _controller.repeat(reverse: true);
    } else {
      _controller.value = 0.75;
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final disable = MediaQuery.maybeDisableAnimationsOf(context) ?? false;
    if (disable || _isTestBinding) {
      if (_controller.isAnimating) _controller.stop();
      _controller.value = 0.75;
    } else if (!_controller.isAnimating) {
      _controller.repeat(reverse: true);
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final barFactors = widget.compact
        ? const <double>[0.58, 0.36]
        : const <double>[0.45, 0.82, 0.64];

    return LayoutBuilder(
      builder: (context, constraints) => constraints.hasBoundedWidth
          ? _skeleton(c, tokens, barFactors)
          : SizedBox(width: 280, child: _skeleton(c, tokens, barFactors)),
    );
  }

  Widget _skeleton(UiColors c, UiTokens tokens, List<double> barFactors) {
    return Semantics(
      label: 'Loading view',
      child: AnimatedBuilder(
        animation: _controller,
        builder: (context, child) =>
            Opacity(opacity: 0.45 + (_controller.value * 0.55), child: child),
        child: Container(
          key: const ValueKey('embed-skeleton'),
          padding: EdgeInsets.symmetric(
            horizontal: widget.compact ? 12 : 16,
            vertical: widget.compact ? 10 : 14,
          ),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              for (var i = 0; i < barFactors.length; i++) ...[
                if (i > 0) const SizedBox(height: 8),
                FractionallySizedBox(
                  alignment: Alignment.centerLeft,
                  widthFactor: barFactors[i],
                  child: Container(
                    height: i == 0 ? 12 : 10,
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(tokens.xs),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
