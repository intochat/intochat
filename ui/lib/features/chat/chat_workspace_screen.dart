import 'dart:async';

import 'package:flutter/widgets.dart';

import '../../core/design/ic_glyph.dart';
import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_content.dart';
import '../../core/kit/ic_status.dart';
import '../../core/kit/ic_text_box.dart';
import 'chat_models.dart';
import 'chat_sidebar.dart';
import 'chat_telemetry_cards.dart';
import 'chat_view_model.dart';

final class ChatWorkspaceScreen extends StatefulWidget {
  const ChatWorkspaceScreen({
    super.key,
    required this.viewModel,
    required this.onOpenSettings,
    required this.onOpenApp,
    required this.onToggleTheme,
    this.userName = 'Owner',
  });

  final ChatViewModel viewModel;
  final ValueChanged<String?> onOpenSettings;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onToggleTheme;
  final String userName;

  @override
  State<ChatWorkspaceScreen> createState() => _ChatWorkspaceScreenState();
}

final class _ChatWorkspaceScreenState extends State<ChatWorkspaceScreen> {
  final TextEditingController _composer = TextEditingController();

  @override
  void initState() {
    super.initState();
    unawaited(widget.viewModel.loadHistory.execute());
  }

  @override
  void dispose() {
    _composer.dispose();
    super.dispose();
  }

  void _submit() {
    final text = _composer.text.trim();
    if (text.isEmpty) return;
    _composer.clear();
    unawaited(widget.viewModel.sendMessage.execute(text));
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ListenableBuilder(
      listenable: Listenable.merge([
        widget.viewModel,
        widget.viewModel.loadHistory,
        widget.viewModel.sendMessage,
      ]),
      builder: (ctx, _) {
        final vm = widget.viewModel;
        return Row(
          children: [
            ChatSidebar(
              threads: vm.threads,
              activeThreadId: vm.activeThreadId,
              userName: widget.userName,
              onSelectThread: (id) => unawaited(vm.selectThread(id)),
              onNewChat: () => unawaited(vm.createNewChat.execute()),
              onOpenApp: widget.onOpenApp,
              onOpenSettings: widget.onOpenSettings,
              onToggleTheme: widget.onToggleTheme,
            ),
            Expanded(
              child: ColoredBox(
                color: t.colors.canvas,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _buildHeader(t, vm),
                    if (vm.errorMessage != null) _buildErrorBanner(t, vm),
                    Expanded(child: _buildTimeline(t, vm)),
                    _buildComposer(t, vm),
                  ],
                ),
              ),
            ),
          ],
        );
      },
    );
  }

  Widget _buildHeader(IcThemeData t, ChatViewModel vm) => Container(
    height: 48,
    padding: EdgeInsets.symmetric(horizontal: t.space.p20),
    decoration: BoxDecoration(
      border: Border(bottom: BorderSide(color: t.colors.border)),
    ),
    child: Row(
      children: [
        Expanded(
          child: Text(
            vm.page?.title ?? 'Ino',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.h3,
          ),
        ),
        IcButton(
          semanticsId: 'chat/btn:auto-routing',
          label: 'Auto Routing',
          icon: 'sparkles',
          tone: IcButtonTone.soft,
          size: IcControlSize.sm,
          onPressed: () => widget.onOpenSettings('ai'),
        ),
      ],
    ),
  );

  Widget _buildErrorBanner(IcThemeData t, ChatViewModel vm) => Container(
    padding: EdgeInsets.symmetric(horizontal: t.space.p20, vertical: t.space.p8),
    decoration: BoxDecoration(
      color: t.colors.faultSoft,
      border: Border(bottom: BorderSide(color: t.colors.fault)),
    ),
    child: Row(
      spacing: t.space.p10,
      children: [
        const IcStatusPill(label: 'Error', tone: IcStatusTone.fault),
        Expanded(
          child: Text(
            vm.errorMessage ?? '',
            maxLines: 2,
            overflow: TextOverflow.ellipsis,
            style: t.type.caption.copyWith(color: t.colors.ink),
          ),
        ),
        IcButton(
          label: 'Dismiss',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: vm.clearError,
        ),
      ],
    ),
  );

  Widget _buildTimeline(IcThemeData t, ChatViewModel vm) {
    if (vm.loadHistory.hasError && vm.messages.isEmpty) {
      return IcEmptyState(
        title: 'Reconnecting to IntoChat',
        body: 'Your local brain is still starting up.',
        actions: [
          IcButton(
            label: 'Try again',
            tone: IcButtonTone.primary,
            onPressed: () => unawaited(vm.loadHistory.execute()),
          ),
        ],
      );
    }
    if (vm.messages.isEmpty && !vm.isStreaming) {
      return Center(
        child: Padding(
          padding: EdgeInsets.all(t.space.p24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p14,
            children: [
              const IcGlyph(kind: IcGlyphKind.inoCompanion, size: 48),
              Text('How can I help?', style: t.type.display),
              Text(
                'Smart model routing is active. Ask anything or open any OS tool.',
                textAlign: TextAlign.center,
                style: t.type.bodyMuted,
              ),
            ],
          ),
        ),
      );
    }
    return ListView(
      padding: EdgeInsets.symmetric(horizontal: t.space.p24, vertical: t.space.p20),
      children: [
        Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 740),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p16,
              children: [
                for (final msg in vm.messages) _MessageBubble(message: msg),
                if (vm.isStreaming)
                  _StreamingTurnView(
                    thinking: vm.streamThinking,
                    tools: vm.streamTools,
                    text: vm.streamText,
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildComposer(IcThemeData t, ChatViewModel vm) => Container(
    padding: EdgeInsets.fromLTRB(t.space.p20, t.space.p10, t.space.p20, t.space.p16),
    decoration: BoxDecoration(
      border: Border(top: BorderSide(color: t.colors.border)),
    ),
    child: Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 740),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          spacing: t.space.p10,
          children: [
            Expanded(
              child: IcTextBox(
                semanticsId: 'chat/textbox:prompt',
                controller: _composer,
                placeholder: 'Message Ino…',
                onSubmitted: (_) => _submit(),
              ),
            ),
            if (vm.isStreaming)
              IcButton(
                semanticsId: 'chat/btn:stop',
                label: 'Stop',
                icon: 'square',
                tone: IcButtonTone.danger,
                onPressed: () => unawaited(vm.stopTurn()),
              )
            else
              IcButton(
                semanticsId: 'chat/btn:send',
                label: 'Send',
                icon: 'send',
                tone: IcButtonTone.primary,
                onPressed: _submit,
              ),
          ],
        ),
      ),
    ),
  );
}

final class _MessageBubble extends StatelessWidget {
  const _MessageBubble({required this.message});
  final ChatMessageItem message;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (message.isUser) {
      return Align(
        alignment: Alignment.centerRight,
        child: Container(
          constraints: const BoxConstraints(maxWidth: 540),
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p14,
            vertical: t.space.p10,
          ),
          decoration: BoxDecoration(
            color: t.colors.accentSoft,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.accent.withValues(alpha: 0.25)),
          ),
          child: Text(message.text, style: t.type.body),
        ),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (message.thinkingText != null && message.thinkingText!.isNotEmpty)
          IcThinkingTraceCard(text: message.thinkingText!),
        for (final tool in message.toolCalls)
          IcToolCallCard(
            toolName: tool.toolName,
            status: tool.status,
            outputPreview: tool.outputPreview,
          ),
        if (message.text.isNotEmpty) IcMarkdown(text: message.text),
      ],
    );
  }
}

final class _StreamingTurnView extends StatelessWidget {
  const _StreamingTurnView({
    required this.thinking,
    required this.tools,
    required this.text,
  });

  final String thinking;
  final List<ChatToolCallItem> tools;
  final String text;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (thinking.isNotEmpty)
          IcThinkingTraceCard(text: thinking, isStreaming: true),
        for (final tool in tools)
          IcToolCallCard(
            toolName: tool.toolName,
            status: tool.status,
            outputPreview: tool.outputPreview,
          ),
        if (text.isNotEmpty)
          IcMarkdown(text: text)
        else
          const Align(
            alignment: Alignment.centerLeft,
            child: IcStatusPill(label: 'Ino is thinking…', tone: IcStatusTone.thinking),
          ),
      ],
    );
  }
}
