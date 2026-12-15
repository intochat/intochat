import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../calls/call_api.dart';
import '../../chat/conversation_controller.dart';
import '../../chat/conversation_view.dart';
import '../../composition/brain_session_controller.dart';
import '../../design/stage/prompt_dock.dart';
import '../../design/stage/voice_huddle_strip.dart';
import '../node_context.dart';

/// Draws the chat thread node `control.chatThread` publishes (`chatThreadView`):
/// the thread's messages, composer, stop and retry, plus the thread's props as
/// a `Conversation` node handed to the one conversation surface.
Widget renderChatThreadView(ChatThreadViewNode node, NodeContext ctx) {
  final props = ChatThreadProps.fromJson(ctx.childProps);
  final conversation = ConversationNode(
    key: node.key,
    messages: node.messages,
    composer: ComposerNode(
      key: node.composer.key,
      onSubmit: node.composer.onSubmit,
      placeholder: props.placeholder,
      enabled: props.canSend && props.isEnabled,
      activeModelLabel: props.activeModelLabel,
      activeProviderIcon: props.activeProviderIcon,
      dictation: props.dictation,
      activeContextLabel: props.activeContextLabel,
      onClearContext: props.activeContextLabel == null
          ? null
          : Command(
              target: node.composer.onSubmit.target,
              signal: 'control.clearContext',
              args: null,
              props: null,
            ),
    ),
    waiting: props.waiting,
    status: props.status,
    error: _errorLine(node, props.error),
    stop: props.working ? node.stop : null,
    empty: node.messages.isEmpty && props.emptyText != null
        ? EmptyStateNode(title: props.emptyText!, body: null, suggestions: null)
        : null,
    automationName: props.automationName ?? node.key,
  );
  return _ChatThreadSurface(
    node: node,
    props: props,
    conversation: conversation,
    ctx: ctx,
  );
}

ErrorLineNode? _errorLine(ChatThreadViewNode node, ChatThreadError? error) {
  if (error == null) return null;
  if (!error.retry) {
    final open = error.open;
    if (open == null) return null;
    final label = error.actionLabel ?? 'Open';
    return ErrorLineNode(
      what: error.what,
      detail: error.detail,
      action: ButtonNode(
        key: 'error-open',
        label: label,
        command: null,
        intent: IntentNode(intentKind: IntentKind.openWindow, arg: open),
        enabled: true,
        tone: 'neutral',
        tooltip: null,
        visible: true,
        automationName: label,
        style: '',
        icon: null,
        small: true,
        variant: ButtonVariant.secondary,
        size: ControlSize.sm,
        loading: false,
        leading: null,
        trailing: null,
      ),
    );
  }
  final retry = node.retry;
  if (retry == null) return null;
  final label = error.actionLabel ?? retry.label;
  return ErrorLineNode(
    what: error.what,
    detail: error.detail,
    action: ButtonNode(
      key: retry.key,
      label: label,
      command: retry.command,
      intent: retry.intent,
      enabled: retry.enabled,
      tone: retry.tone,
      tooltip: retry.tooltip,
      visible: retry.visible,
      automationName: label,
      style: retry.style,
      icon: retry.icon,
      small: retry.small,
      variant: retry.variant,
      size: retry.size,
      loading: retry.loading,
      leading: retry.leading,
      trailing: retry.trailing,
    ),
  );
}

class _ChatThreadSurface extends StatefulWidget {
  const _ChatThreadSurface({
    required this.node,
    required this.props,
    required this.conversation,
    required this.ctx,
  });

  final ChatThreadViewNode node;
  final ChatThreadProps props;
  final ConversationNode conversation;
  final NodeContext ctx;

  @override
  State<_ChatThreadSurface> createState() => _ChatThreadSurfaceState();
}

class _ChatThreadSurfaceState extends State<_ChatThreadSurface> {
  String? _watchedConversation;
  Stream<Map<String, dynamic>>? _deltas;

  String? get _conversationKey {
    final raw = widget.props.conversation?.trim();
    return raw == null || raw.isEmpty ? null : raw;
  }

  void _syncDeltaStream() {
    final conversation = _conversationKey;
    final watcher = widget.ctx.watchSignal;
    if (conversation == null || watcher == null) {
      _watchedConversation = null;
      _deltas = null;
      return;
    }
    if (_deltas != null && _watchedConversation == conversation) {
      return;
    }
    _watchedConversation = conversation;
    _deltas = watcher(
      ConversationRpc.contract,
      conversation,
      ConversationRpc.textDeltaSignal,
    );
  }

  @override
  void initState() {
    super.initState();
    _syncDeltaStream();
  }

  @override
  void didUpdateWidget(covariant _ChatThreadSurface oldWidget) {
    super.didUpdateWidget(oldWidget);
    _syncDeltaStream();
  }

  @override
  Widget build(BuildContext context) {
    final node = widget.node;
    final props = widget.props;
    final ctx = widget.ctx;
    final conversation = _conversationKey;
    final callNeuron = ctx.callNeuron;
    final client = BrainSessionScope.readOf(context)?.client;
    final stage = _resolveStageProps(ctx);
    return ConversationView(
      dockedPrompt: _buildDockedPrompt(ctx),
      huddleStrip: _buildHuddleStrip(ctx),
      callApi: ctx.enabled && client != null
          ? CallApi.fromUiClient(client)
          : null,
      stagePane: stage?.pane,
      stageTitle: stage?.title,
      stageAgentHandle: stage?.agentHandle,
      onStagePopOut: stage?.onPopOut,
      onStageClose: stage?.onClose,
      node: widget.conversation,
      ctx: ctx,
      models: props.models,
      activeModelId: props.activeModelId,
      selectModel: node.selectModel,
      pinModel: node.pinModel,
      readAloud: props.readAloud,
      conversationKey: conversation,
      talkConversation: props.talkConversation,
      title: props.title ?? props.automationName,
      presence: props.presence,
      avatarKind: props.avatarKind,
      deltas: _deltas,
      readConversation: conversation != null && callNeuron != null
          ? () => callNeuron(
              ConversationRpc.contract,
              conversation,
              ConversationRpc.readMethod,
              const [null],
            )
          : null,
    );
  }
}

DockedPromptComposer? _buildDockedPrompt(NodeContext ctx) {
  final raw = ctx.childProps['dockedPrompt'];
  if (raw is! Map) return null;
  final title = (raw['title'] ?? '').toString().trim();
  if (title.isEmpty) return null;
  final rawOptions = raw['options'];
  final options = <DockedPromptOption>[];
  if (rawOptions is List) {
    for (var i = 0; i < rawOptions.length; i++) {
      final item = rawOptions[i];
      if (item is Map) {
        options.add(
          DockedPromptOption(
            id: (item['id'] ?? '$i').toString(),
            label: (item['label'] ?? 'Option ${i + 1}').toString(),
            subtitle: item['subtitle']?.toString(),
            isPrimary: item['isPrimary'] == true,
          ),
        );
      }
    }
  }
  if (options.isEmpty) return null;
  final target = (raw['target'] ?? 'confirm').toString();
  final signal = (raw['signal'] ?? 'confirm.answer').toString();
  return DockedPromptComposer(
    title: title,
    subtitle: raw['subtitle']?.toString(),
    options: options,
    onSelect: (option) {
      ctx.act(target, signal, <String, dynamic>{'optionId': option.id});
    },
    onDeferToChat: () {
      ctx.act(target, 'confirm.dismiss', null);
    },
  );
}

VoiceHuddleStrip? _buildHuddleStrip(NodeContext ctx) {
  final raw = ctx.childProps['huddle'];
  if (raw is! Map) return null;
  final rawParticipants = raw['participants'];
  final participants = rawParticipants is List
      ? rawParticipants
            .map((e) => e.toString())
            .where((e) => e.isNotEmpty)
            .toList()
      : const <String>[];
  if (participants.isEmpty) return null;
  final target = (raw['target'] ?? 'huddle').toString();
  final roomId = (raw['roomId'] ?? 'default').toString();
  return VoiceHuddleStrip(
    participants: participants,
    isMuted: raw['isMuted'] == true,
    onToggleMute: () => ctx.act(target, 'huddle.toggleMute', <String, dynamic>{
      'roomId': roomId,
    }),
    onPushToAskIno: () =>
        ctx.act(target, 'huddle.askIno', <String, dynamic>{'roomId': roomId}),
    onLeave: () =>
        ctx.act(target, 'huddle.leave', <String, dynamic>{'roomId': roomId}),
  );
}

class _ResolvedStageProps {
  const _ResolvedStageProps({
    required this.pane,
    this.title,
    this.agentHandle,
    this.onPopOut,
    this.onClose,
  });

  final Widget pane;
  final String? title;
  final String? agentHandle;
  final VoidCallback? onPopOut;
  final VoidCallback? onClose;
}

_ResolvedStageProps? _resolveStageProps(NodeContext ctx) {
  final raw = ctx.childProps['stage'];
  if (raw is! Map) return null;
  final title = raw['title']?.toString();
  final agentHandle = raw['agentHandle']?.toString();
  final target = (raw['target'] ?? 'stage').toString();
  final url = raw['url']?.toString();
  final summary = raw['summary']?.toString();
  final pane = Container(
    key: const ValueKey('split-stage-server-pane'),
    padding: const EdgeInsets.all(16),
    alignment: Alignment.topLeft,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (title != null && title.isNotEmpty)
          Text(
            title,
            style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
          ),
        if (url != null && url.isNotEmpty) ...[
          const SizedBox(height: 6),
          Text(url, style: const TextStyle(fontSize: 12)),
        ],
        if (summary != null && summary.isNotEmpty) ...[
          const SizedBox(height: 8),
          Text(summary),
        ],
      ],
    ),
  );
  return _ResolvedStageProps(
    pane: pane,
    title: title,
    agentHandle: agentHandle,
    onPopOut: () => ctx.act(target, 'stage.popOut', null),
    onClose: () => ctx.act(target, 'stage.close', null),
  );
}
