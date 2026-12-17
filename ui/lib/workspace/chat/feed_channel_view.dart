import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'skill_bundle_card.dart';
import 'spaces_client.dart';
import 'spaces_controller.dart';

/// Renders `feed` channels backed by `IPosts`: rich post cards, emoji
/// reactions, inline comments, embedded `.intochatskill` cards, and composer.
class FeedChannelView extends StatefulWidget {
  const FeedChannelView({
    super.key,
    required this.controller,
    this.onToggleRightDrawer,
  });

  final SpacesController controller;
  final VoidCallback? onToggleRightDrawer;

  @override
  State<FeedChannelView> createState() => _FeedChannelViewState();
}

class _FeedChannelViewState extends State<FeedChannelView> {
  final _titleCtrl = TextEditingController();
  final _bodyCtrl = TextEditingController();
  final _commentCtrl = TextEditingController();
  String? _commentingPostId;

  @override
  void dispose() {
    _titleCtrl.dispose();
    _bodyCtrl.dispose();
    _commentCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitPost() async {
    final text = _bodyCtrl.text.trim();
    if (text.isEmpty) return;
    final title = _titleCtrl.text.trim();
    _bodyCtrl.clear();
    _titleCtrl.clear();
    await widget.controller.publishFeedPost(
      text,
      title: title.isEmpty ? null : title,
    );
  }

  Future<void> _submitComment(String postId) async {
    final text = _commentCtrl.text.trim();
    if (text.isEmpty) return;
    _commentCtrl.clear();
    setState(() => _commentingPostId = null);
    await widget.controller.commentFeedPost(postId, text);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final channel = widget.controller.activeChannel;
    final posts = widget.controller.feedPosts;

    return ColoredBox(
      key: const ValueKey('space-feed-channel-view'),
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildHeader(c, tokens, channel),
          Expanded(
            child: ListView(
              padding: EdgeInsets.all(tokens.p16),
              children: [
                _buildComposerCard(c, tokens),
                SizedBox(height: tokens.p16),
                if (posts.isEmpty && !widget.controller.loadingFeed)
                  Padding(
                    padding: EdgeInsets.symmetric(vertical: tokens.p24),
                    child: Center(
                      child: Text(
                        'No announcements yet. Share an update or app card above.',
                        style: UiType.textStyle(13, color: c.textMuted),
                      ),
                    ),
                  ),
                for (final post in posts.reversed)
                  _buildPostCard(c, tokens, post),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildHeader(UiColors c, UiTokens tokens, SpaceChannelDto? channel) =>
      Container(
        height: 52,
        padding: EdgeInsets.symmetric(horizontal: tokens.p16),
        decoration: BoxDecoration(
          color: c.surfacePage,
          border: Border(bottom: BorderSide(color: c.borderHairline)),
        ),
        child: Row(
          children: [
            Icon(LucideIcons.megaphone, size: 16, color: c.accent),
            SizedBox(width: tokens.p8),
            Text(
              channel?.name ?? 'announcements',
              style: UiType.textStyle(
                15,
                weight: FontWeight.w700,
                color: c.textStrong,
              ),
            ),
            if (channel?.topic != null && channel!.topic!.isNotEmpty) ...[
              SizedBox(width: tokens.p12),
              Expanded(
                child: Text(
                  channel.topic!,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12.5, color: c.textMuted),
                ),
              ),
            ] else
              const Spacer(),
            if (widget.onToggleRightDrawer != null)
              UiMixIconButton(
                key: const ValueKey('feed-toggle-drawer-btn'),
                icon: LucideIcons.panelRight,
                tooltip: 'Toggle details drawer',
                size: 28,
                iconSize: 15,
                onPressed: widget.onToggleRightDrawer,
              ),
          ],
        ),
      );

  Widget _buildComposerCard(UiColors c, UiTokens tokens) => Container(
    padding: EdgeInsets.all(tokens.p14),
    decoration: BoxDecoration(
      color: c.surfaceCard,
      borderRadius: BorderRadius.circular(tokens.card),
      border: Border.all(color: c.borderHairline),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        UiMixField(
          key: const ValueKey('feed-composer-title'),
          label: '',
          controller: _titleCtrl,
          placeholder: 'Headline (optional)',
        ),
        SizedBox(height: tokens.p8),
        UiMixField(
          key: const ValueKey('feed-composer-body'),
          label: '',
          controller: _bodyCtrl,
          placeholder: 'Publish a release note, RFC, or team update…',
        ),
        SizedBox(height: tokens.p10),
        Align(
          alignment: Alignment.centerRight,
          child: UiMixButton.preset(
            key: const ValueKey('feed-composer-publish-btn'),
            label: 'Publish Post',
            style: UiMixButtonStyle.primary,
            onPressed: _submitPost,
          ),
        ),
      ],
    ),
  );

  Widget _buildPostCard(UiColors c, UiTokens tokens, SpaceFeedPostDto post) {
    final isCommenting = _commentingPostId == post.id;
    return Container(
      key: ValueKey('feed-post-card:${post.id}'),
      margin: EdgeInsets.only(bottom: tokens.p12),
      padding: EdgeInsets.all(tokens.p16),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.circleUser, size: 16, color: c.accent),
              SizedBox(width: tokens.p6),
              Expanded(
                child: Text(
                  post.author,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              Text(
                '#${post.sequence}',
                style: UiType.tabularStyle(11.5, color: c.textSubtle),
              ),
            ],
          ),
          if (post.title != null && post.title!.isNotEmpty) ...[
            SizedBox(height: tokens.p8),
            Text(
              post.title!,
              style: UiType.displayStyle(
                16.5,
                weight: FontWeight.w700,
                color: c.textStrong,
              ),
            ),
          ],
          SizedBox(height: tokens.p6),
          Text(post.text, style: UiType.textStyle(14, color: c.textBody)),
          for (final embed in post.embeds)
            SkillBundleCard(
              embed: embed,
              installed: widget.controller.isSkillInstalled(
                embed.targetId ?? embed.title,
              ),
              onInstall: (e) =>
                  widget.controller.markSkillInstalled(e.targetId ?? e.title),
            ),
          SizedBox(height: tokens.p12),
          Wrap(
            spacing: tokens.p6,
            runSpacing: tokens.p6,
            children: [
              for (final r in post.reactions)
                _chip(
                  c,
                  tokens,
                  '${r.emoji} ${r.accounts.length}',
                  active: true,
                  onTap: () =>
                      widget.controller.reactFeedPost(post.id, r.emoji),
                ),
              for (final quick in const ['👍', '🚀', '🧠'])
                _chip(
                  c,
                  tokens,
                  quick,
                  key: ValueKey('feed-react:${post.id}:$quick'),
                  onTap: () => widget.controller.reactFeedPost(post.id, quick),
                ),
              _chip(
                c,
                tokens,
                'Comments (${post.comments.length})',
                key: ValueKey('feed-comment-toggle:${post.id}'),
                onTap: () => setState(
                  () => _commentingPostId = isCommenting ? null : post.id,
                ),
              ),
            ],
          ),
          for (final cm in post.comments)
            Padding(
              padding: EdgeInsets.only(top: tokens.p6),
              child: Text(
                '${cm.author}: ${cm.text}',
                style: UiType.textStyle(12.5, color: c.textBody),
              ),
            ),
          if (isCommenting) ...[
            SizedBox(height: tokens.p10),
            Row(
              children: [
                Expanded(
                  child: UiMixField(
                    key: ValueKey('feed-comment-input:${post.id}'),
                    label: '',
                    controller: _commentCtrl,
                    placeholder: 'Write a comment…',
                  ),
                ),
                SizedBox(width: tokens.p8),
                UiMixButton.preset(
                  key: ValueKey('feed-comment-submit:${post.id}'),
                  label: 'Reply',
                  style: UiMixButtonStyle.primary,
                  onPressed: () => _submitComment(post.id),
                ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  Widget _chip(
    UiColors c,
    UiTokens tokens,
    String text, {
    Key? key,
    bool active = false,
    required VoidCallback onTap,
  }) => InkWell(
    key: key,
    onTap: onTap,
    borderRadius: BorderRadius.circular(tokens.pill),
    child: Container(
      padding: EdgeInsets.symmetric(horizontal: tokens.p8, vertical: tokens.p4),
      decoration: BoxDecoration(
        color: active ? c.accentTint : c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.pill),
        border: Border.all(color: active ? c.accentBorder : c.borderHairline),
      ),
      child: Text(
        text,
        style: UiType.tabularStyle(
          12,
          weight: FontWeight.w600,
          color: active ? c.accent : c.textMuted,
        ),
      ),
    ),
  );
}
