import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcActivityRunningItem {
  const IcActivityRunningItem({
    required this.kind,
    required this.id,
    required this.title,
    required this.phase,
    this.progress,
    this.detail,
    this.canPause = false,
    this.canResume = false,
    this.canCancel = true,
  });

  final String kind, id, title, phase;
  final double? progress;
  final String? detail;
  final bool canPause, canResume, canCancel;
}

@immutable
final class IcActivityNotificationItem {
  const IcActivityNotificationItem({
    required this.id,
    required this.title,
    required this.body,
    required this.category,
    this.read = false,
    this.actionUrl,
  });

  final String id, title, body, category;
  final bool read;
  final String? actionUrl;
}

final class IcActivityCenterPill extends StatelessWidget {
  const IcActivityCenterPill({
    super.key,
    required this.runningCount,
    required this.unreadCount,
    this.primaryLabel,
    required this.onTap,
  });

  final int runningCount;
  final int unreadCount;
  final String? primaryLabel;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasRunning = runningCount > 0;
    final label = primaryLabel?.trim().isNotEmpty == true
        ? primaryLabel!.trim()
        : hasRunning
        ? '$runningCount running'
        : null;

    return NakedButton(
      onPressed: onTap,
      semanticLabel: 'activity-center-pill',
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p6,
        ),
        decoration: BoxDecoration(
          color: state.isHovered ? t.colors.overlayHover : t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.pill),
          border: Border.all(
            color: hasRunning
                ? t.colors.accent.withValues(alpha: 0.45)
                : t.colors.border,
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          spacing: t.space.p6,
          children: [
            if (label != null) ...[
              IcIcon(name: 'loader', size: 13, color: t.colors.accent),
              Text(label, style: t.type.captionStrong),
            ],
            IcIcon(
              name: 'bell',
              size: 14,
              color: unreadCount > 0 ? t.colors.accent : t.colors.inkMuted,
            ),
            if (unreadCount > 0)
              IcBadge(label: '$unreadCount', tone: IcStatusTone.thinking),
          ],
        ),
      ),
    );
  }
}

final class IcActivityCenterPopover extends StatefulWidget {
  const IcActivityCenterPopover({
    super.key,
    required this.running,
    required this.notifications,
    required this.onAction,
    this.onMarkRead,
    this.onMarkAllRead,
    this.onClearNotifications,
    this.onOpenActionUrl,
    required this.onClose,
  });

  final List<IcActivityRunningItem> running;
  final List<IcActivityNotificationItem> notifications;
  final void Function(String kind, String id, String action) onAction;
  final ValueChanged<String>? onMarkRead;
  final VoidCallback? onMarkAllRead;
  final VoidCallback? onClearNotifications;
  final ValueChanged<String>? onOpenActionUrl;
  final VoidCallback onClose;

  @override
  State<IcActivityCenterPopover> createState() =>
      _IcActivityCenterPopoverState();
}

final class _IcActivityCenterPopoverState
    extends State<IcActivityCenterPopover> {
  int _tab = 0;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      width: 390,
      constraints: const BoxConstraints(maxHeight: 440),
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Wrap(
                  spacing: t.space.p6,
                  runSpacing: t.space.p4,
                  children: [
                    _TabChip(
                      label: 'Running (${widget.running.length})',
                      selected: _tab == 0,
                      onTap: () => setState(() => _tab = 0),
                    ),
                    _TabChip(
                      label: 'Notifications (${widget.notifications.length})',
                      selected: _tab == 1,
                      onTap: () => setState(() => _tab = 1),
                    ),
                  ],
                ),
              ),
              IcIconButton(
                icon: 'x',
                tooltip: 'Close',
                size: 24,
                onPressed: widget.onClose,
              ),
            ],
          ),
          Flexible(
            child: SingleChildScrollView(
              child: _tab == 0 ? _buildRunning(t) : _buildNotifications(t),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildRunning(IcThemeData t) {
    if (widget.running.isEmpty) {
      return Padding(
        padding: EdgeInsets.all(t.space.p16),
        child: Text(
          'No active downloads, orchestrations, or background jobs.',
          style: t.type.caption.copyWith(color: t.colors.inkMuted),
        ),
      );
    }
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        for (final item in widget.running)
          Container(
            padding: EdgeInsets.all(t.space.p10),
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.button),
              border: Border.all(color: t.colors.border),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p6,
              children: [
                Row(
                  spacing: t.space.p6,
                  children: [
                    Expanded(
                      child: Text(
                        item.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: t.type.captionStrong,
                      ),
                    ),
                    IcBadge(label: item.phase, tone: IcStatusTone.thinking),
                  ],
                ),
                if (item.detail != null && item.detail!.isNotEmpty)
                  Text(
                    item.detail!,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                IcProgressBar(value: item.progress),
                Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  spacing: t.space.p6,
                  children: [
                    if (item.canPause)
                      IcButton(
                        label: 'Pause',
                        icon: 'pause',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.secondary,
                        onPressed: () =>
                            widget.onAction(item.kind, item.id, 'pause'),
                      ),
                    if (item.canResume)
                      IcButton(
                        label: 'Resume',
                        icon: 'play',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.primary,
                        onPressed: () =>
                            widget.onAction(item.kind, item.id, 'resume'),
                      ),
                    if (item.canCancel)
                      IcButton(
                        label: 'Cancel',
                        icon: 'x',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.ghost,
                        onPressed: () =>
                            widget.onAction(item.kind, item.id, 'cancel'),
                      ),
                  ],
                ),
              ],
            ),
          ),
      ],
    );
  }

  Widget _buildNotifications(IcThemeData t) {
    if (widget.notifications.isEmpty) {
      return Padding(
        padding: EdgeInsets.all(t.space.p16),
        child: Text(
          'You are all caught up.',
          style: t.type.caption.copyWith(color: t.colors.inkMuted),
        ),
      );
    }
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        Row(
          mainAxisAlignment: MainAxisAlignment.end,
          spacing: t.space.p6,
          children: [
            if (widget.onMarkAllRead != null)
              IcButton(
                label: 'Mark all read',
                size: IcControlSize.sm,
                tone: IcButtonTone.ghost,
                onPressed: widget.onMarkAllRead,
              ),
            if (widget.onClearNotifications != null)
              IcButton(
                label: 'Clear',
                size: IcControlSize.sm,
                tone: IcButtonTone.ghost,
                onPressed: widget.onClearNotifications,
              ),
          ],
        ),
        for (final n in widget.notifications)
          Container(
            padding: EdgeInsets.all(t.space.p10),
            decoration: BoxDecoration(
              color: n.read ? t.colors.canvas : t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.button),
              border: Border.all(color: t.colors.border),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: t.space.p4,
              children: [
                Row(
                  spacing: t.space.p6,
                  children: [
                    IcIcon(
                      name: _iconForCategory(n.category),
                      size: 14,
                      color: t.colors.accent,
                    ),
                    Expanded(child: Text(n.title, style: t.type.captionStrong)),
                    if (!n.read && widget.onMarkRead != null)
                      IcButton(
                        label: 'Read',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.ghost,
                        onPressed: () => widget.onMarkRead!(n.id),
                      ),
                    if (n.actionUrl != null &&
                        n.actionUrl!.isNotEmpty &&
                        widget.onOpenActionUrl != null)
                      IcButton(
                        label: 'Open',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.ghost,
                        onPressed: () => widget.onOpenActionUrl!(n.actionUrl!),
                      ),
                  ],
                ),
                Text(
                  n.body,
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              ],
            ),
          ),
      ],
    );
  }

  static String _iconForCategory(String category) =>
      switch (category.toLowerCase()) {
        'ai.models' => 'download',
        'orchestration' => 'git-branch',
        'tasks' => 'check-square',
        'storage.backup' => 'shield-check',
        'calls' => 'phone',
        _ => 'bell',
      };
}

final class _TabChip extends StatelessWidget {
  const _TabChip({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onTap,
      builder: (_, _, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p6,
        ),
        decoration: BoxDecoration(
          color: selected ? t.colors.accentSoft : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.sm),
        ),
        child: Text(
          label,
          style: t.type.captionStrong.copyWith(
            color: selected ? t.colors.accent : t.colors.inkMuted,
          ),
        ),
      ),
    );
  }
}
