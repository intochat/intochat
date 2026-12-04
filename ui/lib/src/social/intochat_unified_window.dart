import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../primitives/motion_primitives.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_tokens.dart';
import 'profile_view_model.dart';
import 'social_models.dart';

/// Unified Warm Ink & Paper IntoChat window combining:
/// - Personal Profile & Living Posts (X-style notes + runnable/forkable mini-apps)
/// - Friends directory (with clean modal actions instead of permanent form clutter)
/// - Unified Chats (@ino + human friends)
/// - Collaborative AI Workspaces (Software Engineering, Creative Studio)
class IntoChatUnifiedWindow extends StatefulWidget {
  const IntoChatUnifiedWindow({
    super.key,
    required this.viewModel,
    this.chatBuilder,
    this.workspaceBuilder,
    this.onRunLivingApp,
    this.onForkLivingApp,
  });

  final ProfileViewModel viewModel;
  final Widget Function(BuildContext context, String handle)? chatBuilder;
  final Widget Function(BuildContext context, String workspaceId)? workspaceBuilder;
  final void Function(LivingAppPayload app)? onRunLivingApp;
  final void Function(LivingAppPayload app)? onForkLivingApp;

  @override
  State<IntoChatUnifiedWindow> createState() => _IntoChatUnifiedWindowState();
}

class _IntoChatUnifiedWindowState extends State<IntoChatUnifiedWindow> {
  final TextEditingController _composer = TextEditingController();

  @override
  void dispose() {
    _composer.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = Theme.of(context).extension<UiColors>()!;
    final t = UiTokens.of(context);

    return ListenableBuilder(
      listenable: widget.viewModel,
      builder: (context, _) {
        final vm = widget.viewModel;
        return Container(
          color: c.page,
          child: Row(
            children: [
              _Sidebar(vm: vm, colors: c, tokens: t),
              VerticalDivider(width: 1, thickness: 1, color: c.hairline),
              Expanded(
                child: AnimatedSwitcher(
                  duration: t.base,
                  switchInCurve: t.spring,
                  switchOutCurve: t.ease,
                  child: KeyedSubtree(
                    key: ValueKey('${vm.section.name}:${vm.activeChatHandle}:${vm.activeWorkspaceId}'),
                    child: _buildMain(context, vm, c, t),
                  ),
                ),
              ),
            ],
          ),
        );
      },
    );
  }

  Widget _buildMain(
    BuildContext context,
    ProfileViewModel vm,
    UiColors c,
    UiTokens t,
  ) {
    return switch (vm.section) {
      IntoChatSection.profile => _buildProfileFeed(context, vm, c, t),
      IntoChatSection.friends => _buildFriends(context, vm, c, t),
      IntoChatSection.chat => widget.chatBuilder?.call(
            context,
            vm.activeChatHandle ?? '@ino',
          ) ??
          _EmptyStage(
            icon: LucideIcons.messageSquare,
            title: 'Chat with ${vm.activeChatHandle ?? '@ino'}',
            subtitle: 'Select a thread or start typing.',
            colors: c,
          ),
      IntoChatSection.workspace => widget.workspaceBuilder?.call(
            context,
            vm.activeWorkspaceId ?? 'software-engineering',
          ) ??
          _EmptyStage(
            icon: LucideIcons.layers,
            title: 'Workspace: ${vm.activeWorkspaceId ?? 'Software Engineering'}',
            subtitle: 'Collaborate with your seated agent team.',
            colors: c,
          ),
    };
  }

  Widget _buildProfileFeed(
    BuildContext context,
    ProfileViewModel vm,
    UiColors c,
    UiTokens t,
  ) {
    final p = vm.profile;
    return ListView(
      padding: EdgeInsets.all(t.p20),
      children: [
        // Profile Hero Card
        Container(
          padding: EdgeInsets.all(t.p16),
          decoration: BoxDecoration(
            color: c.surface,
            borderRadius: BorderRadius.circular(t.card),
            border: Border.all(color: c.hairline),
          ),
          child: Row(
            children: [
              CircleAvatar(
                radius: 24,
                backgroundColor: c.accent,
                child: Text(
                  p.initials,
                  style: TextStyle(color: c.onAccent, fontWeight: FontWeight.w700),
                ),
              ),
              SizedBox(width: t.p12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Text(
                          p.displayName,
                          style: TextStyle(
                            color: c.strong,
                            fontSize: 16,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        SizedBox(width: t.p6),
                        Text(
                          '@${p.handle}',
                          style: TextStyle(color: c.muted, fontSize: 13),
                        ),
                      ],
                    ),
                    SizedBox(height: t.p4),
                    Text(
                      p.bio.isEmpty
                          ? '${vm.humanFriends.length} friends · ${vm.posts.length} living posts'
                          : p.bio,
                      style: TextStyle(color: c.body, fontSize: 13),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
        SizedBox(height: t.p16),
        // Inline Composer
        Container(
          padding: EdgeInsets.symmetric(horizontal: t.p12, vertical: t.p8),
          decoration: BoxDecoration(
            color: c.surface,
            borderRadius: BorderRadius.circular(t.input),
            border: Border.all(color: c.inputBorder),
          ),
          child: Row(
            children: [
              Expanded(
                child: TextField(
                  controller: _composer,
                  style: TextStyle(color: c.ink, fontSize: 13),
                  decoration: InputDecoration(
                    hintText: 'Write a post or share a Living Script...',
                    hintStyle: TextStyle(color: c.muted, fontSize: 13),
                    border: InputBorder.none,
                    isDense: true,
                  ),
                  onSubmitted: (value) async {
                    await vm.publishNote(value);
                    _composer.clear();
                  },
                ),
              ),
              const IcGap.sm(),
              IconButton(
                tooltip: 'Attach Script',
                icon: Icon(LucideIcons.zap, size: 16, color: c.muted),
                onPressed: vm.publishing
                    ? null
                    : () => _showAttachScriptDialog(context, vm),
              ),
              const IcGap.xs(),
              FilledButton(
                style: FilledButton.styleFrom(
                  backgroundColor: c.accent,
                  foregroundColor: c.onAccent,
                  padding: EdgeInsets.symmetric(horizontal: t.p14, vertical: t.p8),
                ),
                onPressed: vm.publishing
                    ? null
                    : () async {
                        await vm.publishNote(_composer.text);
                        _composer.clear();
                      },
                child: const Text('Post', style: TextStyle(fontSize: 12, fontWeight: FontWeight.w600)),
              ),
            ],
          ),
        ),
        SizedBox(height: t.p16),
        // Living Posts Stream
        if (vm.posts.isEmpty)
          _EmptyStage(
            icon: LucideIcons.sparkles,
            title: 'No posts yet',
            subtitle: 'Share a note or attach a Behavior Script mini-app above.',
            colors: c,
          )
        else
          for (final post in vm.posts) ...[
            _LivingPostCard(
              post: post,
              colors: c,
              tokens: t,
              onLike: () => vm.toggleLike(post.id),
              onRun: widget.onRunLivingApp,
              onFork: widget.onForkLivingApp ?? (app) => vm.forkLivingApp(app),
            ),
            SizedBox(height: t.p12),
          ],
      ],
    );
  }

  Widget _buildFriends(
    BuildContext context,
    ProfileViewModel vm,
    UiColors c,
    UiTokens t,
  ) {
    final friends = vm.humanFriends;
    return ListView(
      padding: EdgeInsets.all(t.p20),
      children: [
        Wrap(
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          spacing: t.p12,
          runSpacing: t.p8,
          children: [
            Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Friends (${friends.length})',
                  style: TextStyle(color: c.strong, fontSize: 16, fontWeight: FontWeight.w700),
                ),
                Text(
                  'People connected to your brain',
                  style: TextStyle(color: c.muted, fontSize: 12),
                ),
              ],
            ),
            Wrap(
              spacing: t.p8,
              runSpacing: t.p8,
              children: [
                OutlinedButton.icon(
                  onPressed: vm.mintFriendCode,
                  icon: const Icon(LucideIcons.keyRound, size: 14),
                  label: const Text('15-min Code', style: TextStyle(fontSize: 12)),
                ),
                FilledButton.icon(
                  style: FilledButton.styleFrom(
                    backgroundColor: c.accent,
                    foregroundColor: c.onAccent,
                  ),
                  onPressed: () => _showAddFriendDialog(context, vm),
                  icon: const Icon(LucideIcons.userPlus, size: 14),
                  label: const Text('Add Friend', style: TextStyle(fontSize: 12)),
                ),
              ],
            ),
          ],
        ),
        if (vm.mintedCode != null) ...[
          SizedBox(height: t.p12),
          Container(
            padding: EdgeInsets.all(t.p12),
            decoration: BoxDecoration(
              color: c.accentTint,
              borderRadius: BorderRadius.circular(t.sm),
              border: Border.all(color: c.accentBorder),
            ),
            child: Text(
              '15-min Friend Code: ${vm.mintedCode}',
              style: TextStyle(color: c.strong, fontWeight: FontWeight.w600, fontSize: 13),
            ),
          ),
        ],
        if (vm.notice != null) ...[
          SizedBox(height: t.p12),
          Text(vm.notice!, style: TextStyle(color: c.done, fontSize: 12)),
        ],
        SizedBox(height: t.p16),
        if (friends.isEmpty)
          _EmptyStage(
            icon: LucideIcons.users,
            title: 'No connected friends yet',
            subtitle: 'Use "Add Friend" or share a 15-min Friend Code above.',
            colors: c,
          )
        else
          for (final friend in friends) ...[
            Container(
              padding: EdgeInsets.all(t.p12),
              decoration: BoxDecoration(
                color: c.surface,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.hairline),
              ),
              child: Row(
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          '${friend.displayName} (${friend.handle})',
                          style: TextStyle(color: c.strong, fontWeight: FontWeight.w600, fontSize: 13),
                        ),
                        Text(
                          friend.online ? 'Online' : friend.statusLine,
                          style: TextStyle(color: c.muted, fontSize: 12),
                        ),
                      ],
                    ),
                  ),
                  FilledButton(
                    style: FilledButton.styleFrom(
                      backgroundColor: c.accent,
                      foregroundColor: c.onAccent,
                    ),
                    onPressed: () => vm.openChat(friend.handle),
                    child: const Text('Chat', style: TextStyle(fontSize: 12)),
                  ),
                ],
              ),
            ),
            SizedBox(height: t.p8),
          ],
      ],
    );
  }

  Future<void> _showAttachScriptDialog(BuildContext context, ProfileViewModel vm) async {
    final appIdCtrl = TextEditingController();
    final titleCtrl = TextEditingController();
    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Attach Living Script'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(controller: appIdCtrl, decoration: const InputDecoration(hintText: 'Script / App ID (e.g. app.pomodoro)')),
            const IcGap.sm(),
            TextField(controller: titleCtrl, decoration: const InputDecoration(hintText: 'Title')),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(), child: const Text('Cancel')),
          FilledButton(
            onPressed: () async {
              await vm.publishLivingApp(
                caption: _composer.text,
                appId: appIdCtrl.text,
                title: titleCtrl.text,
              );
              _composer.clear();
              if (ctx.mounted) Navigator.of(ctx).pop();
            },
            child: const Text('Publish'),
          ),
        ],
      ),
    );
    appIdCtrl.dispose();
    titleCtrl.dispose();
  }

  Future<void> _showAddFriendDialog(BuildContext context, ProfileViewModel vm) async {
    final handleCtrl = TextEditingController();
    final noteCtrl = TextEditingController();
    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Add Friend by @handle'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(controller: handleCtrl, decoration: const InputDecoration(hintText: '@alice')),
            const SizedBox(height: 8),
            TextField(controller: noteCtrl, decoration: const InputDecoration(hintText: 'Optional note')),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(), child: const Text('Cancel')),
          FilledButton(
            onPressed: () async {
              await vm.sendFriendRequest(handleCtrl.text, note: noteCtrl.text);
              if (ctx.mounted) Navigator.of(ctx).pop();
            },
            child: const Text('Send Request'),
          ),
        ],
      ),
    );
    handleCtrl.dispose();
    noteCtrl.dispose();
  }
}

class _Sidebar extends StatelessWidget {
  const _Sidebar({required this.vm, required this.colors, required this.tokens});

  final ProfileViewModel vm;
  final UiColors colors;
  final UiTokens tokens;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: 204,
      color: colors.recessed,
      padding: EdgeInsets.symmetric(horizontal: tokens.p8, vertical: tokens.p10),
      child: ListView(
        children: [
          _SectionLabel('YOU', colors),
          _NavRow(
            icon: LucideIcons.user,
            label: 'Profile & Posts',
            badge: '${vm.posts.length}',
            selected: vm.section == IntoChatSection.profile,
            colors: colors,
            onTap: () => vm.selectSection(IntoChatSection.profile),
          ),
          _NavRow(
            icon: LucideIcons.users,
            label: 'Friends',
            badge: '${vm.humanFriends.length}',
            selected: vm.section == IntoChatSection.friends,
            colors: colors,
            onTap: () => vm.selectSection(IntoChatSection.friends),
          ),
          SizedBox(height: tokens.p10),
          _SectionLabel('CHATS & AGENTS', colors),
          _NavRow(
            icon: LucideIcons.sparkles,
            label: 'Ino',
            badge: 'AI',
            selected: vm.section == IntoChatSection.chat && vm.activeChatHandle == '@ino',
            colors: colors,
            onTap: () => vm.openChat('@ino'),
          ),
          for (final friend in vm.humanFriends)
            _NavRow(
              icon: LucideIcons.messageSquare,
              label: friend.displayName,
              selected: vm.section == IntoChatSection.chat && vm.activeChatHandle == friend.handle,
              colors: colors,
              onTap: () => vm.openChat(friend.handle),
            ),
          SizedBox(height: tokens.p10),
          _SectionLabel('WORKSPACES', colors),
          _NavRow(
            icon: LucideIcons.code,
            label: 'Software Eng.',
            selected: vm.section == IntoChatSection.workspace && vm.activeWorkspaceId == 'software-engineering',
            colors: colors,
            onTap: () => vm.openWorkspace('software-engineering'),
          ),
          _NavRow(
            icon: LucideIcons.palette,
            label: 'Creative Studio',
            selected: vm.section == IntoChatSection.workspace && vm.activeWorkspaceId == 'creative-studio',
            colors: colors,
            onTap: () => vm.openWorkspace('creative-studio'),
          ),
        ],
      ),
    );
  }
}

class _SectionLabel extends StatelessWidget {
  const _SectionLabel(this.text, this.colors);
  final String text;
  final UiColors colors;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(8, 6, 8, 4),
        child: Text(
          text,
          style: TextStyle(
            color: colors.muted,
            fontSize: 10,
            fontWeight: FontWeight.w700,
            letterSpacing: 0.8,
          ),
        ),
      );
}

class _NavRow extends StatelessWidget {
  const _NavRow({
    required this.icon,
    required this.label,
    required this.selected,
    required this.colors,
    required this.onTap,
    this.badge,
  });

  final IconData icon;
  final String label;
  final bool selected;
  final UiColors colors;
  final VoidCallback onTap;
  final String? badge;

  @override
  Widget build(BuildContext context) {
    return IcPressable(
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
        decoration: BoxDecoration(
          color: selected ? colors.surface : Colors.transparent,
          borderRadius: BorderRadius.circular(8),
          border: Border.all(color: selected ? colors.hairline : Colors.transparent),
        ),
        child: Row(
          children: [
            Icon(icon, size: 15, color: selected ? colors.strong : colors.muted),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                label,
                overflow: TextOverflow.ellipsis,
                style: TextStyle(
                  color: selected ? colors.strong : colors.body,
                  fontSize: 13,
                  fontWeight: selected ? FontWeight.w600 : FontWeight.w400,
                ),
              ),
            ),
            if (badge != null)
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
                decoration: BoxDecoration(
                  color: colors.elevated,
                  borderRadius: BorderRadius.circular(999),
                ),
                child: Text(badge!, style: TextStyle(color: colors.muted, fontSize: 11)),
              ),
          ],
        ),
      ),
    );
  }
}

class _LivingPostCard extends StatelessWidget {
  const _LivingPostCard({
    required this.post,
    required this.colors,
    required this.tokens,
    required this.onLike,
    this.onRun,
    this.onFork,
  });

  final LivingPost post;
  final UiColors colors;
  final UiTokens tokens;
  final VoidCallback onLike;
  final void Function(LivingAppPayload app)? onRun;
  final void Function(LivingAppPayload app)? onFork;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: EdgeInsets.all(tokens.p14),
      decoration: BoxDecoration(
        color: colors.surface,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: colors.hairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Text(
                post.authorHandle,
                style: TextStyle(color: colors.strong, fontWeight: FontWeight.w700, fontSize: 13),
              ),
              Text(
                post.visibility,
                style: TextStyle(color: colors.muted, fontSize: 11),
              ),
            ],
          ),
          SizedBox(height: tokens.p8),
          switch (post.payload) {
            NotePayload(:final markdown) => Text(
                markdown,
                style: TextStyle(color: colors.body, fontSize: 13, height: 1.45),
              ),
            final LivingAppPayload app => Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(app.caption, style: TextStyle(color: colors.body, fontSize: 13)),
                  SizedBox(height: tokens.p8),
                  Container(
                    padding: EdgeInsets.all(tokens.p10),
                    decoration: BoxDecoration(
                      color: colors.recessed,
                      borderRadius: BorderRadius.circular(tokens.sm),
                      border: Border.all(color: colors.hairline),
                    ),
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                app.title,
                                style: TextStyle(color: colors.strong, fontWeight: FontWeight.w600, fontSize: 13),
                              ),
                              if (app.description.isNotEmpty)
                                Text(app.description, style: TextStyle(color: colors.muted, fontSize: 11)),
                            ],
                          ),
                        ),
                        FilledButton(
                          style: FilledButton.styleFrom(
                            backgroundColor: colors.accent,
                            foregroundColor: colors.onAccent,
                          ),
                          onPressed: () => onRun?.call(app),
                          child: const Text('Run', style: TextStyle(fontSize: 12)),
                        ),
                        if (app.allowFork) ...[
                          SizedBox(width: tokens.p6),
                          OutlinedButton(
                            onPressed: () => onFork?.call(app),
                            child: const Text('Fork', style: TextStyle(fontSize: 12)),
                          ),
                        ],
                      ],
                    ),
                  ),
                ],
              ),
          },
          SizedBox(height: tokens.p8),
          Row(
            children: [
              InkWell(
                onTap: onLike,
                child: Row(
                  children: [
                    Icon(
                      LucideIcons.heart,
                      size: 14,
                      color: post.likedByMe ? colors.accent : colors.muted,
                    ),
                    const SizedBox(width: 4),
                    Text('${post.reactionCount}', style: TextStyle(color: colors.muted, fontSize: 12)),
                  ],
                ),
              ),
              SizedBox(width: tokens.p16),
              Icon(LucideIcons.messageCircle, size: 14, color: colors.muted),
              const SizedBox(width: 4),
              Text('${post.commentCount}', style: TextStyle(color: colors.muted, fontSize: 12)),
            ],
          ),
        ],
      ),
    );
  }
}

class _EmptyStage extends StatelessWidget {
  const _EmptyStage({
    required this.icon,
    required this.title,
    required this.subtitle,
    required this.colors,
  });

  final IconData icon;
  final String title;
  final String subtitle;
  final UiColors colors;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(vertical: 36, horizontal: 20),
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: colors.surface,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: colors.hairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 24, color: colors.muted),
          const SizedBox(height: 10),
          Text(title, style: TextStyle(color: colors.strong, fontSize: 14, fontWeight: FontWeight.w600)),
          const SizedBox(height: 4),
          Text(subtitle, textAlign: TextAlign.center, style: TextStyle(color: colors.muted, fontSize: 12)),
        ],
      ),
    );
  }
}
