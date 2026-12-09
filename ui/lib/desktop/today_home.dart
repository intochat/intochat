import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../src/generated/wire_models.dart'
    show DesktopWindowProjection, PresenceState;

/// The OS home: a calm command centre for people and agents.
///
/// It replaces the graph/whiteboard home. The graph remains available as the
/// Explore surface; the home answers “what needs me now?”.
final class TodayHome extends StatelessWidget {
  const TodayHome({
    super.key,
    this.apps = const [],
    this.windows = const [],
    this.presence,
    this.unreadNotifications = 0,
    this.profileMenu,
    required this.onOpenStage,
    required this.onOpenChat,
    required this.onOpenApps,
    required this.onOpenSettings,
  });

  final List<SmartAppTileSpec> apps;
  final List<DesktopWindowProjection> windows;
  final PresenceState? presence;
  final int unreadNotifications;
  final Widget? profileMenu;
  final VoidCallback onOpenStage;
  final VoidCallback onOpenChat;
  final VoidCallback onOpenApps;
  final VoidCallback onOpenSettings;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: LayoutBuilder(
        builder: (context, constraints) {
          final wide = constraints.maxWidth >= 1040;
          return SingleChildScrollView(
            padding: EdgeInsets.fromLTRB(
              wide ? 32 : 16,
              wide ? 28 : 18,
              wide ? 32 : 16,
              28,
            ),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 1180),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _Header(
                      wide: wide,
                      presence: presence,
                      unreadNotifications: unreadNotifications,
                      profileMenu: profileMenu,
                      onOpenStage: onOpenStage,
                      onOpenApps: onOpenApps,
                      onOpenSettings: onOpenSettings,
                    ),
                    const SizedBox(height: 22),
                    if (wide)
                      Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Expanded(
                            child: _Feed(
                              onOpenStage: onOpenStage,
                              onOpenChat: onOpenChat,
                              onOpenApps: onOpenApps,
                              openWindowCount: windows.length,
                            ),
                          ),
                          const SizedBox(width: 16),
                          SizedBox(
                            width: 336,
                            child: _InoRail(
                              presence: presence,
                              appCount: apps.length,
                              onOpenStage: onOpenStage,
                              onOpenChat: onOpenChat,
                              onOpenApps: onOpenApps,
                            ),
                          ),
                        ],
                      )
                    else ...[
                      _Feed(
                        onOpenStage: onOpenStage,
                        onOpenChat: onOpenChat,
                        onOpenApps: onOpenApps,
                        openWindowCount: windows.length,
                      ),
                      const SizedBox(height: 14),
                      _InoRail(
                        presence: presence,
                        appCount: apps.length,
                        onOpenStage: onOpenStage,
                        onOpenChat: onOpenChat,
                        onOpenApps: onOpenApps,
                      ),
                    ],
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
  }
}

final class _Header extends StatelessWidget {
  const _Header({
    required this.wide,
    required this.presence,
    required this.unreadNotifications,
    required this.profileMenu,
    required this.onOpenStage,
    required this.onOpenApps,
    required this.onOpenSettings,
  });

  final bool wide;
  final PresenceState? presence;
  final int unreadNotifications;
  final Widget? profileMenu;
  final VoidCallback onOpenStage;
  final VoidCallback onOpenApps;
  final VoidCallback onOpenSettings;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Text(
                    'Today',
                    style: UiType.displayStyle(
                      30,
                      weight: FontWeight.w800,
                      color: c.textStrong,
                    ),
                  ),
                  if (unreadNotifications > 0) ...[
                    const SizedBox(width: 8),
                    UiTag(
                      '$unreadNotifications',
                      tone: UiNodeTone.error,
                      icon: LucideIcons.bell,
                    ),
                  ],
                ],
              ),
              const SizedBox(height: 4),
              Text(
                '${_todayLabel()} · ${_greeting(presence)}',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(13, color: c.textMuted),
              ),
            ],
          ),
        ),
        if (wide) ...[
          UiMixButton.preset(
            label: 'New stage',
            style: UiMixButtonStyle.secondary,
            iconData: LucideIcons.plus,
            compact: true,
            onPressed: onOpenStage,
          ),
          const SizedBox(width: 8),
        ],
        UiMixIconButton(
          icon: LucideIcons.layoutGrid,
          tooltip: 'All apps',
          size: 34,
          iconSize: 16,
          onPressed: onOpenApps,
        ),
        UiMixIconButton(
          icon: LucideIcons.settings,
          tooltip: 'Settings',
          size: 34,
          iconSize: 16,
          onPressed: onOpenSettings,
        ),
        if (profileMenu != null) ...[const SizedBox(width: 4), profileMenu!],
      ],
    );
  }

  static String _todayLabel() {
    final now = DateTime.now();
    const weekdays = [
      'Monday',
      'Tuesday',
      'Wednesday',
      'Thursday',
      'Friday',
      'Saturday',
      'Sunday',
    ];
    const months = [
      'January',
      'February',
      'March',
      'April',
      'May',
      'June',
      'July',
      'August',
      'September',
      'October',
      'November',
      'December',
    ];
    return '${weekdays[now.weekday - 1]} ${now.day} ${months[now.month - 1]}';
  }

  static String _greeting(PresenceState? presence) => switch (presence) {
    PresenceState.working => 'Ino is working',
    PresenceState.listening => 'Ino is listening',
    PresenceState.waiting => 'Ino is waiting for you',
    _ => 'Ino is ready',
  };
}

final class _Feed extends StatelessWidget {
  const _Feed({
    required this.onOpenStage,
    required this.onOpenChat,
    required this.onOpenApps,
    required this.openWindowCount,
  });

  final VoidCallback onOpenStage;
  final VoidCallback onOpenChat;
  final VoidCallback onOpenApps;
  final int openWindowCount;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _NeedsYouPanel(onOpenStage: onOpenStage, onOpenChat: onOpenChat),
        const SizedBox(height: 14),
        _LivePanel(onOpenStage: onOpenStage, openWindowCount: openWindowCount),
        const SizedBox(height: 14),
        _RecentPanel(onOpenStage: onOpenStage),
        const SizedBox(height: 14),
        _SpacesPanel(onOpenStage: onOpenStage, onOpenApps: onOpenApps),
      ],
    );
  }
}

final class _NeedsYouPanel extends StatelessWidget {
  const _NeedsYouPanel({required this.onOpenStage, required this.onOpenChat});

  final VoidCallback onOpenStage;
  final VoidCallback onOpenChat;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: c.accentTint,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.accent.withValues(alpha: .38)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.hand, size: 18, color: c.accent),
              const SizedBox(width: 8),
              Text(
                'Needs you',
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                ),
              ),
              const Spacer(),
              const UiTag('3', tone: UiNodeTone.accent, icon: LucideIcons.bell),
            ],
          ),
          const SizedBox(height: 12),
          _NeedsItem(
            icon: LucideIcons.gitPullRequestArrow,
            title: 'Review the deploy plan',
            detail: 'Engineer · 3 changes in gateway/routes.ts',
            action: 'Review',
            onPressed: onOpenStage,
          ),
          const SizedBox(height: 8),
          _NeedsItem(
            icon: LucideIcons.messageCircleQuestion,
            title: 'Ino is waiting on the queue decision',
            detail: 'Cloud architecture review · 2 participants',
            action: 'Answer',
            onPressed: onOpenChat,
          ),
        ],
      ),
    );
  }
}

final class _NeedsItem extends StatelessWidget {
  const _NeedsItem({
    required this.icon,
    required this.title,
    required this.detail,
    required this.action,
    required this.onPressed,
  });

  final IconData icon;
  final String title;
  final String detail;
  final String action;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        color: c.surfaceCard.withValues(alpha: .82),
        borderRadius: BorderRadius.circular(tokens.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          Container(
            width: 30,
            height: 30,
            decoration: BoxDecoration(
              color: c.accentTint,
              borderRadius: BorderRadius.circular(tokens.sm),
            ),
            child: Icon(icon, size: 15, color: c.accent),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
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
          const SizedBox(width: 8),
          UiMixButton.preset(
            label: action,
            style: UiMixButtonStyle.primary,
            compact: true,
            onPressed: onPressed,
          ),
        ],
      ),
    );
  }
}

final class _LivePanel extends StatelessWidget {
  const _LivePanel({required this.onOpenStage, required this.openWindowCount});

  final VoidCallback onOpenStage;
  final int openWindowCount;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Panel(
      title: 'Live now',
      trailing: UiTag(
        '${openWindowCount + 2} running',
        tone: UiNodeTone.done,
        icon: LucideIcons.radio,
      ),
      child: Column(
        children: [
          _LiveRow(
            icon: LucideIcons.sparkles,
            tint: c.working,
            title: 'Engineer · deploy path',
            detail: 'Reading the gateway · step 2 of 4',
            trailing: '2m 14s',
            progress: .55,
            onPressed: onOpenStage,
          ),
          Divider(height: 18, color: c.borderHairline),
          _LiveRow(
            icon: LucideIcons.phoneCall,
            tint: c.done,
            title: 'Ino + Maya · voice',
            detail: 'Cloud architecture review',
            trailing: 'Live',
            onPressed: onOpenStage,
          ),
        ],
      ),
    );
  }
}

final class _LiveRow extends StatelessWidget {
  const _LiveRow({
    required this.icon,
    required this.tint,
    required this.title,
    required this.detail,
    required this.trailing,
    required this.onPressed,
    this.progress,
  });

  final IconData icon;
  final Color tint;
  final String title;
  final String detail;
  final String trailing;
  final VoidCallback onPressed;
  final double? progress;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      onTap: onPressed,
      borderRadius: BorderRadius.circular(tokens.sm),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 2, vertical: 4),
        child: Row(
          children: [
            Container(
              width: 32,
              height: 32,
              decoration: BoxDecoration(
                color: tint.withValues(alpha: .12),
                borderRadius: BorderRadius.circular(tokens.sm),
              ),
              child: Icon(icon, size: 15, color: tint),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 2),
                  if (progress != null)
                    ClipRRect(
                      borderRadius: BorderRadius.circular(999),
                      child: LinearProgressIndicator(
                        value: progress,
                        minHeight: 3,
                        backgroundColor: c.recessed,
                        valueColor: AlwaysStoppedAnimation(tint),
                      ),
                    )
                  else
                    Text(
                      detail,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(11.5, color: c.textMuted),
                    ),
                ],
              ),
            ),
            const SizedBox(width: 8),
            Text(
              trailing,
              style: UiType.tabularStyle(
                11.5,
                weight: FontWeight.w600,
                color: c.textMuted,
              ),
            ),
            const SizedBox(width: 2),
            Icon(LucideIcons.chevronRight, size: 14, color: c.textMuted),
          ],
        ),
      ),
    );
  }
}

final class _RecentPanel extends StatelessWidget {
  const _RecentPanel({required this.onOpenStage});

  final VoidCallback onOpenStage;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Panel(
      title: 'Recent',
      trailing: Text(
        'Open all',
        style: UiType.textStyle(11.5, weight: FontWeight.w600, color: c.accent),
      ),
      child: Column(
        children: [
          _RecentRow(
            icon: LucideIcons.workflow,
            title: 'Cloud architecture review',
            detail: 'Stage · you, Maya, Ino',
            time: '12m',
            onPressed: onOpenStage,
          ),
          _RecentRow(
            icon: LucideIcons.penTool,
            title: 'Queue retry design',
            detail: 'Markdraw · 5 shapes',
            time: '1h',
            onPressed: onOpenStage,
          ),
          _RecentRow(
            icon: LucideIcons.fileDiff,
            title: 'gateway/routes.ts',
            detail: 'Engineer run · +18 −4',
            time: '2h',
            onPressed: onOpenStage,
          ),
        ],
      ),
    );
  }
}

final class _RecentRow extends StatelessWidget {
  const _RecentRow({
    required this.icon,
    required this.title,
    required this.detail,
    required this.time,
    required this.onPressed,
  });

  final IconData icon;
  final String title;
  final String detail;
  final String time;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      onTap: onPressed,
      borderRadius: BorderRadius.circular(tokens.sm),
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 6),
        child: Row(
          children: [
            Icon(icon, size: 16, color: c.textMuted),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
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
            Text(time, style: UiType.tabularStyle(11.5, color: c.textMuted)),
            Icon(LucideIcons.chevronRight, size: 14, color: c.textMuted),
          ],
        ),
      ),
    );
  }
}

final class _SpacesPanel extends StatelessWidget {
  const _SpacesPanel({required this.onOpenStage, required this.onOpenApps});

  final VoidCallback onOpenStage;
  final VoidCallback onOpenApps;

  @override
  Widget build(BuildContext context) {
    return _Panel(
      title: 'Spaces',
      trailing: const UiTag(
        '3',
        tone: UiNodeTone.neutral,
        icon: LucideIcons.layers,
      ),
      child: Wrap(
        spacing: 8,
        runSpacing: 8,
        children: [
          _SpaceChip(
            label: 'Cloud',
            detail: '3 people · 1 stage',
            onTap: onOpenStage,
          ),
          _SpaceChip(label: 'Product', detail: 'You + Ino', onTap: onOpenStage),
          _SpaceChip(
            label: 'Personal',
            detail: '2 automations',
            onTap: onOpenApps,
          ),
        ],
      ),
    );
  }
}

final class _SpaceChip extends StatelessWidget {
  const _SpaceChip({
    required this.label,
    required this.detail,
    required this.onTap,
  });

  final String label;
  final String detail;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(tokens.button),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(tokens.button),
          border: Border.all(color: c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(LucideIcons.folderKanban, size: 14, color: c.textMuted),
            const SizedBox(width: 7),
            Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  label,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                Text(detail, style: UiType.textStyle(11.5, color: c.textMuted)),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

final class _InoRail extends StatelessWidget {
  const _InoRail({
    required this.presence,
    required this.appCount,
    required this.onOpenStage,
    required this.onOpenChat,
    required this.onOpenApps,
  });

  final PresenceState? presence;
  final int appCount;
  final VoidCallback onOpenStage;
  final VoidCallback onOpenChat;
  final VoidCallback onOpenApps;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          padding: const EdgeInsets.all(16),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.sm(c),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  _InoBadge(size: 42, onTap: onOpenChat),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Ino',
                          style: UiType.textStyle(
                            15,
                            weight: FontWeight.w700,
                            color: c.textStrong,
                          ),
                        ),
                        Text(
                          presence == PresenceState.working
                              ? 'Working with you'
                              : 'Ready to work with you',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(11.5, color: c.textMuted),
                        ),
                      ],
                    ),
                  ),
                  const UiTag(
                    'Here',
                    tone: UiNodeTone.done,
                    icon: LucideIcons.sparkles,
                  ),
                ],
              ),
              const SizedBox(height: 14),
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 2,
                ),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(tokens.button),
                  border: Border.all(color: c.borderInput),
                ),
                child: Row(
                  children: [
                    Icon(LucideIcons.command, size: 15, color: c.textMuted),
                    const SizedBox(width: 8),
                    Expanded(
                      child: TextField(
                        onSubmitted: (_) => onOpenStage(),
                        style: UiType.textStyle(12.5, color: c.textStrong),
                        decoration: InputDecoration(
                          isDense: true,
                          border: InputBorder.none,
                          hintText: 'Ask Ino to open or build…',
                          hintStyle: UiType.textStyle(12.5, color: c.textMuted),
                          contentPadding: const EdgeInsets.symmetric(
                            vertical: 10,
                          ),
                        ),
                      ),
                    ),
                    UiMixIconButton(
                      icon: LucideIcons.arrowUp,
                      tooltip: 'Ask Ino',
                      size: 28,
                      iconSize: 14,
                      onPressed: onOpenStage,
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: UiMixButton.preset(
                      label: 'Open stage',
                      style: UiMixButtonStyle.primary,
                      iconData: LucideIcons.layoutPanelLeft,
                      compact: true,
                      onPressed: onOpenStage,
                    ),
                  ),
                  const SizedBox(width: 6),
                  UiMixButton.preset(
                    label: 'Canvas',
                    style: UiMixButtonStyle.secondary,
                    iconData: LucideIcons.penTool,
                    compact: true,
                    onPressed: onOpenStage,
                  ),
                ],
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),
        _Panel(
          title: 'Quick actions',
          child: GridView.count(
            crossAxisCount: 2,
            shrinkWrap: true,
            physics: const NeverScrollableScrollPhysics(),
            mainAxisSpacing: 8,
            crossAxisSpacing: 8,
            childAspectRatio: 2.4,
            children: [
              _QuickTile(
                icon: LucideIcons.layoutPanelLeft,
                label: 'New stage',
                onTap: onOpenStage,
              ),
              _QuickTile(
                icon: LucideIcons.penTool,
                label: 'New canvas',
                onTap: onOpenStage,
              ),
              _QuickTile(
                icon: LucideIcons.layoutGrid,
                label: appCount > 0 ? 'All apps ($appCount)' : 'All apps',
                onTap: onOpenApps,
              ),
              _QuickTile(
                icon: LucideIcons.phoneCall,
                label: 'Start call',
                onTap: onOpenChat,
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),
        _Panel(
          title: 'People',
          trailing: const UiTag(
            '3 here',
            tone: UiNodeTone.done,
            icon: LucideIcons.users,
          ),
          child: Row(
            children: [
              const UiAvatar(name: 'Maya', size: 30),
              const SizedBox(width: 6),
              const UiAvatar(name: 'You', size: 30),
              const SizedBox(width: 6),
              const UiAvatar(
                name: 'Ino',
                size: 30,
                statusIcon: LucideIcons.sparkles,
              ),
              const Spacer(),
              Text(
                'Ino is listening',
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

final class _InoBadge extends StatelessWidget {
  const _InoBadge({required this.size, required this.onTap});

  final double size;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Semantics(
      button: true,
      label: 'Ino',
      child: InkWell(
        onTap: onTap,
        customBorder: const CircleBorder(),
        child: Container(
          width: size,
          height: size,
          decoration: BoxDecoration(
            color: c.accentTint,
            shape: BoxShape.circle,
            border: Border.all(color: c.accent.withValues(alpha: .45)),
          ),
          child: Icon(LucideIcons.sparkles, size: size * .42, color: c.accent),
        ),
      ),
    );
  }
}

final class _QuickTile extends StatelessWidget {
  const _QuickTile({
    required this.icon,
    required this.label,
    required this.onTap,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(tokens.button),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(tokens.button),
          border: Border.all(color: c.borderHairline),
        ),
        child: Row(
          children: [
            Icon(icon, size: 15, color: c.accent),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

final class _Panel extends StatelessWidget {
  const _Panel({required this.title, required this.child, this.trailing});

  final String title;
  final Widget child;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.sm(c),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  title,
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
              ),
              ?trailing,
            ],
          ),
          const SizedBox(height: 10),
          child,
        ],
      ),
    );
  }
}
