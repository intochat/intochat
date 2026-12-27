import 'package:flutter/foundation.dart';

@immutable
final class ChatToolCallItem {
  const ChatToolCallItem({
    required this.callId,
    required this.toolName,
    required this.status,
    this.argumentsJson = '',
    this.outputPreview,
  });

  final String callId;
  final String toolName;
  final String status;
  final String argumentsJson;
  final String? outputPreview;

  factory ChatToolCallItem.fromJson(Map<String, dynamic> json) =>
      ChatToolCallItem(
        callId: (json['callId'] ?? '').toString(),
        toolName: (json['toolName'] ?? 'tool').toString(),
        status: (json['status'] ?? 'running').toString(),
        argumentsJson: (json['argumentsJson'] ?? '').toString(),
        outputPreview: json['outputPreview']?.toString(),
      );
}

@immutable
final class ChatMessageItem {
  const ChatMessageItem({
    required this.entryId,
    required this.role,
    required this.authorName,
    required this.text,
    this.thinkingText,
    this.toolCalls = const [],
    this.modelId,
  });

  final String entryId;
  final String role;
  final String authorName;
  final String text;
  final String? thinkingText;
  final List<ChatToolCallItem> toolCalls;
  final String? modelId;

  bool get isUser => role.toLowerCase() == 'user';

  factory ChatMessageItem.fromJson(Map<String, dynamic> json) =>
      ChatMessageItem(
        entryId: (json['entryId'] ?? '').toString(),
        role: (json['role'] ?? 'assistant').toString(),
        authorName: (json['authorName'] ?? 'Ino').toString(),
        text: (json['text'] ?? '').toString(),
        thinkingText: json['thinkingText']?.toString(),
        modelId: json['modelId']?.toString(),
        toolCalls: [
          if (json['toolCalls'] is List)
            for (final t in json['toolCalls'] as List<Object?>)
              if (t is Map)
                ChatToolCallItem.fromJson(Map<String, dynamic>.from(t)),
        ],
      );
}

@immutable
final class ChatThreadSummary {
  const ChatThreadSummary({
    required this.id,
    required this.title,
    this.lastPreview,
    this.pinned = false,
    this.archived = false,
  });

  final String id;
  final String title;
  final String? lastPreview;
  final bool pinned;
  final bool archived;

  factory ChatThreadSummary.fromJson(Map<String, dynamic> json) =>
      ChatThreadSummary(
        id: (json['id'] ?? json['threadId'] ?? 'main').toString(),
        title: (json['title'] ?? 'New chat').toString(),
        lastPreview: json['lastPreview']?.toString(),
        pinned: json['pinned'] == true,
        archived: json['archived'] == true,
      );
}

@immutable
final class ChatThreadPage {
  const ChatThreadPage({
    required this.threadId,
    required this.title,
    required this.messages,
    this.revision = 0,
    this.activeRunId,
    this.activeStreamBuffer,
    this.activeThinkingBuffer,
    this.activeToolCalls = const [],
  });

  final String threadId;
  final String title;
  final List<ChatMessageItem> messages;
  final int revision;
  final String? activeRunId;
  final String? activeStreamBuffer;
  final String? activeThinkingBuffer;
  final List<ChatToolCallItem> activeToolCalls;

  factory ChatThreadPage.fromJson(Map<String, dynamic> json) => ChatThreadPage(
    threadId: (json['threadId'] ?? 'main').toString(),
    title: (json['title'] ?? 'Chat').toString(),
    revision: json['revision'] is num ? (json['revision'] as num).toInt() : 0,
    activeRunId: json['activeRunId']?.toString(),
    activeStreamBuffer: json['activeStreamBuffer']?.toString(),
    activeThinkingBuffer: json['activeThinkingBuffer']?.toString(),
    messages: [
      if (json['messages'] is List)
        for (final m in json['messages'] as List<Object?>)
          if (m is Map) ChatMessageItem.fromJson(Map<String, dynamic>.from(m)),
    ],
    activeToolCalls: [
      if (json['activeToolCalls'] is List)
        for (final t in json['activeToolCalls'] as List<Object?>)
          if (t is Map) ChatToolCallItem.fromJson(Map<String, dynamic>.from(t)),
    ],
  );
}
