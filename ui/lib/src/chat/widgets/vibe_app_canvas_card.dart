import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../../workspace/chat/vibe_a2ui_helper.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

class VibeAppCanvasCard extends StatefulWidget {
  const VibeAppCanvasCard({
    super.key,
    required this.spec,
    this.onPinApp,
    this.onForkApp,
    this.onOpenInWindow,
    this.onComponentAction,
  });

  final VibeA2UiSpec spec;
  final ValueChanged<VibeA2UiSpec>? onPinApp;
  final void Function(VibeA2UiSpec spec, String prompt)? onForkApp;
  final ValueChanged<VibeA2UiSpec>? onOpenInWindow;
  final ValueChanged<VibeA2UiComponent>? onComponentAction;

  @override
  State<VibeAppCanvasCard> createState() => _VibeAppCanvasCardState();
}

class _VibeAppCanvasCardState extends State<VibeAppCanvasCard> {
  bool _forking = false;
  final _forkController = TextEditingController();

  @override
  void dispose() {
    _forkController.dispose();
    super.dispose();
  }

  void _submitFork() {
    final prompt = _forkController.text.trim();
    if (prompt.isEmpty) return;
    widget.onForkApp?.call(widget.spec, prompt);
    _forkController.clear();
    setState(() => _forking = false);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: ValueKey('vibe-app-card-${widget.spec.id}'),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.elevated,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.accentBorder),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildHeader(c),
          if (widget.spec.subtitle != null) ...[
            const SizedBox(height: 4),
            Text(
              widget.spec.subtitle!,
              style: UiType.textStyle(12, color: c.muted),
            ),
          ],
          if (widget.spec.components.isNotEmpty) ...[
            const SizedBox(height: 10),
            for (final cmp in widget.spec.components) ...[
              _buildComponent(c, cmp),
              const SizedBox(height: 8),
            ],
          ],
          if (_forking) ...[const SizedBox(height: 6), _buildForkInput(c)],
          const SizedBox(height: 8),
          _buildActionBar(c),
        ],
      ),
    );
  }

  Widget _buildHeader(UiColors c) {
    return Row(
      children: [
        Icon(LucideIcons.sparkles, size: 15, color: c.accent),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            widget.spec.title,
            style: UiType.textStyle(
              14,
              weight: FontWeight.w600,
              color: c.strong,
            ),
          ),
        ),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
          decoration: BoxDecoration(
            color: c.accentTint,
            borderRadius: BorderRadius.circular(UiRadius.pill),
          ),
          child: Text(
            'VibeOS',
            style: UiType.textStyle(
              11,
              weight: FontWeight.w600,
              color: c.accent,
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildComponent(UiColors c, VibeA2UiComponent cmp) {
    return switch (cmp.kind) {
      VibeA2UiComponentKind.metric => Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(UiRadius.input),
          border: Border.all(color: c.hairline),
        ),
        child: Row(
          mainAxisAlignment: MainAxisAlignment.spaceBetween,
          children: [
            Text(cmp.label, style: UiType.textStyle(12, color: c.muted)),
            Text(
              cmp.value,
              style: UiType.textStyle(
                16,
                weight: FontWeight.w700,
                color: c.strong,
              ),
            ),
          ],
        ),
      ),
      VibeA2UiComponentKind.chart => Container(
        padding: const EdgeInsets.all(10),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(UiRadius.input),
          border: Border.all(color: c.hairline),
        ),
        child: Row(
          children: [
            Icon(LucideIcons.chartBar, size: 14, color: c.accent),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                cmp.label,
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w500,
                  color: c.body,
                ),
              ),
            ),
            if (cmp.value.isNotEmpty)
              Text(cmp.value, style: UiType.textStyle(12, color: c.muted)),
          ],
        ),
      ),
      VibeA2UiComponentKind.action => Align(
        alignment: Alignment.centerLeft,
        child: OutlinedButton(
          onPressed: widget.onComponentAction == null
              ? null
              : () => widget.onComponentAction!(cmp),
          child: Text(
            cmp.label,
            style: UiType.textStyle(
              12,
              weight: FontWeight.w600,
              color: c.accent,
            ),
          ),
        ),
      ),
      VibeA2UiComponentKind.list || VibeA2UiComponentKind.table => Container(
        padding: const EdgeInsets.all(10),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(UiRadius.input),
          border: Border.all(color: c.hairline),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              cmp.label,
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.strong,
              ),
            ),
            for (final item in cmp.items) ...[
              const SizedBox(height: 4),
              Text('• $item', style: UiType.textStyle(12, color: c.body)),
            ],
          ],
        ),
      ),
      VibeA2UiComponentKind.text => Text(
        cmp.value.isNotEmpty ? cmp.value : cmp.label,
        style: UiType.textStyle(13, color: c.body),
      ),
    };
  }

  Widget _buildForkInput(UiColors c) {
    return Row(
      children: [
        Expanded(
          child: TextField(
            key: const ValueKey('vibe-app-fork-input'),
            controller: _forkController,
            onSubmitted: (_) => _submitFork(),
            style: UiType.textStyle(13, color: c.strong),
            decoration: InputDecoration(
              isDense: true,
              hintText: 'Describe how to fork this app...',
              hintStyle: UiType.textStyle(12, color: c.muted),
              contentPadding: const EdgeInsets.symmetric(
                horizontal: 10,
                vertical: 8,
              ),
              border: OutlineInputBorder(
                borderRadius: BorderRadius.circular(UiRadius.input),
              ),
            ),
          ),
        ),
        const SizedBox(width: 8),
        FilledButton(
          key: const ValueKey('vibe-app-fork-submit'),
          onPressed: _submitFork,
          child: Text(
            'Fork',
            style: UiType.textStyle(
              12,
              weight: FontWeight.w600,
              color: c.onAccent,
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildActionBar(UiColors c) {
    return Wrap(
      spacing: 8,
      runSpacing: 6,
      children: [
        TextButton.icon(
          key: const ValueKey('vibe-app-pin-btn'),
          onPressed: widget.onPinApp == null
              ? null
              : () => widget.onPinApp!(widget.spec),
          icon: Icon(LucideIcons.pin, size: 13, color: c.body),
          label: Text('Pin as App', style: UiType.textStyle(12, color: c.body)),
        ),
        TextButton.icon(
          key: const ValueKey('vibe-app-fork-btn'),
          onPressed: widget.onForkApp == null
              ? null
              : () => setState(() => _forking = !_forking),
          icon: Icon(LucideIcons.gitFork, size: 13, color: c.accent),
          label: Text('Fork App', style: UiType.textStyle(12, color: c.accent)),
        ),
        TextButton.icon(
          key: const ValueKey('vibe-app-window-btn'),
          onPressed: widget.onOpenInWindow == null
              ? null
              : () => widget.onOpenInWindow!(widget.spec),
          icon: Icon(LucideIcons.externalLink, size: 13, color: c.body),
          label: Text(
            'Open in Window',
            style: UiType.textStyle(12, color: c.body),
          ),
        ),
      ],
    );
  }
}
