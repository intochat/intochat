import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../design/patterns/patterns.dart';
import '../../wire/wire.dart';

final RegExp _stallTimeoutPattern = RegExp(
  r'timed?\s*out|timeout|took too long|stalled|stall\b|response did not arrive on time|deadline exceeded|IsAlwaysInterleave',
  caseSensitive: false,
);

/// Returns true when [error] represents a local-model stall or request
/// timeout that should render the P4.1 Stall Recovery Card.
bool isChatStallOrTimeoutError(ErrorLineNode error) {
  final combined = '${error.what} ${error.detail ?? ''}'.trim();
  if (combined.isEmpty) return false;
  return _stallTimeoutPattern.hasMatch(combined);
}

String _normalizeTranscriptText(String text) =>
    text.trim().toLowerCase().replaceAll(RegExp(r'\s+'), ' ');

String? _extractTurnKey(String id) {
  final trimmed = id.trim();
  if (trimmed.isEmpty) return null;
  final match = RegExp(
    r'^(?:turn|voice|transcript|said)[:/_-]([A-Za-z0-9_-]+)',
    caseSensitive: false,
  ).firstMatch(trimmed);
  return match?.group(1)?.toLowerCase();
}

bool _isEmptyFailedAssistantStub(MessageNode msg) {
  if (parseMessageRole(msg.role) != WireMessageRole.assistant) return false;
  final status = parseMessageStatus(msg.status);
  if (status != WireMessageStatus.failed &&
      status != WireMessageStatus.interrupted) {
    return false;
  }
  if (msg.text.trim().isNotEmpty) return false;
  if (msg.cards != null && msg.cards!.isNotEmpty) return false;
  if (msg.activities != null && msg.activities!.isNotEmpty) return false;
  if (msg.retry != null) return false;
  if (msg.error != null) return false;
  return true;
}

/// Deduplicates timeline messages by exact `msg.id` as well as duplicate
/// voice transcripts sharing `(turnId / normalizedText)` within a 2s window.
List<MessageNode> deduplicateChatTimelineMessages(
  List<MessageNode> messages, {
  Map<String, DateTime>? seenAt,
  DateTime? now,
  Duration window = const Duration(seconds: 2),
}) {
  final clock = now ?? DateTime.now();
  final timestamps = seenAt ?? <String, DateTime>{};
  final seenIds = <String, int>{};
  final seenByTurn = <String, int>{};
  final seenByText = <String, (int index, DateTime at)>{};
  final visibleMessages = <MessageNode>[];

  for (var i = 0; i < messages.length; i++) {
    final msg = messages[i];
    if (_isEmptyFailedAssistantStub(msg)) continue;

    final msgAt = msg.id.isNotEmpty
        ? timestamps.putIfAbsent(msg.id, () => clock)
        : clock;

    if (msg.id.isNotEmpty) {
      final existingIndex = seenIds[msg.id];
      if (existingIndex != null) {
        visibleMessages[existingIndex] = msg;
        continue;
      }
    }

    final normalized = _normalizeTranscriptText(msg.text);
    final role = msg.role.trim().toLowerCase();
    if (normalized.isNotEmpty) {
      final turnId = _extractTurnKey(msg.id);
      if (turnId != null) {
        final turnKey = '$role::$turnId::$normalized';
        final existingTurnIdx = seenByTurn[turnKey];
        if (existingTurnIdx != null) {
          visibleMessages[existingTurnIdx] = msg;
          if (msg.id.isNotEmpty) seenIds[msg.id] = existingTurnIdx;
          continue;
        }
        seenByTurn[turnKey] = visibleMessages.length;
      }

      final textKey = '$role::$normalized';
      final recent = seenByText[textKey];
      if (recent != null && msgAt.difference(recent.$2).abs() <= window) {
        visibleMessages[recent.$1] = msg;
        if (msg.id.isNotEmpty) seenIds[msg.id] = recent.$1;
        continue;
      }
      seenByText[textKey] = (visibleMessages.length, msgAt);
    }

    if (msg.id.isNotEmpty) {
      seenIds[msg.id] = visibleMessages.length;
    }
    visibleMessages.add(msg);
  }

  return visibleMessages;
}

Map<String, String> buildChatModelNames(List<ModelChoice>? choices) {
  if (choices == null || choices.isEmpty) return const <String, String>{};
  final names = <String, String>{};
  for (final choice in choices) {
    names[choice.id] = choice.label;
    final parsed = parseDeviceModelId(choice.id);
    if (parsed != null) {
      names.putIfAbsent(parsed.modelId, () => choice.label);
    }
  }
  return names;
}

String resolveFreeSparkModelId(List<ModelChoice>? models) {
  if (models != null) {
    for (final choice in models) {
      final id = choice.id.toLowerCase();
      final label = choice.label.toLowerCase();
      if (id.contains('spark') || label.contains('free spark')) {
        return choice.id;
      }
    }
  }
  return 'intochat/spark-free';
}

String resolveGiReceiptSkillId(MessageNode message, UiGiTurnReceipt receipt) {
  final head = receipt.activeVennHeadId?.trim();
  if (head != null && head.isNotEmpty) return head;
  final route = receipt.selectedRoute.trim();
  if (route.isNotEmpty && route != 'none') return route;
  return message.id;
}

String? stripConversationsPrefix(String? raw) {
  final trimmed = raw?.trim();
  if (trimmed == null || trimmed.isEmpty) return null;
  const prefix = 'conversations/';
  final stripped = trimmed.startsWith(prefix)
      ? trimmed.substring(prefix.length).trim()
      : trimmed;
  return stripped.isEmpty ? null : stripped;
}

/// Appends dictated or transcribed [addition] onto [existing] draft text with
/// clean single-space separation.
String? appendChatDraftText(String existing, String addition) {
  final trimmed = addition.trim();
  if (trimmed.isEmpty) return null;
  if (existing.isEmpty) return trimmed;
  if (existing.endsWith(' ') || existing.endsWith('\n')) {
    return '$existing$trimmed';
  }
  return '$existing $trimmed';
}
