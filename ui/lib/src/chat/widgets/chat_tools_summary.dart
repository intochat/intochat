import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/brand_visuals.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';

/// A reply's tool calls folded to one "Used N tools" line; a tap lists them.
/// While a tool still runs, the line shows it running.
class ChatToolsSummary extends StatefulWidget {
  const ChatToolsSummary({super.key, required this.activities});

  final List<ActivityNode> activities;

  @override
  State<ChatToolsSummary> createState() => _ChatToolsSummaryState();
}

class _ChatToolsSummaryState extends State<ChatToolsSummary> {
  bool _open = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final activities = widget.activities;
    final running = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.running,
    );
    final failed = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.failed,
    );
    final count = activities.length;
    final label = running
        ? 'Using ${count == 1 ? '1 tool' : '$count tools'}…'
        : 'Used ${count == 1 ? '1 tool' : '$count tools'}';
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
            borderRadius: BorderRadius.circular(8),
            onTap: () => setState(() => _open = !_open),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(8),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (running)
                    WorkingSpinner(size: 11, color: c.working)
                  else
                    Icon(
                      failed ? LucideIcons.circleAlert : LucideIcons.wrench,
                      size: 12,
                      color: failed ? c.error : c.textMuted,
                    ),
                  const SizedBox(width: 6),
                  Text(
                    label,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.textBody,
                    ),
                  ),
                  const SizedBox(width: 4),
                  Icon(
                    _open ? LucideIcons.chevronDown : LucideIcons.chevronRight,
                    size: 12,
                    color: c.textSubtle,
                  ),
                ],
              ),
            ),
          ),
        ),
        if (_open || running) ...[
          const SizedBox(height: 6),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            children: [
              for (final act in activities)
                if (_open ||
                    parseActivityStatus(act.status) ==
                        WireActivityStatus.running)
                  ChatActivityPill(activity: act),
            ],
          ),
        ],
      ],
    );
  }
}

class ChatActivityPill extends StatelessWidget {
  const ChatActivityPill({super.key, required this.activity});

  final ActivityNode activity;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = parseActivityStatus(activity.status);
    final running = status == WireActivityStatus.running;
    final failed = status == WireActivityStatus.failed;
    final fg = failed ? c.error : (running ? c.working : c.textMuted);
    final bg = failed ? c.errorBg : (running ? c.workingBg : c.surfaceSunk);
    final brandSpec = BrandVisuals.tryForIconKey(
      activity.icon,
      label: activity.title,
    );
    final primaryLabel = activity.title.trim();
    final rawDetail = activity.detail?.trim();
    final secondaryDetail = (rawDetail != null && rawDetail.isNotEmpty)
        ? rawDetail
        : null;

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 4),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
        border: Border.all(
          color: (brandSpec != null && !failed && !running)
              ? (brandSpec.accent ?? c.accent).withValues(alpha: 0.28)
              : fg.withValues(alpha: 0.22),
        ),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (brandSpec != null) ...[
            IcBrandIcon(spec: brandSpec, size: 14),
            const SizedBox(width: 6),
          ],
          if (running) ...[
            WorkingSpinner(size: 11, color: fg),
            const SizedBox(width: 5),
          ] else if (failed) ...[
            Icon(LucideIcons.circleAlert, size: 12, color: fg),
            const SizedBox(width: 5),
          ] else if (brandSpec == null) ...[
            Icon(LucideIcons.check, size: 12, color: fg),
            const SizedBox(width: 6),
          ],
          Flexible(
            child: Text(
              primaryLabel,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12,
                weight: brandSpec != null ? FontWeight.w600 : FontWeight.w500,
                color: (brandSpec != null && !failed) ? c.textStrong : fg,
              ),
            ),
          ),
          if (secondaryDetail != null && secondaryDetail.isNotEmpty) ...[
            const SizedBox(width: 5),
            Flexible(
              child: Text(
                '· $secondaryDetail',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12, weight: FontWeight.w500, color: fg),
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
