import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../chat/conversation_controller.dart';
import '../calls/call_api.dart';
import '../composition/brain_session_controller.dart';
import '../chat/conversation_view.dart';
import '../design/prompt_dock.dart';
import '../design/voice_huddle_strip.dart';
import 'node_context.dart';

// --- src/nodes/conversation.dart ---
Widget renderConversation(ConversationNode node, NodeContext ctx) => Semantics(
  container: true,
  explicitChildNodes: true,
  label: controlNameOf(node.automationName, node.key, node.key),
  child: ConversationView(node: node, ctx: ctx, title: node.automationName),
);

// --- src/nodes/chat_thread_view.dart ---

/// What a chat thread neuron draws: the messages (a failed reply with its
/// reason and a retry), composer, stop and retry from the neuron's view; the
/// placeholder, model, status, empty text and error from the child's props.
/// It reuses the `conversation` node's renderer. The typed text stays here
/// until it is submitted.
Widget renderChatThreadView(ChatThreadViewNode node, NodeContext ctx) {
  final props = ChatThreadProps.fromJson(ctx.childProps);
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: props.automationName ?? node.key,
    child: _ChatThreadSurface(node: node, props: props, ctx: ctx),
  );
}

class _ChatThreadSurface extends StatefulWidget {
  const _ChatThreadSurface({
    required this.node,
    required this.props,
    required this.ctx,
  });

  final ChatThreadViewNode node;
  final ChatThreadProps props;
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
    final error = props.error;
    final open = error?.open;
    final empty = props.emptyText;
    final conversation = _conversationKey;
    final callNeuron = ctx.callNeuron;

    final activeContext = props.activeContextLabel?.trim();
    final hasActiveContext = activeContext != null && activeContext.isNotEmpty;
    final dockedPrompt = _buildDockedPrompt(ctx);
    final huddleStrip = _buildHuddleStrip(ctx);
    final stage = _resolveStageProps(ctx);

    final client = BrainSessionScope.readOf(context)?.client;
    return ConversationView(
      dockedPrompt: dockedPrompt,
      huddleStrip: huddleStrip,
      callApi: ctx.enabled && client != null
          ? CallApi.fromUiClient(client)
          : null,
      stagePane: stage?.pane,
      stageTitle: stage?.title,
      stageAgentHandle: stage?.agentHandle,
      onStagePopOut: stage?.onPopOut,
      onStageClose: stage?.onClose,
      node: ConversationNode(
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
          activeContextLabel: hasActiveContext ? activeContext : null,
          onClearContext: hasActiveContext
              ? Command(
                  target: node.composer.onSubmit.target,
                  signal: 'control.clearContext',
                  args: null,
                  props: null,
                )
              : null,
        ),
        waiting: props.waiting,
        status: props.status,
        error: error == null
            ? null
            : ErrorLineNode(
                what: error.what,
                detail: error.detail,
                action: _errorAction(node, error),
              ),
        stop: props.working ? node.stop : null,
        empty: node.messages.isEmpty && empty != null
            ? EmptyStateNode(title: empty, body: null, suggestions: null)
            : null,
        automationName: props.automationName ?? node.key,
      ),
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
      // A retry is the thread's own node; a window to open is the parent's
      // decision, performed here as a client-local intent.
      onErrorAction: error != null && !error.retry && open != null
          ? () => ctx.perform(
              IntentNode(intentKind: IntentKind.openWindow, arg: open),
            )
          : null,
    );
  }
}

ButtonNode? _errorAction(ChatThreadViewNode node, ChatThreadError error) {
  final label = error.actionLabel;
  if (label == null) return null;
  if (error.retry) {
    // The thread draws its retry node only once its parent's props say the
    // error retries; until then the line offers no action.
    final retry = node.retry;
    if (retry == null) return null;
    return ButtonNode(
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
    );
  }
  final open = error.open;
  if (open == null) return null;
  return ButtonNode(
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
  );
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
