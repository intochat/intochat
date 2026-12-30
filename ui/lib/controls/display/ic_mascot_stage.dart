import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_companion_stage_bridge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class MascotOrbitalNodeModel {
  const MascotOrbitalNodeModel({
    required this.key,
    required this.eyebrow,
    required this.title,
    this.subtitle,
    this.highlight = false,
    this.checked = true,
  });

  final String key;
  final String eyebrow;
  final String title;
  final String? subtitle;
  final bool highlight;
  final bool checked;
}

/// Living Companion stage with Carousel mode (luminous halo + neighbor previews
/// + pagination dots), Orbital mode (dashed orbit ring + capability cards),
/// and Docked-on-Desktop Portal Ring mode (Stage 5 Step-Out choreography).
/// Matches FigCraft Page 21 (`Root21_Day0Onboarding`) 1:1.
final class IcMascotStage extends StatefulWidget {
  const IcMascotStage({
    super.key,
    required this.activeMascotId,
    required this.lottieAsset,
    this.stateMarker = 'idle',
    this.caption,
    this.haloSize = 156,
    this.totalItems = 10,
    this.activeIndex = 0,
    this.prevLottieAsset,
    this.nextLottieAsset,
    this.onPrev,
    this.onNext,
    this.orbitalNodes = const [],
    this.onSelectOrbitalNode,
    this.dockedExternally = false,
    this.dockedCaption,
    this.adaptThemeColors = true,
    this.colorPalette,
  });

  final String activeMascotId;
  final String lottieAsset;
  final String? stateMarker;
  final String? caption;
  final double haloSize;
  final int totalItems;
  final int activeIndex;
  final String? prevLottieAsset;
  final String? nextLottieAsset;
  final VoidCallback? onPrev;
  final VoidCallback? onNext;
  final List<MascotOrbitalNodeModel> orbitalNodes;
  final ValueChanged<String>? onSelectOrbitalNode;
  final bool dockedExternally;
  final String? dockedCaption;
  final bool adaptThemeColors;
  final Map<String, String>? colorPalette;

  @override
  State<IcMascotStage> createState() => _IcMascotStageState();
}

final class _IcMascotStageState extends State<IcMascotStage> {
  final GlobalKey _haloKey = GlobalKey();
  CompanionStageBridge? _bridge;
  String? _transientMarker;
  Timer? _reactionTimer;

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _bridge = CompanionStageBridge.maybeOf(context);
    _scheduleAnchorSync();
  }

  @override
  void didUpdateWidget(covariant IcMascotStage oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.dockedExternally != widget.dockedExternally ||
        oldWidget.activeMascotId != widget.activeMascotId ||
        oldWidget.haloSize != widget.haloSize ||
        oldWidget.dockedCaption != widget.dockedCaption) {
      _scheduleAnchorSync();
    }
    if (oldWidget.activeMascotId != widget.activeMascotId && !_isTestBinding) {
      _reactionTimer?.cancel();
      setState(() => _transientMarker = 'wink');
      _reactionTimer = Timer(const Duration(milliseconds: 1100), () {
        if (mounted) setState(() => _transientMarker = null);
      });
    }
  }

  @override
  void dispose() {
    _reactionTimer?.cancel();
    _bridge?.onUnregisterStageAnchor();
    super.dispose();
  }

  void _scheduleAnchorSync() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      final bridge = _bridge ?? CompanionStageBridge.maybeOf(context);
      if (bridge == null) return;
      final renderObj = _haloKey.currentContext?.findRenderObject();
      if (renderObj is! RenderBox || !renderObj.hasSize) return;
      final center = renderObj.localToGlobal(
        renderObj.size.center(Offset.zero),
      );
      final t = IcTheme.of(context);
      final reduced = t.motion.micro == Duration.zero;
      bridge.onSyncStageAnchor(
        stageKey: widget.key?.toString() ?? widget.activeMascotId,
        mascotId: widget.activeMascotId,
        dockedExternally: widget.dockedExternally,
        haloCenterLogical: center,
        haloSize: widget.haloSize,
        reducedMotion: reduced,
        statusLabel: widget.dockedCaption,
      );
    });
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (widget.orbitalNodes.isNotEmpty) {
      return _buildOrbitalStage(t);
    }
    return _buildCarouselStage(t);
  }

  Widget _buildHalo(IcThemeData t, double size) {
    final bridge = CompanionStageBridge.maybeOf(context);
    if (bridge == null) {
      return _buildHaloFrame(t, size, showPortal: widget.dockedExternally);
    }
    return ValueListenableBuilder<bool>(
      valueListenable: bridge.orbDockedLocally,
      builder: (_, orbDockedLocally, _) {
        final showPortal = !orbDockedLocally;
        return _buildHaloFrame(t, size, showPortal: showPortal);
      },
    );
  }

  Widget _buildHaloFrame(
    IcThemeData t,
    double size, {
    required bool showPortal,
  }) {
    final effectiveDuration = t.motion.micro == Duration.zero
        ? Duration.zero
        : const Duration(milliseconds: 180);

    final liveMascot = Container(
      key: const ValueKey('mascot-halo:live'),
      width: size,
      height: size,
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(t.radii.pill),
        color: t.colors.accent.withValues(alpha: 0.08),
        border: Border.all(
          color: t.colors.accent.withValues(alpha: 0.72),
          width: 1.5,
        ),
        boxShadow: [
          BoxShadow(
            color: t.colors.accent.withValues(alpha: 0.14),
            blurRadius: 28,
            spreadRadius: 2,
          ),
        ],
      ),
      child: Center(
        child: IcLottie(
          asset: widget.lottieAsset,
          markerName: _transientMarker ?? widget.stateMarker,
          adaptThemeColors: widget.adaptThemeColors,
          colorPalette: IcLottie.parseColorPalette(widget.colorPalette),
          width: size * 0.78,
          height: size * 0.78,
          semanticsLabel: '${widget.activeMascotId} living companion',
        ),
      ),
    );

    final portalRing = Semantics(
      label:
          widget.dockedCaption ??
          '${widget.activeMascotId} is floating on your desktop',
      child: SizedBox(
        key: const ValueKey('mascot-halo:portal'),
        width: size,
        height: size,
        child: Stack(
          alignment: Alignment.center,
          children: [
            Container(
              width: size,
              height: size,
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(t.radii.pill),
                color: t.colors.accent.withValues(alpha: 0.04),
              ),
            ),
            CustomPaint(
              size: Size(size, size),
              painter: _DashedOrbitPainter(color: t.colors.accent),
            ),
            IcIcon(
              name: 'sparkles',
              size: size * 0.24,
              color: t.colors.accent.withValues(alpha: 0.72),
            ),
          ],
        ),
      ),
    );

    return KeyedSubtree(
      key: _haloKey,
      child: AnimatedSwitcher(
        duration: effectiveDuration,
        switchInCurve: Curves.easeOutCubic,
        switchOutCurve: Curves.easeInCubic,
        child: showPortal ? portalRing : liveMascot,
      ),
    );
  }

  Widget _buildNavCircleButton(
    IcThemeData t,
    String icon,
    String tooltip,
    VoidCallback onPressed,
  ) => GestureDetector(
    onTap: onPressed,
    child: MouseRegion(
      cursor: SystemMouseCursors.click,
      child: Semantics(
        button: true,
        label: tooltip,
        child: Container(
          width: 36,
          height: 36,
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(t.radii.pill),
            color: t.colors.surface,
            border: Border.all(color: t.colors.border),
          ),
          child: Center(
            child: IcIcon(name: icon, size: 16, color: t.colors.ink),
          ),
        ),
      ),
    ),
  );

  Widget _buildCarouselStage(IcThemeData t) {
    final showArrows = widget.onPrev != null || widget.onNext != null;
    final activeCaption = widget.dockedExternally
        ? (widget.dockedCaption ?? widget.caption)
        : widget.caption;
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.center,
      spacing: 12,
      children: [
        Row(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.center,
          spacing: 18,
          children: [
            if (showArrows && widget.onPrev != null)
              _buildNavCircleButton(
                t,
                'chevron-left',
                'Previous mascot',
                widget.onPrev!,
              ),
            if (widget.prevLottieAsset != null &&
                widget.prevLottieAsset!.isNotEmpty)
              GestureDetector(
                onTap: widget.onPrev,
                child: MouseRegion(
                  cursor: widget.onPrev != null
                      ? SystemMouseCursors.click
                      : MouseCursor.defer,
                  child: Semantics(
                    button: widget.onPrev != null,
                    label: 'Previous mascot preview',
                    child: Opacity(
                      opacity: 0.62,
                      child: IcLottie(
                        asset: widget.prevLottieAsset!,
                        markerName: 'idle',
                        adaptThemeColors: widget.adaptThemeColors,
                        colorPalette: IcLottie.parseColorPalette(
                          widget.colorPalette,
                        ),
                        width: 52,
                        height: 52,
                      ),
                    ),
                  ),
                ),
              ),
            _buildHalo(t, widget.haloSize),
            if (widget.nextLottieAsset != null &&
                widget.nextLottieAsset!.isNotEmpty)
              GestureDetector(
                onTap: widget.onNext,
                child: MouseRegion(
                  cursor: widget.onNext != null
                      ? SystemMouseCursors.click
                      : MouseCursor.defer,
                  child: Semantics(
                    button: widget.onNext != null,
                    label: 'Next mascot preview',
                    child: Opacity(
                      opacity: 0.62,
                      child: IcLottie(
                        asset: widget.nextLottieAsset!,
                        markerName: 'idle',
                        adaptThemeColors: widget.adaptThemeColors,
                        colorPalette: IcLottie.parseColorPalette(
                          widget.colorPalette,
                        ),
                        width: 52,
                        height: 52,
                      ),
                    ),
                  ),
                ),
              ),
            if (showArrows && widget.onNext != null)
              _buildNavCircleButton(
                t,
                'chevron-right',
                'Next mascot',
                widget.onNext!,
              ),
          ],
        ),
        if (widget.totalItems > 1)
          Row(
            mainAxisSize: MainAxisSize.min,
            spacing: 5,
            children: [
              for (var i = 0; i < widget.totalItems; i++)
                AnimatedContainer(
                  duration: const Duration(milliseconds: 160),
                  width: i == widget.activeIndex ? 20 : 5,
                  height: 5,
                  decoration: BoxDecoration(
                    color: i == widget.activeIndex
                        ? t.colors.accent
                        : t.colors.borderStrong,
                    borderRadius: BorderRadius.circular(t.radii.pill),
                  ),
                ),
            ],
          ),
        if (activeCaption != null && activeCaption.isNotEmpty)
          Text(
            activeCaption,
            style: t.type.caption,
            textAlign: TextAlign.center,
          ),
      ],
    );
  }

  Widget _buildOrbitalCard(IcThemeData t, MascotOrbitalNodeModel node) {
    final card = Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: node.highlight
            ? t.colors.accent.withValues(alpha: 0.08)
            : t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(
          color: node.highlight ? t.colors.accent : t.colors.border,
          width: node.highlight ? 1.5 : 1,
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: 2,
        children: [
          Text(
            node.eyebrow,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.caption.copyWith(
              fontSize: 10,
              letterSpacing: 0.6,
              fontWeight: FontWeight.w600,
              color: node.highlight ? t.colors.accent : t.colors.inkMuted,
            ),
          ),
          Text(
            node.checked ? '✓ ${node.title}' : node.title,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.bodyStrong.copyWith(fontSize: 13),
          ),
          if (node.subtitle != null && node.subtitle!.isNotEmpty)
            Text(
              node.subtitle!,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: t.type.caption,
            ),
        ],
      ),
    );
    if (widget.onSelectOrbitalNode == null) return card;
    return GestureDetector(
      onTap: () => widget.onSelectOrbitalNode!(node.key),
      child: MouseRegion(cursor: SystemMouseCursors.click, child: card),
    );
  }

  Widget _buildOrbitalStage(IcThemeData t) {
    return LayoutBuilder(
      builder: (_, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 720.0;
        if (maxW < 620 || widget.orbitalNodes.length < 5) {
          return Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.center,
            spacing: 14,
            children: [
              _buildHalo(t, widget.haloSize),
              Wrap(
                spacing: 10,
                runSpacing: 10,
                alignment: WrapAlignment.center,
                children: [
                  for (final node in widget.orbitalNodes)
                    SizedBox(width: 240, child: _buildOrbitalCard(t, node)),
                ],
              ),
            ],
          );
        }

        const stageH = 330.0;
        final stageW = math.min(maxW, 700.0);
        return SizedBox(
          width: stageW,
          height: stageH,
          child: Stack(
            alignment: Alignment.center,
            children: [
              CustomPaint(
                size: const Size(290, 290),
                painter: _DashedOrbitPainter(color: t.colors.borderStrong),
              ),
              _buildHalo(t, widget.haloSize),
              Positioned(
                top: 0,
                child: SizedBox(
                  width: 260,
                  child: _buildOrbitalCard(t, widget.orbitalNodes[0]),
                ),
              ),
              Positioned(
                left: 0,
                top: 108,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, widget.orbitalNodes[1]),
                ),
              ),
              Positioned(
                right: 0,
                top: 108,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, widget.orbitalNodes[2]),
                ),
              ),
              Positioned(
                left: 44,
                bottom: 0,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, widget.orbitalNodes[3]),
                ),
              ),
              Positioned(
                right: 44,
                bottom: 0,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, widget.orbitalNodes[4]),
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}

final class _DashedOrbitPainter extends CustomPainter {
  const _DashedOrbitPainter({required this.color});
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final paint = Paint()
      ..color = color.withValues(alpha: 0.6)
      ..strokeWidth = 1.2
      ..style = PaintingStyle.stroke;
    final center = Offset(size.width / 2, size.height / 2);
    final radius = math.min(size.width, size.height) / 2 - 4;
    const dashCount = 48;
    const sweep = (2 * math.pi) / dashCount;
    for (var i = 0; i < dashCount; i++) {
      final start = i * sweep;
      canvas.drawArc(
        Rect.fromCircle(center: center, radius: radius),
        start,
        sweep * 0.45,
        false,
        paint,
      );
    }
  }

  @override
  bool shouldRepaint(covariant _DashedOrbitPainter oldDelegate) =>
      oldDelegate.color != color;
}
