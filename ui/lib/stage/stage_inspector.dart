import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'stage_controller.dart';

/// The inspector is where the agent's work is visible: a run, a code tree or a
/// change set. It is a surface, not a modal.
final class StageInspectorPane extends StatefulWidget {
  const StageInspectorPane({super.key, required this.controller});

  final StageController controller;

  @override
  State<StageInspectorPane> createState() => _StageInspectorPaneState();
}

class _StageInspectorPaneState extends State<StageInspectorPane> {
  String _tab = 'run';

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfaceSunk,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 52,
            padding: const EdgeInsets.symmetric(horizontal: 12),
            decoration: BoxDecoration(
              color: c.surfacePage,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Icon(LucideIcons.scanSearch, size: 15, color: c.textMuted),
                const SizedBox(width: 7),
                Text(
                  'Inspector',
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
                const Spacer(),
                const UiTag(
                  'Live',
                  tone: UiNodeTone.done,
                  icon: LucideIcons.radio,
                ),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(12, 12, 12, 8),
            child: UiSegmentedControl<String>(
              value: _tab,
              expand: true,
              compact: true,
              options: const [
                UiSegmentedOption(
                  value: 'run',
                  label: 'Run',
                  icon: LucideIcons.play,
                ),
                UiSegmentedOption(
                  value: 'tree',
                  label: 'Tree',
                  icon: LucideIcons.gitBranch,
                ),
                UiSegmentedOption(
                  value: 'diff',
                  label: 'Diff',
                  icon: LucideIcons.fileDiff,
                ),
              ],
              onChanged: (value) => setState(() => _tab = value),
            ),
          ),
          Expanded(
            child: SingleChildScrollView(
              padding: const EdgeInsets.fromLTRB(12, 4, 12, 16),
              child: switch (_tab) {
                'tree' => const _TreeView(),
                'diff' => const _DiffView(),
                _ => _RunView(controller: widget.controller),
              },
            ),
          ),
        ],
      ),
    );
  }
}

final class _RunView extends StatelessWidget {
  const _RunView({required this.controller});

  final StageController controller;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const SizedBox(height: 4),
        Text(
          'Engineer · deploy path',
          style: UiType.textStyle(
            13,
            weight: FontWeight.w700,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 2),
        Text(
          'Acting as you · 2m 14s',
          style: UiType.textStyle(11.5, color: c.textMuted),
        ),
        const SizedBox(height: 10),
        ClipRRect(
          borderRadius: BorderRadius.circular(999),
          child: LinearProgressIndicator(
            value: .68,
            minHeight: 4,
            backgroundColor: c.recessed,
            valueColor: AlwaysStoppedAnimation(c.working),
          ),
        ),
        const SizedBox(height: 14),
        const _RunStep(
          label: 'Read the architecture',
          detail: 'Markdraw · 5 shapes',
          state: _RunStepState.done,
        ),
        const _RunStep(
          label: 'Find the gateway route',
          detail: 'CodeGraph · 3 callers',
          state: _RunStepState.done,
        ),
        const _RunStep(
          label: 'Propose the queue',
          detail: 'Waiting for your approval',
          state: _RunStepState.working,
        ),
        const _RunStep(
          label: 'Apply the change',
          detail: 'Not started',
          state: _RunStepState.idle,
        ),
        const SizedBox(height: 14),
        Container(
          padding: const EdgeInsets.all(10),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.button),
            border: Border.all(color: c.borderHairline),
          ),
          child: Row(
            children: [
              Icon(LucideIcons.hand, size: 15, color: c.accent),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  'The queue is a proposal until you apply it.',
                  style: UiType.textStyle(12, color: c.textBody, height: 1.35),
                ),
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),
        UiMixButton.preset(
          label: 'Review the diff',
          style: UiMixButtonStyle.secondary,
          iconData: LucideIcons.fileDiff,
          compact: true,
          onPressed: () {},
        ),
      ],
    );
  }
}

enum _RunStepState { done, working, idle }

final class _RunStep extends StatelessWidget {
  const _RunStep({
    required this.label,
    required this.detail,
    required this.state,
  });

  final String label;
  final String detail;
  final _RunStepState state;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final color = switch (state) {
      _RunStepState.done => c.done,
      _RunStepState.working => c.working,
      _RunStepState.idle => c.textMuted,
    };
    return Padding(
      padding: const EdgeInsets.only(bottom: 10),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.only(top: 1),
            child: state == _RunStepState.working
                ? WorkingSpinner(size: 13, color: color)
                : Icon(
                    state == _RunStepState.done
                        ? LucideIcons.circleCheck
                        : LucideIcons.circle,
                    size: 14,
                    color: color,
                  ),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  label,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                Text(
                  detail,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

final class _TreeView extends StatelessWidget {
  const _TreeView();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Row(
          children: [
            Icon(LucideIcons.search, size: 13, color: c.textMuted),
            const SizedBox(width: 6),
            Expanded(
              child: Text(
                'gateway · callers',
                style: UiType.codeStyle(11.5, color: c.textMuted),
              ),
            ),
          ],
        ),
        const SizedBox(height: 10),
        const _TreeRow(
          depth: 0,
          icon: LucideIcons.folderRoot,
          label: 'src/',
          detail: 'workspace',
        ),
        const _TreeRow(
          depth: 1,
          icon: LucideIcons.folder,
          label: 'gateway/',
          detail: '12 files',
        ),
        const _TreeRow(
          depth: 2,
          icon: LucideIcons.fileCode,
          label: 'routes.ts',
          detail: '3 callers',
          selected: true,
        ),
        const _TreeRow(
          depth: 2,
          icon: LucideIcons.fileCode,
          label: 'auth.ts',
          detail: '1 caller',
        ),
        const _TreeRow(
          depth: 1,
          icon: LucideIcons.folder,
          label: 'agent/',
          detail: '9 files',
        ),
        const _TreeRow(
          depth: 2,
          icon: LucideIcons.braces,
          label: 'tool-loop.ts',
          detail: 'Entry',
        ),
        const _TreeRow(
          depth: 1,
          icon: LucideIcons.folder,
          label: 'files/',
          detail: '5 files',
        ),
        const SizedBox(height: 12),
        Container(
          padding: const EdgeInsets.all(10),
          decoration: BoxDecoration(
            color: c.accentTint,
            borderRadius: BorderRadius.circular(10),
            border: Border.all(color: c.accent.withValues(alpha: .35)),
          ),
          child: Text(
            'Ino highlighted routes.ts because the queue proposal crosses its retry path.',
            style: UiType.textStyle(11.5, color: c.accent, height: 1.35),
          ),
        ),
      ],
    );
  }
}

final class _TreeRow extends StatelessWidget {
  const _TreeRow({
    required this.depth,
    required this.icon,
    required this.label,
    required this.detail,
    this.selected = false,
  });

  final int depth;
  final IconData icon;
  final String label;
  final String detail;
  final bool selected;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: EdgeInsets.only(left: depth * 12.0, bottom: 2),
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 5),
      decoration: BoxDecoration(
        color: selected ? c.surfaceCard : Colors.transparent,
        borderRadius: BorderRadius.circular(6),
        border: selected ? Border.all(color: c.borderHairline) : null,
      ),
      child: Row(
        children: [
          Icon(icon, size: 13, color: selected ? c.accent : c.textMuted),
          const SizedBox(width: 6),
          Expanded(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                11.5,
                weight: selected ? FontWeight.w600 : FontWeight.w500,
                color: selected ? c.textStrong : c.textBody,
              ),
            ),
          ),
          Text(detail, style: UiType.textStyle(11.5, color: c.textMuted)),
        ],
      ),
    );
  }
}

final class _DiffView extends StatelessWidget {
  const _DiffView();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Row(
          children: [
            Icon(LucideIcons.fileCode, size: 13, color: c.textMuted),
            const SizedBox(width: 6),
            Expanded(
              child: Text(
                'gateway/routes.ts',
                style: UiType.codeStyle(11.5, color: c.textBody),
              ),
            ),
            const UiTag('+18 −4', tone: UiNodeTone.neutral),
          ],
        ),
        const SizedBox(height: 8),
        Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(10),
            border: Border.all(color: c.borderHairline),
          ),
          child: const Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _DiffLine('@@ retry path @@', tone: _DiffTone.meta),
              _DiffLine(
                '   const route = await gateway.handle(req);',
                tone: _DiffTone.plain,
              ),
              _DiffLine(
                '+  const queued = await queue.push(route);',
                tone: _DiffTone.add,
              ),
              _DiffLine('+  return queued.accepted;', tone: _DiffTone.add),
              _DiffLine('−  return route;', tone: _DiffTone.remove),
            ],
          ),
        ),
        const SizedBox(height: 10),
        Row(
          children: [
            Expanded(
              child: UiMixButton.preset(
                label: 'Accept',
                style: UiMixButtonStyle.primary,
                iconData: LucideIcons.check,
                compact: true,
                onPressed: () {},
              ),
            ),
            const SizedBox(width: 8),
            Expanded(
              child: UiMixButton.preset(
                label: 'Reject',
                style: UiMixButtonStyle.secondary,
                iconData: LucideIcons.x,
                compact: true,
                onPressed: () {},
              ),
            ),
          ],
        ),
        const SizedBox(height: 10),
        Text(
          'This change belongs to run engineer/deploy-path. Applying it updates the stage and keeps the run record.',
          style: UiType.textStyle(11.5, color: c.textMuted, height: 1.35),
        ),
      ],
    );
  }
}

enum _DiffTone { meta, plain, add, remove }

final class _DiffLine extends StatelessWidget {
  const _DiffLine(this.text, {required this.tone});

  final String text;
  final _DiffTone tone;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (bg, fg) = switch (tone) {
      _DiffTone.meta => (c.recessed, c.textMuted),
      _DiffTone.plain => (c.surfaceCard, c.textBody),
      _DiffTone.add => (c.doneBg, c.done),
      _DiffTone.remove => (c.errorBg, c.error),
    };
    return Container(
      color: bg,
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      child: Text(
        text,
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: UiType.codeStyle(10.5, color: fg),
      ),
    );
  }
}
