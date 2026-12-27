import 'dart:async';

import 'package:flutter/widgets.dart';

import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_lottie.dart';
import '../../core/kit/ic_status.dart';
import '../../core/kit/ic_text_box.dart';
import 'cards/prompt_dock.dart';
import 'chat_message_bubble.dart';
import 'chat_provider_router_popover.dart';
import 'chat_sidebar.dart';
import 'chat_view_model.dart';

final class ChatWorkspaceScreen extends StatefulWidget {
  const ChatWorkspaceScreen({
    super.key,
    required this.viewModel,
    required this.onOpenSettings,
    required this.onOpenApp,
    required this.onToggleTheme,
    this.onToggleCompanion,
    this.onOpenConsole,
    this.userName = 'Owner',
  });

  final ChatViewModel viewModel;
  final ValueChanged<String?> onOpenSettings;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onToggleTheme;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onOpenConsole;
  final String userName;

  @override
  State<ChatWorkspaceScreen> createState() => _ChatWorkspaceScreenState();
}

final class _ChatWorkspaceScreenState extends State<ChatWorkspaceScreen> {
  final TextEditingController _composer = TextEditingController();
  bool _routingMenuOpen = false;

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
              onToggleCompanion: widget.onToggleCompanion,
              onOpenConsole: widget.onOpenConsole,
            ),
            Expanded(
              child: ColoredBox(
                color: t.colors.canvas,
                child: Stack(
                  children: [
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        _buildHeader(t, vm),
                        if (vm.errorMessage != null) _buildErrorBanner(t, vm),
                        Expanded(child: _buildTimeline(t, vm)),
                        _buildComposer(t, vm),
                      ],
                    ),
                    if (_routingMenuOpen)
                      Positioned(
                        right: t.space.p20,
                        bottom: 76,
                        child: ChatProviderRouterPopover(
                          router: vm.router,
                          onSelectModel: (modelId) {
                            setState(() => _routingMenuOpen = false);
                            unawaited(vm.selectModel(modelId));
                          },
                          onConfigureProviders: () {
                            setState(() => _routingMenuOpen = false);
                            widget.onOpenSettings('ai');
                          },
                          onClose: () =>
                              setState(() => _routingMenuOpen = false),
                        ),
                      ),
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
    height: 52,
    padding: EdgeInsets.symmetric(horizontal: t.space.p20),
    decoration: BoxDecoration(
      border: Border(bottom: BorderSide(color: t.colors.border)),
    ),
    child: Row(
      spacing: t.space.p10,
      children: [
        Expanded(
          child: Text(
            vm.page?.title ?? 'Ino',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.h3,
          ),
        ),
        const IcBadge(
          label: 'Private · Local',
          tone: IcStatusTone.done,
          icon: 'shield',
        ),
        if (widget.onOpenConsole != null)
          IcIconButton(
            icon: 'search',
            tooltip: 'Open Console (Ctrl+K)',
            size: 30,
            onPressed: widget.onOpenConsole,
          ),
        IcIconButton(
          icon: 'sliders',
          tooltip: 'Settings (Ctrl+,)',
          size: 30,
          onPressed: () => widget.onOpenSettings(null),
        ),
      ],
    ),
  );

  Widget _buildErrorBanner(IcThemeData t, ChatViewModel vm) => Container(
    padding: EdgeInsets.symmetric(
      horizontal: t.space.p20,
      vertical: t.space.p8,
    ),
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
              const IcLottie(
                asset: 'assets/lottie/mascots/ino/ino_idle.json',
                width: 72,
                height: 72,
                semanticsLabel: 'Ino idle',
              ),
              Text('What do you need?', style: t.type.display),
              Text(
                'Automatic smart routing is active across local & cloud models.',
                textAlign: TextAlign.center,
                style: t.type.bodyMuted,
              ),
            ],
          ),
        ),
      );
    }
    return ListView(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p24,
        vertical: t.space.p20,
      ),
      children: [
        Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 720),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p16,
              children: [
                for (final msg in vm.messages)
                  ChatMessageBubble(message: msg, onOpenApp: widget.onOpenApp),
                if (vm.isStreaming)
                  ChatStreamingTurnView(
                    thinking: vm.streamThinking,
                    tools: vm.streamTools,
                    text: vm.streamText,
                    progress: vm.activeProgress,
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildComposer(IcThemeData t, ChatViewModel vm) => Padding(
    padding: EdgeInsets.fromLTRB(
      t.space.p20,
      t.space.p8,
      t.space.p20,
      t.space.p16,
    ),
    child: Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.end,
          spacing: t.space.p8,
          children: [
            if (vm.pendingApprovalCard case final pending?)
              IcPromptDock(
                title: pending.title,
                summary: 'Needs your approval · Press 1–2 or Esc',
                options: const [
                  DockPromptOption(
                    id: 'approve',
                    label: 'Allow once',
                    isPrimary: true,
                  ),
                  DockPromptOption(id: 'deny', label: 'Deny'),
                ],
                onSelect: (opt) => unawaited(
                  vm.answerApproval(pending.cardId, opt.id == 'approve'),
                ),
                onChatAboutThis: () =>
                    unawaited(vm.answerApproval(pending.cardId, false)),
              ),
            Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: t.space.p8,
              ),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(18),
                border: Border.all(color: t.colors.borderStrong),
              ),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.end,
                spacing: t.space.p8,
                children: [
                  Expanded(
                    child: IcTextBox(
                      semanticsId: 'chat/textbox:prompt',
                      controller: _composer,
                      placeholder: 'Ask anything…',
                      onSubmitted: (_) => _submit(),
                    ),
                  ),
                  IcButton(
                    semanticsId: 'chat/btn:auto-routing',
                    label: vm.selectedModelId.toLowerCase() == 'auto'
                        ? 'Auto · IntoChat'
                        : vm.selectedModelId,
                    icon: 'sparkles',
                    tone: IcButtonTone.ghost,
                    size: IcControlSize.sm,
                    onPressed: () =>
                        setState(() => _routingMenuOpen = !_routingMenuOpen),
                  ),
                  if (vm.isStreaming)
                    IcButton(
                      semanticsId: 'chat/btn:stop',
                      label: 'Stop',
                      icon: 'square',
                      tone: IcButtonTone.danger,
                      size: IcControlSize.sm,
                      onPressed: () => unawaited(vm.stopTurn()),
                    )
                  else
                    IcButton(
                      semanticsId: 'chat/btn:send',
                      label: 'Send',
                      icon: 'send',
                      tone: IcButtonTone.primary,
                      size: IcControlSize.sm,
                      onPressed: _submit,
                    ),
                ],
              ),
            ),
          ],
        ),
      ),
    ),
  );
}
