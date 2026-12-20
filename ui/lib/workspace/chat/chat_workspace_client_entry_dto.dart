part of 'chat_workspace_client.dart';

final class ChatEntryDto {
  const ChatEntryDto({
    required this.id,
    required this.kind,
    required this.role,
    required this.text,
    this.senderId = '',
    this.senderName = '',
    this.senderAvatarUrl,
    this.isSelf = false,
    this.isIno = false,
    this.createdAt,
    this.editedAt,
    this.deleted = false,
    this.modelId,
    this.modelLabel,
    this.roomOnly = false,
    this.replyToEntryId,
    this.threadRootEntryId,
    this.threadReplyCount = 0,
    this.embeds = const [],
    this.attachments = const [],
    this.reactions = const [],
    this.toolNames = const [],
    this.callSummary,
    this.giReceipt,
    this.errorText,
    this.failed = false,
    this.clientMessageId,
    this.optimistic = false,
  });

  factory ChatEntryDto.fromJson(Map<String, dynamic> json, {String? viewerId}) {
    final role = (jsonStrOrNull(json, 'role') ?? 'assistant').toLowerCase();
    final rawSummary = pickJson(json, 'callSummary');
    final rawGiReceipt = pickJson(json, 'giReceipt');
    final explicitKind = pickJson(json, 'kind');
    final ChatEntryKind kind;
    if (rawSummary is Map || role == 'call_summary') {
      kind = ChatEntryKind.callSummary;
    } else if (explicitKind != null) {
      kind = ChatEntryKind.parse(explicitKind);
    } else if (role == 'system') {
      kind = ChatEntryKind.system;
    } else {
      kind = ChatEntryKind.message;
    }

    final senderId =
        jsonStrOrNull(json, 'authorId') ?? jsonStr(json, 'senderId');
    final trimmedViewer = viewerId?.trim() ?? '';
    final explicitSelf = jsonBool(json, 'isSelf');
    final matchesViewer =
        role == 'user' &&
        senderId.isNotEmpty &&
        trimmedViewer.isNotEmpty &&
        senderId.toLowerCase() == trimmedViewer.toLowerCase();
    final isSelf =
        explicitSelf ||
        matchesViewer ||
        (pickJson(json, 'isSelf') == null &&
            pickJson(json, 'IsSelf') == null &&
            role == 'user' &&
            senderId.isEmpty);
    final isIno = jsonBool(json, 'isIno', fallback: role == 'assistant');
    final errorText =
        jsonStrOrNull(json, 'errorText') ?? jsonStrOrNull(json, 'error');

    return ChatEntryDto(
      id: jsonStrOrNull(json, 'entryId') ?? jsonStr(json, 'id'),
      kind: kind,
      role: role,
      text: jsonStrOrNull(json, 'text') ?? jsonStr(json, 'content'),
      senderId: senderId,
      senderName:
          jsonStrOrNull(json, 'authorName') ??
          jsonStrOrNull(json, 'senderName') ??
          (isIno ? 'Ino' : (isSelf ? 'You' : '')),
      senderAvatarUrl:
          jsonStrOrNull(json, 'authorAvatarUrl') ??
          jsonStrOrNull(json, 'senderAvatarUrl'),
      isSelf: isSelf,
      isIno: isIno,
      createdAt:
          jsonDateOrNull(json, 'at') ??
          jsonDateOrNull(json, 'createdAt') ??
          jsonDateOrNull(json, 'timestamp'),
      editedAt: jsonDateOrNull(json, 'editedAt'),
      deleted: jsonBool(json, 'deleted'),
      modelId: jsonStrOrNull(json, 'modelId') ?? jsonStrOrNull(json, 'model'),
      modelLabel: jsonStrOrNull(json, 'modelLabel'),
      roomOnly: jsonBool(json, 'roomOnly'),
      replyToEntryId: jsonStrOrNull(json, 'replyToEntryId'),
      threadRootEntryId: jsonStrOrNull(json, 'threadRootEntryId'),
      threadReplyCount: jsonInt(json, 'threadReplyCount'),
      embeds: List.unmodifiable([
        for (final e in jsonMapList(json, 'embeds')) RichEmbedDto.fromJson(e),
      ]),
      attachments: List.unmodifiable([
        for (final a in jsonMapList(json, 'attachments'))
          ChatAttachmentDto.fromJson(a),
      ]),
      reactions: List.unmodifiable([
        for (final r in jsonMapList(json, 'reactions'))
          ChatReactionDto.fromJson(r),
      ]),
      toolNames: List.unmodifiable(jsonStringList(json, 'toolNames')),
      callSummary: rawSummary is Map
          ? CallSummaryDto.fromJson(Map<String, dynamic>.from(rawSummary))
          : null,
      giReceipt: rawGiReceipt is Map
          ? GiTurnReceiptDto.fromJson(Map<String, dynamic>.from(rawGiReceipt))
          : null,
      errorText: errorText,
      failed: jsonBool(json, 'failed') || errorText != null,
      clientMessageId: jsonStrOrNull(json, 'clientMessageId'),
    );
  }

  final String id;
  final ChatEntryKind kind;
  final String role;
  final String text;
  final String senderId;
  final String senderName;
  final String? senderAvatarUrl;
  final bool isSelf;
  final bool isIno;
  final DateTime? createdAt;
  final DateTime? editedAt;
  final bool deleted;
  final String? modelId;
  final String? modelLabel;
  final bool roomOnly;
  final String? replyToEntryId;
  final String? threadRootEntryId;
  final int threadReplyCount;
  final List<RichEmbedDto> embeds;
  final List<ChatAttachmentDto> attachments;
  final List<ChatReactionDto> reactions;
  final List<String> toolNames;
  final CallSummaryDto? callSummary;
  final GiTurnReceiptDto? giReceipt;
  final String? errorText;
  final bool failed;
  final String? clientMessageId;
  final bool optimistic;
}
