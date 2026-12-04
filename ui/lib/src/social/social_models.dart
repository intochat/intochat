import 'package:flutter/foundation.dart';

/// Unified contact kind merging human friends, built-in @ino, and specialist agents.
enum ContactKind { humanFriend, builtInAgent, specialistAgent }

@immutable
class UnifiedContact {
  const UnifiedContact({
    required this.handle,
    required this.displayName,
    required this.kind,
    this.online = false,
    this.statusLine = '',
    this.unreadCount = 0,
    this.directThreadId,
  });

  final String handle;
  final String displayName;
  final ContactKind kind;
  final bool online;
  final String statusLine;
  final int unreadCount;
  final String? directThreadId;
}

@immutable
class SocialProfile {
  const SocialProfile({
    required this.handle,
    required this.displayName,
    this.bio = '',
    this.avatarUrl = '',
    this.friendsCount = 0,
    this.postsCount = 0,
  });

  final String handle;
  final String displayName;
  final String bio;
  final String avatarUrl;
  final int friendsCount;
  final int postsCount;

  String get initials {
    final parts = displayName.trim().split(RegExp(r'\s+'));
    if (parts.isEmpty || parts.first.isEmpty) return '?';
    if (parts.length == 1) return parts.first.substring(0, 1).toUpperCase();
    return (parts.first[0] + parts.last[0]).toUpperCase();
  }
}

/// Discriminated union for a Living Post: either an X-style Note or an executable Living Mini-App.
sealed class PostPayload {
  const PostPayload();
}

@immutable
final class NotePayload extends PostPayload {
  const NotePayload({required this.markdown});
  final String markdown;
}

@immutable
final class LivingAppPayload extends PostPayload {
  const LivingAppPayload({
    required this.caption,
    required this.appId,
    required this.title,
    this.description = '',
    this.allowFork = true,
    this.forkedFrom,
  });

  final String caption;
  final String appId;
  final String title;
  final String description;
  final bool allowFork;
  final String? forkedFrom;
}

@immutable
class LivingPost {
  const LivingPost({
    required this.id,
    required this.authorHandle,
    required this.payload,
    required this.createdAt,
    this.visibility = 'Friends',
    this.reactionCount = 0,
    this.commentCount = 0,
    this.likedByMe = false,
  });

  final String id;
  final String authorHandle;
  final PostPayload payload;
  final DateTime createdAt;
  final String visibility;
  final int reactionCount;
  final int commentCount;
  final bool likedByMe;

  LivingPost copyWith({int? reactionCount, bool? likedByMe}) => LivingPost(
        id: id,
        authorHandle: authorHandle,
        payload: payload,
        createdAt: createdAt,
        visibility: visibility,
        reactionCount: reactionCount ?? this.reactionCount,
        commentCount: commentCount,
        likedByMe: likedByMe ?? this.likedByMe,
      );
}
