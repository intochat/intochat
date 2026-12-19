part of 'personal_profile_sheet.dart';

extension _PersonalProfileSheetPostsTab on _PersonalProfileSheetState {
  Widget _buildPostsTab(BuildContext context, UiColors c, UiTokens t) {
    final allPosts = [..._ownPosts, ..._friendPosts]
      ..sort((a, b) {
        final aTime = a.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        final bTime = b.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        return bTime.compareTo(aTime);
      });

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(t.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Share an update to your Brain Feed',
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 8),
                _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-post-title-input'),
                  label: 'Title (optional)',
                  controller: _postTitleCtrl,
                  hint: 'Headline…',
                ),
                const SizedBox(height: 8),
                _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-post-text-input'),
                  label: 'Post',
                  controller: _postTextCtrl,
                  hint: 'Write a note, thought, or update for your friends…',
                  maxLines: 3,
                  onChanged: (_) => _updateState(() {}),
                ),
                const SizedBox(height: 10),
                Wrap(
                  spacing: 6,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                      'Audience:',
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                    for (final vis in SocialPostVisibility.values)
                      ChoiceChip(
                        label: Text(
                          vis.label,
                          style: UiType.textStyle(
                            11.5,
                            weight: _draftVisibility == vis
                                ? FontWeight.w600
                                : FontWeight.w400,
                            color: _draftVisibility == vis
                                ? c.accent
                                : c.textMuted,
                          ),
                        ),
                        selected: _draftVisibility == vis,
                        onSelected: (_) =>
                            _updateState(() => _draftVisibility = vis),
                      ),
                    FilledButton.icon(
                      key: const ValueKey('personal-profile-publish-post-btn'),
                      onPressed:
                          _publishingPost ||
                              _postTextCtrl.text.trim().isEmpty ||
                              widget.profileClient == null
                          ? null
                          : _publishPost,
                      icon: Icon(LucideIcons.send, size: 13, color: c.onAccent),
                      label: Text(
                        _publishingPost ? 'Publishing…' : 'Publish',
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.onAccent,
                        ),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),
          if (allPosts.isEmpty)
            Container(
              padding: const EdgeInsets.all(24),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                children: [
                  Icon(LucideIcons.newspaper, size: 28, color: c.textMuted),
                  const SizedBox(height: 8),
                  Text(
                    'No posts yet',
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Posts you publish live in your own brain (`social.posts`) and are shared directly with the friends your audience admits.',
                    textAlign: TextAlign.center,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            )
          else
            for (final post in allPosts) _buildPostCard(c, t, post),
        ],
      ),
    );
  }

  Widget _buildPostCard(UiColors c, UiTokens t, SocialPostDto post) {
    final commentCtrl = _commentCtrls.putIfAbsent(
      post.id,
      TextEditingController.new,
    );
    final isOwn =
        post.authorBrainId == null ||
        post.authorBrainId == widget.session?.brainId;
    final authorLabel = isOwn
        ? (_profile.displayName.isNotEmpty ? _profile.displayName : post.author)
        : (post.authorDisplayName?.isNotEmpty == true
              ? post.authorDisplayName!
              : post.author);

    return Container(
      key: ValueKey('social-post:${post.id}'),
      margin: const EdgeInsets.only(bottom: 12),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(t.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              UiAvatar(
                name: authorLabel,
                imageUrl: isOwn && _profile.avatarUrl.isNotEmpty
                    ? _profile.avatarUrl
                    : null,
                size: 28,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  authorLabel,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  borderRadius: BorderRadius.circular(99),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  post.visibility.label,
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ),
            ],
          ),
          if (post.title != null && post.title!.isNotEmpty) ...[
            const SizedBox(height: 8),
            Text(
              post.title!,
              style: UiType.textStyle(
                14,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ],
          const SizedBox(height: 6),
          SelectableText(
            post.text,
            style: UiType.textStyle(13.5, color: c.textBody, height: 1.4),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              for (final emoji in const ['👍', '❤️', '🔥']) ...[
                InkWell(
                  onTap: () => unawaited(_toggleReaction(post, emoji)),
                  borderRadius: BorderRadius.circular(99),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(99),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Text(
                      '$emoji ${post.reactions.where((r) => r.kind == emoji).length}',
                      style: UiType.textStyle(11.5, color: c.textBody),
                    ),
                  ),
                ),
                const SizedBox(width: 6),
              ],
              const Spacer(),
              Text(
                '${post.comments.length} comment(s)',
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
          if (post.comments.isNotEmpty) ...[
            const SizedBox(height: 8),
            for (final comment in post.comments)
              Padding(
                padding: const EdgeInsets.only(top: 4),
                child: Text(
                  '${comment.author}: ${comment.text}',
                  style: UiType.textStyle(12, color: c.textBody),
                ),
              ),
          ],
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: TextField(
                  controller: commentCtrl,
                  style: UiType.textStyle(12.5, color: c.textStrong),
                  onSubmitted: (_) => unawaited(_submitComment(post)),
                  decoration: InputDecoration(
                    isDense: true,
                    hintText: 'Add a comment…',
                    hintStyle: UiType.textStyle(12.5, color: c.textSubtle),
                    contentPadding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 7,
                    ),
                    filled: true,
                    fillColor: c.surfaceCard,
                    border: OutlineInputBorder(
                      borderRadius: BorderRadius.circular(t.sm),
                      borderSide: BorderSide(color: c.borderHairline),
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 6),
              IconButton(
                tooltip: 'Comment',
                onPressed: () => unawaited(_submitComment(post)),
                icon: Icon(LucideIcons.send, size: 14, color: c.accent),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
