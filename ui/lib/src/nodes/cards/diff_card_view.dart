import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';
import '../core/wire_widget_mappers.dart';
import '../node_context.dart';

part 'diff_card_sections.dart';

Widget renderDiffCard(DiffCardNode node, NodeContext ctx) =>
    DiffCardView(node: node, ctx: ctx);

/// Unified diff hunk viewer card for Feature-to-PR & self-improving code review.
///
/// Displays repository, target branch, short SHA badge, tabular `+add / -del`
/// counts, collapsible per-file sections, and unified diff hunks with `+`/`-`
/// tinting and line gutters.
class DiffCardView extends StatefulWidget {
  const DiffCardView({super.key, required this.node, required this.ctx});

  final DiffCardNode node;
  final NodeContext ctx;

  @override
  State<DiffCardView> createState() => _DiffCardViewState();
}

class _DiffCardViewState extends State<DiffCardView> {
  final Set<String> _collapsedPaths = <String>{};
  bool _initialized = false;

  @override
  void initState() {
    super.initState();
    _syncDefaultCollapsed();
  }

  @override
  void didUpdateWidget(covariant DiffCardView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.node.id != widget.node.id) {
      _collapsedPaths.clear();
      _initialized = false;
      _syncDefaultCollapsed();
    }
  }

  void _syncDefaultCollapsed() {
    if (_initialized) return;
    _initialized = true;
    // Expand the first 5 files by default; collapse subsequent files on large PRs.
    if (widget.node.files.length > 5) {
      for (var i = 5; i < widget.node.files.length; i++) {
        _collapsedPaths.add(widget.node.files[i].path);
      }
    }
  }

  void _toggleFile(String path) {
    setState(() {
      if (!_collapsedPaths.remove(path)) {
        _collapsedPaths.add(path);
      }
    });
  }

  String _shortSha(String sha) {
    final trimmed = sha.trim();
    return trimmed.length > 8 ? trimmed.substring(0, 8) : trimmed;
  }

  (String, TagTone) _changeBadge(String changeKind) =>
      parseDiffChangeBadge(changeKind);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final node = widget.node;
    final shortSha = _shortSha(node.headSha);
    final fileWord = node.filesChanged == 1 ? 'file' : 'files';

    return Container(
      key: ValueKey('diffCard:${node.id}'),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiTokens.of(context).card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.xs(c),
      ),
      clipBehavior: Clip.antiAlias,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.fromLTRB(14, 12, 14, 12),
            decoration: BoxDecoration(
              color: c.surfaceElevated,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Icon(LucideIcons.gitPullRequest, size: 15, color: c.accent),
                Text(
                  node.repo,
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                if (node.targetBranch.isNotEmpty)
                  TagPill(
                    label: node.targetBranch,
                    tone: TagTone.neutral,
                    icon: LucideIcons.gitBranch,
                  ),
                if (shortSha.isNotEmpty)
                  TagPill(
                    label: shortSha,
                    tone: TagTone.accent,
                    icon: LucideIcons.gitCommitHorizontal,
                  ),
                Text(
                  '${node.filesChanged} $fileWord',
                  style: UiType.textStyle(12, color: c.textMuted, tnum: true),
                ),
                _DiffStatChip(
                  additions: node.additions,
                  deletions: node.deletions,
                ),
              ],
            ),
          ),
          for (var i = 0; i < node.files.length; i++) ...[
            if (i > 0) Container(height: 1, color: c.borderHairline),
            _DiffFileSection(
              file: node.files[i],
              badge: _changeBadge(node.files[i].changeKind),
              expanded: !_collapsedPaths.contains(node.files[i].path),
              onToggle: () => _toggleFile(node.files[i].path),
            ),
          ],
        ],
      ),
    );
  }
}

class _DiffStatChip extends StatelessWidget {
  const _DiffStatChip({required this.additions, required this.deletions});

  final int additions;
  final int deletions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          '+$additions',
          style: UiType.textStyle(
            12,
            weight: FontWeight.w600,
            color: c.done,
            tnum: true,
          ),
        ),
        const SizedBox(width: 6),
        Text(
          '-$deletions',
          style: UiType.textStyle(
            12,
            weight: FontWeight.w600,
            color: c.error,
            tnum: true,
          ),
        ),
      ],
    );
  }
}
