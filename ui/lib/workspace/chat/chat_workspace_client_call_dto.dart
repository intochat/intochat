part of 'chat_workspace_client.dart';

final class ChatPresenceMemberDto {
  const ChatPresenceMemberDto({
    required this.account,
    required this.displayName,
    this.isOnline = false,
    this.isTyping = false,
    this.isAgent = false,
    this.isSelf = false,
    this.lastSeenAt,
  });

  factory ChatPresenceMemberDto.fromJson(Map<String, dynamic> json) {
    final account = jsonStr(json, 'account');
    return ChatPresenceMemberDto(
      account: account,
      displayName: jsonStrOrNull(json, 'displayName') ?? account,
      isOnline: jsonBool(json, 'isOnline') || jsonBool(json, 'online'),
      isTyping: jsonBool(json, 'isTyping'),
      isAgent: jsonBool(json, 'isAgent'),
      isSelf: jsonBool(json, 'isSelf'),
      lastSeenAt: jsonDateOrNull(json, 'lastSeenAt'),
    );
  }

  final String account;
  final String displayName;
  final bool isOnline;
  final bool isTyping;
  final bool isAgent;
  final bool isSelf;
  final DateTime? lastSeenAt;
}

final class CallTranscriptLineDto {
  const CallTranscriptLineDto({
    required this.speaker,
    required this.text,
    this.timestamp,
    this.speakerId,
  });

  factory CallTranscriptLineDto.fromJson(Map<String, dynamic> json) =>
      CallTranscriptLineDto(
        speaker:
            jsonStrOrNull(json, 'speaker') ??
            jsonStrOrNull(json, 'name') ??
            'Speaker',
        text: jsonStr(json, 'text'),
        timestamp:
            jsonStrOrNull(json, 'at') ??
            jsonStrOrNull(json, 'timestamp') ??
            jsonStrOrNull(json, 'time'),
        speakerId: jsonStrOrNull(json, 'speakerId'),
      );

  final String speaker;
  final String text;
  final String? timestamp;
  final String? speakerId;
}

final class CallSummaryDto {
  const CallSummaryDto({
    required this.callId,
    this.mode = 'audio',
    this.durationSeconds = 0,
    this.participantCount = 2,
    this.participants = const [],
    this.toolsUsed = const [],
    this.transcript = const [],
    this.startedAt,
    this.endedAt,
    this.summaryText,
    this.canCallAgain = true,
  });

  factory CallSummaryDto.fromJson(Map<String, dynamic> json) {
    final rawMode = (jsonStrOrNull(json, 'mode') ?? 'audio').toLowerCase();
    final participants = jsonStringList(json, 'participants');
    return CallSummaryDto(
      callId:
          jsonStrOrNull(json, 'roomId') ??
          jsonStrOrNull(json, 'callId') ??
          jsonStr(json, 'id'),
      mode: rawMode == 'video' ? 'video' : 'audio',
      durationSeconds: jsonInt(
        json,
        'durationSeconds',
        fallback: jsonInt(json, 'durationSec'),
      ),
      participantCount: pickJson(json, 'participantCount') != null
          ? jsonInt(json, 'participantCount')
          : (participants.isNotEmpty ? participants.length : 2),
      participants: List.unmodifiable(participants),
      toolsUsed: List.unmodifiable(jsonStringList(json, 'toolsUsed')),
      transcript: List.unmodifiable([
        for (final line in jsonMapList(json, 'transcript'))
          CallTranscriptLineDto.fromJson(line),
      ]),
      startedAt: jsonDateOrNull(json, 'startedAt'),
      endedAt: jsonDateOrNull(json, 'endedAt'),
      summaryText:
          jsonStrOrNull(json, 'summaryText') ?? jsonStrOrNull(json, 'summary'),
      canCallAgain: jsonBool(json, 'canCallAgain', fallback: true),
    );
  }

  final String callId;
  final String mode;
  final int durationSeconds;
  final int participantCount;
  final List<String> participants;
  final List<String> toolsUsed;
  final List<CallTranscriptLineDto> transcript;
  final DateTime? startedAt;
  final DateTime? endedAt;
  final String? summaryText;
  final bool canCallAgain;

  String get roomId => callId;
  bool get isVideo => mode == 'video';

  String get formattedDuration {
    if (durationSeconds <= 0) return '0s';
    final hours = durationSeconds ~/ 3600;
    final minutes = (durationSeconds % 3600) ~/ 60;
    final seconds = durationSeconds % 60;
    if (hours > 0) {
      return '${hours}h ${minutes.toString().padLeft(2, '0')}m';
    }
    if (minutes > 0) {
      return '${minutes}m ${seconds.toString().padLeft(2, '0')}s';
    }
    return '${seconds}s';
  }
}

final class ChatReactionDto {
  const ChatReactionDto({required this.emoji, this.accounts = const []});

  factory ChatReactionDto.fromJson(Map<String, dynamic> json) =>
      ChatReactionDto(
        emoji: jsonStr(json, 'emoji'),
        accounts: List.unmodifiable(jsonStringList(json, 'accounts')),
      );

  final String emoji;
  final List<String> accounts;
}
