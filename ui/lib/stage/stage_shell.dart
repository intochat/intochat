import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'stage_canvas.dart';
import 'stage_controller.dart';
import 'stage_conversation.dart';
import 'stage_inspector.dart';

/// A stage: conversation, a live canvas and the agent's run/diff/tree in one
/// durable collaborative surface. On desktop it is a split; on a phone it is
/// one primary surface with the others one tap away.
final class StageShell extends StatefulWidget {
  const StageShell({super.key, this.controller});

  final StageController? controller;

  @override
  State<StageShell> createState() => _StageShellState();
}

enum _CompactTab { canvas, chat, run }

class _StageShellState extends State<StageShell> {
  late final StageController _controller =
      widget.controller ?? StageController();
  late final bool _ownsController = widget.controller == null;
  _CompactTab _tab = _CompactTab.canvas;

  @override
  void dispose() {
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  void _openInspector(BuildContext context) {
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      backgroundColor: Colors.transparent,
      builder: (sheetContext) => SafeArea(
        top: false,
        child: SizedBox(
          height: 540,
          child: ClipRRect(
            borderRadius: const BorderRadius.vertical(top: Radius.circular(20)),
            child: StageInspectorPane(controller: _controller),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Scaffold(
      backgroundColor: c.surfacePage,
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, constraints) {
            final compact = constraints.maxWidth < 760;
            final wide = constraints.maxWidth >= 1180;
            return Column(
              children: [
                _StageHeader(
                  controller: _controller,
                  compact: compact,
                  onBack: () => Navigator.maybePop(context),
                  onInspector: compact ? null : () => _openInspector(context),
                ),
                Expanded(
                  child: compact
                      ? IndexedStack(
                          index: _tab.index,
                          children: [
                            _CanvasPane(controller: _controller, compact: true),
                            StageConversationPane(
                              controller: _controller,
                              compact: true,
                            ),
                            StageInspectorPane(controller: _controller),
                          ],
                        )
                      : Row(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            SizedBox(
                              width: wide ? 380 : 340,
                              child: StageConversationPane(
                                controller: _controller,
                                compact: !wide,
                              ),
                            ),
                            VerticalDivider(
                              width: 1,
                              thickness: 1,
                              color: c.borderHairline,
                            ),
                            Expanded(
                              child: _CanvasPane(controller: _controller),
                            ),
                            if (wide) ...[
                              VerticalDivider(
                                width: 1,
                                thickness: 1,
                                color: c.borderHairline,
                              ),
                              SizedBox(
                                width: 320,
                                child: StageInspectorPane(
                                  controller: _controller,
                                ),
                              ),
                            ],
                          ],
                        ),
                ),
                if (compact)
                  _CompactNav(
                    tab: _tab,
                    onChanged: (tab) => setState(() => _tab = tab),
                  ),
              ],
            );
          },
        ),
      ),
    );
  }
}

final class _StageHeader extends StatelessWidget {
  const _StageHeader({
    required this.controller,
    required this.compact,
    required this.onBack,
    this.onInspector,
  });

  final StageController controller;
  final bool compact;
  final VoidCallback onBack;
  final VoidCallback? onInspector;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      height: 58,
      padding: const EdgeInsets.symmetric(horizontal: 10),
      decoration: BoxDecoration(
        color: c.surfacePage,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          UiMixIconButton(
            icon: LucideIcons.arrowLeft,
            tooltip: 'Back',
            size: 32,
            iconSize: 17,
            onPressed: onBack,
          ),
          const SizedBox(width: 6),
          if (!compact) ...[
            const UiTag(
              'Stage',
              tone: UiNodeTone.accent,
              icon: LucideIcons.layoutPanelLeft,
            ),
            const SizedBox(width: 10),
          ],
          Expanded(
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  controller.stage.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
                Text(
                  compact ? 'Cloud · live' : controller.stage.subtitle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ],
            ),
          ),
          if (!compact) ...[
            for (final actor in controller.stage.participants)
              Padding(
                padding: const EdgeInsets.only(right: 4),
                child: UiAvatar(
                  name: actor.name,
                  size: 24,
                  statusIcon: actor.isAgent ? LucideIcons.sparkles : null,
                  statusColor: actor.isAgent ? c.done : null,
                ),
              ),
            const SizedBox(width: 6),
            const UiTag(
              'Ino is here',
              tone: UiNodeTone.done,
              icon: LucideIcons.sparkles,
            ),
            const SizedBox(width: 8),
          ],
          if (onInspector != null)
            UiMixIconButton(
              icon: LucideIcons.scanSearch,
              tooltip: 'Inspector',
              size: 32,
              iconSize: 16,
              onPressed: onInspector,
            ),
          UiMixIconButton(
            icon: LucideIcons.phone,
            tooltip: 'Call',
            size: 32,
            iconSize: 15,
            onPressed: () {},
          ),
          UiMixIconButton(
            icon: LucideIcons.share2,
            tooltip: 'Share stage',
            size: 32,
            iconSize: 15,
            onPressed: () {},
          ),
          UiMixIconButton(
            icon: LucideIcons.ellipsis,
            tooltip: 'More',
            size: 32,
            iconSize: 16,
            onPressed: () {},
          ),
        ],
      ),
    );
  }
}

final class _CanvasPane extends StatelessWidget {
  const _CanvasPane({required this.controller, this.compact = false});

  final StageController controller;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 46,
          padding: EdgeInsets.symmetric(horizontal: compact ? 8 : 12),
          decoration: BoxDecoration(
            color: c.surfacePage,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              const UiTag(
                'Architecture',
                tone: UiNodeTone.accent,
                icon: LucideIcons.workflow,
              ),
              if (!compact) ...[
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'Normalised canvas · Markdraw document',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(11.5, color: c.textMuted),
                  ),
                ),
              ] else
                const Spacer(),
              if (controller.inoDrawing)
                const Padding(
                  padding: EdgeInsets.only(right: 8),
                  child: UiTag(
                    'Ino is drawing…',
                    tone: UiNodeTone.working,
                    icon: LucideIcons.sparkles,
                  ),
                ),
              UiMixIconButton(
                icon: LucideIcons.minus,
                tooltip: 'Zoom out',
                size: 30,
                iconSize: 14,
                onPressed: () {},
              ),
              UiMixIconButton(
                icon: LucideIcons.plus,
                tooltip: 'Zoom in',
                size: 30,
                iconSize: 14,
                onPressed: () {},
              ),
              if (!compact) ...[
                const SizedBox(width: 4),
                UiMixButton.preset(
                  label: 'Add box',
                  style: UiMixButtonStyle.secondary,
                  iconData: LucideIcons.squarePlus,
                  compact: true,
                  onPressed: controller.addNode,
                ),
                const SizedBox(width: 6),
                UiMixButton.preset(
                  label: 'Ask Ino to draw',
                  style: UiMixButtonStyle.primary,
                  iconData: LucideIcons.sparkles,
                  compact: true,
                  onPressed: controller.askInoToDraw,
                ),
              ] else ...[
                UiMixIconButton(
                  icon: LucideIcons.squarePlus,
                  tooltip: 'Add box',
                  size: 30,
                  iconSize: 14,
                  onPressed: controller.addNode,
                ),
                const SizedBox(width: 2),
                UiMixIconButton(
                  icon: LucideIcons.sparkles,
                  tooltip: 'Ask Ino to draw',
                  size: 30,
                  iconSize: 14,
                  onPressed: controller.askInoToDraw,
                ),
              ],
            ],
          ),
        ),
        Expanded(
          child: ClipRect(child: StageCanvas(controller: controller)),
        ),
        if (controller.proposalOpen)
          _ProposalBar(controller: controller, compact: compact),
        Container(
          height: 30,
          padding: const EdgeInsets.symmetric(horizontal: 12),
          decoration: BoxDecoration(
            color: c.surfacePage,
            border: Border(top: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Icon(LucideIcons.hand, size: 12, color: c.accent),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  'Human pen wins. Ino proposes until you apply.',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ),
              const SizedBox(width: 8),
              Text(
                '100%',
                style: UiType.tabularStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

final class _ProposalBar extends StatelessWidget {
  const _ProposalBar({required this.controller, required this.compact});

  final StageController controller;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final count = controller.ghostNodes.length + controller.ghostEdges.length;
    return Container(
      margin: const EdgeInsets.fromLTRB(10, 0, 10, 8),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
      decoration: BoxDecoration(
        color: c.accentTint,
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: c.accent.withValues(alpha: .45)),
      ),
      child: Row(
        children: [
          const UiAvatar(name: 'Ino', size: 24),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              compact
                  ? 'Ino suggests $count changes'
                  : 'Ino suggests $count changes — Queue and the retry edge',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ),
          const SizedBox(width: 6),
          UiMixButton.preset(
            label: 'Reject',
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: controller.rejectProposal,
          ),
          const SizedBox(width: 6),
          UiMixButton.preset(
            label: 'Apply',
            style: UiMixButtonStyle.primary,
            iconData: LucideIcons.check,
            compact: true,
            onPressed: controller.applyProposal,
          ),
        ],
      ),
    );
  }
}

final class _CompactNav extends StatelessWidget {
  const _CompactNav({required this.tab, required this.onChanged});

  final _CompactTab tab;
  final ValueChanged<_CompactTab> onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    const items = [
      (_CompactTab.canvas, 'Canvas', LucideIcons.penTool),
      (_CompactTab.chat, 'Chat', LucideIcons.messageSquare),
      (_CompactTab.run, 'Run', LucideIcons.play),
    ];
    return Container(
      decoration: BoxDecoration(
        color: c.surfacePage,
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: SafeArea(
        top: false,
        child: Row(
          children: [
            for (final (value, label, icon) in items)
              Expanded(
                child: InkWell(
                  onTap: () => onChanged(value),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(vertical: 9),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          icon,
                          size: 17,
                          color: tab == value ? c.accent : c.textMuted,
                        ),
                        const SizedBox(height: 3),
                        Text(
                          label,
                          style: UiType.textStyle(
                            11.5,
                            weight: tab == value
                                ? FontWeight.w700
                                : FontWeight.w500,
                            color: tab == value ? c.accent : c.textMuted,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}
