import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/brand_visuals.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';

/// Maps a raw tool identifier (e.g. `tools_search`, `muncly.list_records`)
/// into a calm, human-readable activity label.
String formatChatActivityLabel(String rawTitle, {required bool running}) {
  final trimmed = rawTitle.trim();
  if (trimmed.isEmpty) return running ? 'Working…' : 'Completed step';
  if (trimmed.contains(' ') && !trimmed.contains('_')) {
    return running && !trimmed.endsWith('…') && !trimmed.endsWith('...')
        ? '$trimmed…'
        : trimmed;
  }
  final norm = trimmed.toLowerCase();
  final tail = norm.contains('.') ? norm.split('.').last : norm;
  final known = _knownToolLabels[norm] ?? _knownToolLabels[tail];
  if (known != null) return running ? known.$1 : known.$2;

  final words = tail.split(RegExp(r'[_-]+')).where((w) => w.isNotEmpty);
  if (words.isEmpty) return trimmed;
  final verb = running ? _gerund(words.first) : _capitalize(words.first);
  final rest = words.skip(1).join(' ');
  final phrase = rest.isEmpty ? verb : '$verb $rest';
  return running ? '$phrase…' : phrase;
}

const _knownToolLabels = <String, (String, String)>{
  'tools_search': ('Searching tools…', 'Searched tools'),
  'tool_search': ('Searching tools…', 'Searched tools'),
  'screen_compose': ('Composing screen…', 'Composed screen'),
  'compose_screen': ('Composing screen…', 'Composed screen'),
  'web_search': ('Searching the web…', 'Searched the web'),
  'search_web': ('Searching the web…', 'Searched the web'),
  'memory_search': ('Searching memory…', 'Searched memory'),
  'file_read': ('Reading file…', 'Read file'),
  'file_write': ('Writing file…', 'Wrote file'),
  'shell_exec': ('Running command…', 'Ran command'),
  'list_records': ('Listing records…', 'Listed records'),
};

String _capitalize(String w) =>
    w.isEmpty ? w : '${w[0].toUpperCase()}${w.substring(1)}';

String _gerund(String v) {
  if (v.isEmpty) return 'Working';
  if (v.endsWith('ing')) return _capitalize(v);
  if (v.endsWith('e') && !v.endsWith('ee') && v.length > 2) {
    return '${_capitalize(v.substring(0, v.length - 1))}ing';
  }
  return '${_capitalize(v)}ing';
}

String formatElapsedMs(int ms) => ms < 1000
    ? '$ms ms'
    : '${(ms / 1000).toStringAsFixed(ms >= 10000 ? 0 : 1)} s';

/// A reply's tool calls folded into a calm, collapsible Apple-minimalist
/// activity pill. While a tool runs, the pill surfaces the live step; tapping
/// expands the full tool list with status and elapsed time.
class ChatToolsSummary extends StatefulWidget {
  const ChatToolsSummary({super.key, required this.activities});

  factory ChatToolsSummary.fromToolNames({
    Key? key,
    required List<String> toolNames,
    bool streaming = false,
  }) {
    final activities = [
      for (final (idx, name) in toolNames.indexed)
        ActivityNode(
          id: 'tool-$idx-$name',
          title: name,
          status: (streaming && idx == toolNames.length - 1)
              ? 'running'
              : 'done',
          detail: null,
          icon: null,
          category: null,
        ),
    ];
    return ChatToolsSummary(key: key, activities: activities);
  }

  final List<ActivityNode> activities;

  @override
  State<ChatToolsSummary> createState() => _ChatToolsSummaryState();
}

class _ChatToolsSummaryState extends State<ChatToolsSummary> {
  bool _open = false;
  final Map<String, DateTime> _startedAt = {};
  final Map<String, int> _elapsedMs = {};

  @override
  void initState() {
    super.initState();
    _syncTimings(widget.activities);
  }

  @override
  void didUpdateWidget(covariant ChatToolsSummary oldWidget) {
    super.didUpdateWidget(oldWidget);
    _syncTimings(widget.activities);
  }

  void _syncTimings(List<ActivityNode> activities) {
    final now = DateTime.now();
    for (final act in activities) {
      if (parseActivityStatus(act.status) == WireActivityStatus.running) {
        _startedAt.putIfAbsent(act.id, () => now);
      } else if (_startedAt.remove(act.id) case final started?) {
        _elapsedMs[act.id] = now.difference(started).inMilliseconds;
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final type = UiType.of(context);
    final motion = UiMotion.effectiveDuration(context, t.fast);
    final activities = widget.activities;
    final activeNode = activities.cast<ActivityNode?>().lastWhere(
      (a) => parseActivityStatus(a!.status) == WireActivityStatus.running,
      orElse: () => null,
    );
    final running = activeNode != null;
    final failed = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.failed,
    );
    final count = activities.length;
    final label = running
        ? formatChatActivityLabel(activeNode.title, running: true)
        : 'Used ${count == 1 ? '1 tool' : '$count tools'}';
    final totalElapsed = _elapsedMs.values.fold<int>(0, (a, b) => a + b);
    final pillBg = failed ? c.errorBg : (running ? c.workingBg : c.surfaceSunk);
    final pillBorder = failed
        ? c.error.withValues(alpha: 0.24)
        : (running ? c.working.withValues(alpha: 0.24) : c.hairline);

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Semantics(
          button: true,
          expanded: _open,
          label: label,
          child: InkWell(
            key: const ValueKey('msg-tools-toggle'),
            borderRadius: BorderRadius.circular(t.pill),
            onTap: () => setState(() => _open = !_open),
            child: AnimatedContainer(
              duration: motion,
              curve: t.ease,
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
              decoration: BoxDecoration(
                color: pillBg,
                borderRadius: BorderRadius.circular(t.pill),
                border: Border.all(color: pillBorder),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (running)
                    WorkingSpinner(size: 11, color: c.working)
                  else
                    Icon(
                      failed ? LucideIcons.circleAlert : LucideIcons.sparkles,
                      size: 12,
                      color: failed ? c.error : c.textMuted,
                    ),
                  const SizedBox(width: 6),
                  Flexible(
                    child: Text(
                      label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: type.metaStrong.copyWith(
                        color: failed
                            ? c.error
                            : (running ? c.textStrong : c.textBody),
                      ),
                    ),
                  ),
                  if (!running && totalElapsed > 0) ...[
                    const SizedBox(width: 6),
                    Text(
                      formatElapsedMs(totalElapsed),
                      style: type.meta.copyWith(color: c.textSubtle),
                    ),
                  ],
                  const SizedBox(width: 4),
                  AnimatedRotation(
                    turns: _open ? 0.25 : 0.0,
                    duration: motion,
                    curve: t.ease,
                    child: Icon(
                      LucideIcons.chevronRight,
                      size: 12,
                      color: c.textSubtle,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
        AnimatedSize(
          duration: motion,
          curve: t.ease,
          alignment: Alignment.topLeft,
          child: _open
              ? Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      for (final act in activities)
                        ChatActivityPill(
                          activity: act,
                          elapsedMs: _elapsedMs[act.id],
                        ),
                    ],
                  ),
                )
              : const SizedBox.shrink(),
        ),
      ],
    );
  }
}

class ChatActivityPill extends StatelessWidget {
  const ChatActivityPill({super.key, required this.activity, this.elapsedMs});

  final ActivityNode activity;
  final int? elapsedMs;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final type = UiType.of(context);
    final status = parseActivityStatus(activity.status);
    final running = status == WireActivityStatus.running;
    final failed = status == WireActivityStatus.failed;
    final fg = failed ? c.error : (running ? c.working : c.textMuted);
    final bg = failed ? c.errorBg : (running ? c.workingBg : c.surfaceSunk);
    final brandSpec = BrandVisuals.tryForIconKey(
      activity.icon,
      label: activity.title,
    );
    final rawTitle = activity.title.trim();
    final humanLabel = formatChatActivityLabel(rawTitle, running: running);
    final showRawToolName = rawTitle.isNotEmpty && rawTitle != humanLabel;
    final rawDetail = activity.detail?.trim();
    final detail = (rawDetail != null && rawDetail.isNotEmpty)
        ? rawDetail
        : (elapsedMs != null && elapsedMs! > 0
              ? formatElapsedMs(elapsedMs!)
              : null);
    final borderColor = (brandSpec != null && !failed && !running)
        ? (brandSpec.accent ?? c.accent).withValues(alpha: 0.28)
        : fg.withValues(alpha: 0.20);
    final labelColor = (brandSpec != null && !failed) || running
        ? c.textStrong
        : fg;

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 4),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.xs),
        border: Border.all(color: borderColor),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (brandSpec != null) ...[
            IcBrandIcon(spec: brandSpec, size: 14),
            const SizedBox(width: 6),
          ],
          if (running)
            WorkingSpinner(size: 11, color: fg)
          else if (failed)
            Icon(LucideIcons.circleAlert, size: 12, color: fg)
          else if (brandSpec == null)
            Icon(LucideIcons.check, size: 12, color: fg),
          if (running || failed || brandSpec == null) const SizedBox(width: 5),
          Flexible(
            child: Text(
              humanLabel,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: (brandSpec != null ? type.metaStrong : type.meta).copyWith(
                color: labelColor,
              ),
            ),
          ),
          if (showRawToolName) ...[
            const SizedBox(width: 5),
            Flexible(
              child: Text(
                rawTitle,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: type.meta.copyWith(color: c.textSubtle),
              ),
            ),
          ],
          if (detail != null) ...[
            const SizedBox(width: 5),
            Flexible(
              child: Text(
                '· $detail',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: type.meta.copyWith(color: fg),
              ),
            ),
          ],
          if (brandSpec != null && !running && !failed) ...[
            const SizedBox(width: 5),
            Icon(LucideIcons.check, size: 11, color: fg),
          ],
        ],
      ),
    );
  }
}
