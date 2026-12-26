import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

enum OrchestrationTier { direct, specialist, swarm }

enum SwarmStepStatus { pending, running, completed, paused, failed, cancelled }

enum EgmVerdictKind { pass, warn, block }

class SwarmStepItem {
  const SwarmStepItem({
    required this.id,
    required this.specialist,
    required this.summary,
    required this.status,
    this.durationMs,
  });

  final String id;
  final String specialist;
  final String summary;
  final SwarmStepStatus status;
  final int? durationMs;
}

class EgmLensResult {
  const EgmLensResult({required this.lens, required this.verdict, this.note});

  final String lens;
  final EgmVerdictKind verdict;
  final String? note;
}

class EgmHarnessSummary {
  const EgmHarnessSummary({required this.overall, this.lenses = const []});

  final EgmVerdictKind overall;
  final List<EgmLensResult> lenses;
}

class OrchestrationSwarmPanel extends StatelessWidget {
  const OrchestrationSwarmPanel({
    super.key,
    required this.tier,
    required this.steps,
    required this.egm,
    this.isPaused = false,
    this.autofocus = false,
    this.onPause,
    this.onResume,
    this.onCancel,
  });

  final OrchestrationTier tier;
  final List<SwarmStepItem> steps;
  final EgmHarnessSummary egm;
  final bool isPaused;
  final bool autofocus;
  final VoidCallback? onPause;
  final VoidCallback? onResume;
  final VoidCallback? onCancel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.keyP): () => onPause?.call(),
        const SingleActivator(LogicalKeyboardKey.keyR): () => onResume?.call(),
        const SingleActivator(LogicalKeyboardKey.escape): () =>
            onCancel?.call(),
      },
      child: Focus(
        autofocus: autofocus,
        child: Container(
          key: const ValueKey('orchestration-swarm-panel'),
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: c.elevated,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: c.hairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _buildHeader(c),
              if (egm.lenses.isNotEmpty) ...[
                const SizedBox(height: 8),
                _buildLensStrip(c),
              ],
              if (steps.isNotEmpty) ...[
                const SizedBox(height: 10),
                for (final step in steps) ...[
                  _buildStepRow(c, step),
                  const SizedBox(height: 6),
                ],
              ],
              const SizedBox(height: 6),
              _buildControls(c),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildHeader(UiColors c) {
    return Row(
      children: [
        Icon(LucideIcons.network, size: 15, color: c.accent),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            _tierLabel(tier),
            style: UiType.textStyle(
              13,
              weight: FontWeight.w600,
              color: c.strong,
            ),
          ),
        ),
        _buildVerdictBadge(c, egm.overall, egm.lenses.length),
      ],
    );
  }

  Widget _buildVerdictBadge(UiColors c, EgmVerdictKind verdict, int lensCount) {
    final (bg, fg, icon, label) = switch (verdict) {
      EgmVerdictKind.pass => (
        c.doneBg,
        c.done,
        LucideIcons.shieldCheck,
        'EGM Pass',
      ),
      EgmVerdictKind.warn => (
        c.workingBg,
        c.working,
        LucideIcons.shieldAlert,
        'EGM Warn',
      ),
      EgmVerdictKind.block => (
        c.errorBg,
        c.error,
        LucideIcons.shieldX,
        'EGM Block',
      ),
    };
    final text = lensCount > 0 ? '$label ($lensCount/7)' : label;
    return Container(
      key: const ValueKey('egm-verdict-badge'),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.pill),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 12, color: fg),
          const SizedBox(width: 4),
          Text(
            text,
            style: UiType.textStyle(11, weight: FontWeight.w600, color: fg),
          ),
        ],
      ),
    );
  }

  Widget _buildLensStrip(UiColors c) {
    return Wrap(
      spacing: 6,
      runSpacing: 4,
      children: [
        for (final item in egm.lenses)
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
            decoration: BoxDecoration(
              color: _verdictBg(c, item.verdict),
              borderRadius: BorderRadius.circular(UiRadius.pill),
            ),
            child: Text(
              item.lens,
              style: UiType.textStyle(
                11,
                weight: FontWeight.w500,
                color: _verdictFg(c, item.verdict),
              ),
            ),
          ),
      ],
    );
  }

  Widget _buildStepRow(UiColors c, SwarmStepItem step) {
    final (icon, color) = switch (step.status) {
      SwarmStepStatus.pending => (LucideIcons.circle, c.muted),
      SwarmStepStatus.running => (LucideIcons.loader, c.working),
      SwarmStepStatus.completed => (LucideIcons.circleCheck, c.done),
      SwarmStepStatus.paused => (LucideIcons.pauseCircle, c.accent),
      SwarmStepStatus.failed => (LucideIcons.circleX, c.error),
      SwarmStepStatus.cancelled => (LucideIcons.slash, c.muted),
    };
    return Row(
      key: ValueKey('swarm-step-${step.id}'),
      children: [
        Icon(icon, size: 14, color: color),
        const SizedBox(width: 8),
        Text(
          step.specialist,
          style: UiType.textStyle(12, weight: FontWeight.w600, color: c.strong),
        ),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            step.summary,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(12, color: c.muted),
          ),
        ),
        if (step.durationMs != null)
          Text(
            '${step.durationMs}ms',
            style: UiType.textStyle(11, color: c.subtle),
          ),
      ],
    );
  }

  Widget _buildControls(UiColors c) {
    return Row(
      mainAxisAlignment: MainAxisAlignment.end,
      children: [
        if (!isPaused && onPause != null)
          TextButton.icon(
            key: const ValueKey('swarm-pause-btn'),
            onPressed: onPause,
            icon: Icon(LucideIcons.pause, size: 13, color: c.body),
            label: Text(
              'Pause (P)',
              style: UiType.textStyle(12, color: c.body),
            ),
          ),
        if (isPaused && onResume != null)
          TextButton.icon(
            key: const ValueKey('swarm-resume-btn'),
            onPressed: onResume,
            icon: Icon(LucideIcons.play, size: 13, color: c.accent),
            label: Text(
              'Resume (R)',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.accent,
              ),
            ),
          ),
        if (onCancel != null)
          TextButton.icon(
            key: const ValueKey('swarm-cancel-btn'),
            onPressed: onCancel,
            icon: Icon(LucideIcons.x, size: 13, color: c.error),
            label: Text(
              'Cancel (Esc)',
              style: UiType.textStyle(12, color: c.error),
            ),
          ),
      ],
    );
  }

  String _tierLabel(OrchestrationTier value) => switch (value) {
    OrchestrationTier.direct => 'Direct Execution',
    OrchestrationTier.specialist => 'Specialist Pipeline',
    OrchestrationTier.swarm => 'Swarm Topology',
  };

  Color _verdictBg(UiColors c, EgmVerdictKind v) => switch (v) {
    EgmVerdictKind.pass => c.doneBg,
    EgmVerdictKind.warn => c.workingBg,
    EgmVerdictKind.block => c.errorBg,
  };

  Color _verdictFg(UiColors c, EgmVerdictKind v) => switch (v) {
    EgmVerdictKind.pass => c.done,
    EgmVerdictKind.warn => c.working,
    EgmVerdictKind.block => c.error,
  };
}
