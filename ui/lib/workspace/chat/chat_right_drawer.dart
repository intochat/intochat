import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'skill_bundle_card.dart';
import 'spaces_client.dart';
import 'spaces_controller.dart';

/// 320 px toggleable right-hand drawer (`Zone 4`) for Sub-Thread replies,
/// Pinned `.intochatskill` cards, and Role-grouped Space Member & Agent Roster.
class ChatRightDrawer extends StatefulWidget {
  const ChatRightDrawer({
    super.key,
    required this.spacesController,
    required this.chatController,
  });

  static const double width = 320;
  final SpacesController spacesController;
  final ChatWorkspaceController chatController;

  @override
  State<ChatRightDrawer> createState() => _ChatRightDrawerState();
}

class _ChatRightDrawerState extends State<ChatRightDrawer> {
  final _replyCtrl = TextEditingController();

  @override
  void dispose() {
    _replyCtrl.dispose();
    super.dispose();
  }

  Future<void> _sendSubThreadReply() async {
    final text = _replyCtrl.text.trim();
    final rootId = widget.spacesController.subThreadRootEntryId;
    final threadId = widget.chatController.activeThreadId;
    if (text.isEmpty || rootId == null || threadId == null) return;
    _replyCtrl.clear();
    await widget.chatController.client.sendMessage(
      threadId,
      text,
      replyToEntryId: rootId,
    );
    await widget.chatController.refreshActiveThread(silent: true);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final tab = widget.spacesController.rightDrawerTab;

    return Container(
      key: const ValueKey('chat-right-drawer'),
      width: ChatRightDrawer.width,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(left: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 52,
            padding: EdgeInsets.symmetric(horizontal: tokens.p10),
            decoration: BoxDecoration(
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                _tab(c, tokens, 'Thread', ChatRightDrawerTab.subThread, tab),
                SizedBox(width: tokens.p4),
                _tab(c, tokens, 'Pins', ChatRightDrawerTab.pinned, tab),
                SizedBox(width: tokens.p4),
                _tab(c, tokens, 'Roster', ChatRightDrawerTab.members, tab),
                const Spacer(),
                UiMixIconButton(
                  key: const ValueKey('right-drawer-close-btn'),
                  icon: LucideIcons.x,
                  tooltip: 'Close drawer',
                  size: 26,
                  iconSize: 14,
                  onPressed: widget.spacesController.closeRightDrawer,
                ),
              ],
            ),
          ),
          Expanded(
            child: switch (tab) {
              ChatRightDrawerTab.subThread => _buildSubThreadPane(c, tokens),
              ChatRightDrawerTab.pinned => _buildPinnedPane(c, tokens),
              ChatRightDrawerTab.members => _buildMembersPane(c, tokens),
            },
          ),
        ],
      ),
    );
  }

  Widget _tab(
    UiColors c,
    UiTokens tokens,
    String label,
    ChatRightDrawerTab target,
    ChatRightDrawerTab current,
  ) {
    final sel = current == target;
    return InkWell(
      key: ValueKey('right-drawer-tab-${target.name}'),
      onTap: () => widget.spacesController.toggleRightDrawer(tab: target),
      borderRadius: BorderRadius.circular(tokens.sm),
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: tokens.p8,
          vertical: tokens.p4,
        ),
        decoration: BoxDecoration(
          color: sel ? c.surfaceCard : UiColors.transparent,
          borderRadius: BorderRadius.circular(tokens.sm),
          border: sel ? Border.all(color: c.borderHairline) : null,
        ),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: sel ? FontWeight.w700 : FontWeight.w500,
            color: sel ? c.textStrong : c.textMuted,
          ),
        ),
      ),
    );
  }

  Widget _buildSubThreadPane(UiColors c, UiTokens tokens) {
    final entries = widget.chatController.visibleEntries;
    final rootId = widget.spacesController.subThreadRootEntryId;
    final root =
        entries.where((e) => e.id == rootId).firstOrNull ?? entries.lastOrNull;
    if (root == null) {
      return Center(
        child: Padding(
          padding: EdgeInsets.all(tokens.p16),
          child: Text(
            'Select a message to open or start a sub-thread.',
            textAlign: TextAlign.center,
            style: UiType.textStyle(12.5, color: c.textMuted),
          ),
        ),
      );
    }
    final replies = [
      for (final e in entries)
        if (e.threadRootEntryId == root.id || e.replyToEntryId == root.id) e,
    ];
    final replyLabel =
        '${replies.length} ${replies.length == 1 ? 'reply' : 'replies'}';
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Expanded(
          child: ListView(
            padding: EdgeInsets.all(tokens.p12),
            children: [
              _entryBox(c, tokens, root, isRoot: true),
              Padding(
                padding: EdgeInsets.symmetric(vertical: tokens.p8),
                child: Text(
                  replyLabel,
                  style: UiType.tabularStyle(11.5, color: c.textMuted),
                ),
              ),
              for (final r in replies) _entryBox(c, tokens, r, isRoot: false),
            ],
          ),
        ),
        Container(
          padding: EdgeInsets.all(tokens.p10),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            border: Border(top: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Expanded(
                child: UiMixField(
                  key: const ValueKey('sub-thread-reply-input'),
                  label: '',
                  controller: _replyCtrl,
                  placeholder: 'Reply in thread…',
                ),
              ),
              SizedBox(width: tokens.p6),
              UiMixIconButton(
                key: const ValueKey('sub-thread-reply-send'),
                icon: LucideIcons.send,
                tooltip: 'Send thread reply',
                size: 32,
                iconSize: 15,
                onPressed: () => unawaited(_sendSubThreadReply()),
              ),
            ],
          ),
        ),
      ],
    );
  }

  Widget _entryBox(
    UiColors c,
    UiTokens tokens,
    ChatEntryDto entry, {
    required bool isRoot,
  }) => Container(
    margin: EdgeInsets.only(bottom: tokens.p8),
    padding: EdgeInsets.all(tokens.p10),
    decoration: BoxDecoration(
      color: isRoot ? c.surfaceCard : c.surfacePage,
      borderRadius: BorderRadius.circular(tokens.input),
      border: Border.all(color: c.borderHairline),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          entry.senderName.isEmpty ? 'Member' : entry.senderName,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w700,
            color: c.textStrong,
          ),
        ),
        SizedBox(height: tokens.p4),
        Text(entry.text, style: UiType.textStyle(13, color: c.textBody)),
      ],
    ),
  );

  Widget _buildPinnedPane(UiColors c, UiTokens tokens) {
    final embeds = <RichEmbedDto>[
      for (final e in widget.chatController.visibleEntries) ...e.embeds,
      for (final p in widget.spacesController.feedPosts) ...p.embeds,
    ];
    return ListView(
      padding: EdgeInsets.all(tokens.p12),
      children: [
        UiMixButton.preset(
          key: const ValueKey('crystallize-channel-skill-btn'),
          label: 'Crystallize .intochatskill',
          style: UiMixButtonStyle.secondary,
          onPressed: () {
            final name =
                widget.spacesController.activeChannel?.name ?? 'workflow';
            unawaited(
              widget.spacesController.crystallizeActiveChannel(
                'Solved #$name Skill',
              ),
            );
          },
        ),
        SizedBox(height: tokens.p10),
        if (embeds.isEmpty)
          Text(
            'No crystallized skills or pinned artifacts yet.',
            style: UiType.textStyle(12.5, color: c.textMuted),
          ),
        for (final embed in embeds)
          SkillBundleCard(
            embed: embed,
            installed: widget.spacesController.isSkillInstalled(
              embed.targetId ?? embed.title,
            ),
            onInstall: (e) => widget.spacesController.markSkillInstalled(
              e.targetId ?? e.title,
            ),
          ),
      ],
    );
  }

  Widget _buildMembersPane(UiColors c, UiTokens tokens) {
    final members = widget.spacesController.activeSpace?.members ?? [];
    return ListView(
      padding: EdgeInsets.all(tokens.p12),
      children: [
        for (final role in SpaceRole.values.reversed)
          if (members.any((m) => m.role == role)) ...[
            Padding(
              padding: EdgeInsets.only(top: tokens.p8, bottom: tokens.p4),
              child: Text(
                role.label.toUpperCase(),
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w700,
                  color: c.textMuted,
                ),
              ),
            ),
            for (final m in members.where((m) => m.role == role))
              Padding(
                padding: EdgeInsets.symmetric(vertical: tokens.p4),
                child: Row(
                  children: [
                    Icon(
                      m.isAgent ? LucideIcons.sparkles : LucideIcons.circleUser,
                      size: 15,
                      color: m.isAgent ? c.accent : c.textBody,
                    ),
                    SizedBox(width: tokens.p8),
                    Expanded(
                      child: Text(
                        m.displayName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13, color: c.textStrong),
                      ),
                    ),
                  ],
                ),
              ),
          ],
      ],
    );
  }
}
