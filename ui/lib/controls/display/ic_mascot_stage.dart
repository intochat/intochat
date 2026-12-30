import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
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
/// + pagination dots) and Orbital mode (dashed orbit ring + capability cards).
/// Matches FigCraft Page 21 (`Root21_Day0Onboarding`) 1:1.
final class IcMascotStage extends StatelessWidget {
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

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (orbitalNodes.isNotEmpty) {
      return _buildOrbitalStage(t);
    }
    return _buildCarouselStage(t);
  }

  Widget _buildHalo(IcThemeData t, double size) => Container(
    width: size,
    height: size,
    decoration: BoxDecoration(
      shape: BoxShape.circle,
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
        asset: lottieAsset,
        markerName: stateMarker,
        width: size * 0.78,
        height: size * 0.78,
        semanticsLabel: '$activeMascotId living companion',
      ),
    ),
  );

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
            shape: BoxShape.circle,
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
    final showArrows = onPrev != null || onNext != null;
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
            if (showArrows && onPrev != null)
              _buildNavCircleButton(
                t,
                'chevron-left',
                'Previous mascot',
                onPrev!,
              ),
            if (prevLottieAsset != null && prevLottieAsset!.isNotEmpty)
              Opacity(
                opacity: 0.55,
                child: IcLottie(
                  asset: prevLottieAsset!,
                  markerName: 'idle',
                  width: 52,
                  height: 52,
                ),
              ),
            _buildHalo(t, haloSize),
            if (nextLottieAsset != null && nextLottieAsset!.isNotEmpty)
              Opacity(
                opacity: 0.55,
                child: IcLottie(
                  asset: nextLottieAsset!,
                  markerName: 'idle',
                  width: 52,
                  height: 52,
                ),
              ),
            if (showArrows && onNext != null)
              _buildNavCircleButton(
                t,
                'chevron-right',
                'Next mascot',
                onNext!,
              ),
          ],
        ),
        if (totalItems > 1)
          Row(
            mainAxisSize: MainAxisSize.min,
            spacing: 5,
            children: [
              for (var i = 0; i < totalItems; i++)
                AnimatedContainer(
                  duration: const Duration(milliseconds: 160),
                  width: i == activeIndex ? 20 : 5,
                  height: 5,
                  decoration: BoxDecoration(
                    color: i == activeIndex
                        ? t.colors.accent
                        : t.colors.borderStrong,
                    borderRadius: BorderRadius.circular(999),
                  ),
                ),
            ],
          ),
        if (caption != null && caption!.isNotEmpty)
          Text(caption!, style: t.type.caption, textAlign: TextAlign.center),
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
        borderRadius: BorderRadius.circular(12),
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
    if (onSelectOrbitalNode == null) return card;
    return GestureDetector(
      onTap: () => onSelectOrbitalNode!(node.key),
      child: MouseRegion(cursor: SystemMouseCursors.click, child: card),
    );
  }

  Widget _buildOrbitalStage(IcThemeData t) {
    return LayoutBuilder(
      builder: (_, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 720.0;
        if (maxW < 620 || orbitalNodes.length < 5) {
          return Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.center,
            spacing: 14,
            children: [
              _buildHalo(t, haloSize),
              Wrap(
                spacing: 10,
                runSpacing: 10,
                alignment: WrapAlignment.center,
                children: [
                  for (final node in orbitalNodes)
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
              _buildHalo(t, haloSize),
              Positioned(
                top: 0,
                child: SizedBox(
                  width: 260,
                  child: _buildOrbitalCard(t, orbitalNodes[0]),
                ),
              ),
              Positioned(
                left: 0,
                top: 108,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, orbitalNodes[1]),
                ),
              ),
              Positioned(
                right: 0,
                top: 108,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, orbitalNodes[2]),
                ),
              ),
              Positioned(
                left: 44,
                bottom: 0,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, orbitalNodes[3]),
                ),
              ),
              Positioned(
                right: 44,
                bottom: 0,
                child: SizedBox(
                  width: 210,
                  child: _buildOrbitalCard(t, orbitalNodes[4]),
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
