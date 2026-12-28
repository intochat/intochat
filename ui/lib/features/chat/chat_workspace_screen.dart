import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_composer_bar.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_inspector_drawer.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_message_bubble.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_provider_router_popover.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_sidebar.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_view_model.dart';
import 'package:intochat_os_flutter_shell/features/chat/transfer_activity_controller.dart';

final class ChatWorkspaceScreen extends StatefulWidget {
  const ChatWorkspaceScreen({
    super.key,
    required this.viewModel,
    required this.onOpenSettings,
    required this.onOpenApp,
    required this.onToggleTheme,
    this.onToggleCompanion,
    this.onOpenConsole,
    this.windowService,
    this.transferController,
    this.userName = 'Owner',
    this.assistantName = 'Assistant',
  });

  final ChatViewModel viewModel;
  final ValueChanged<String?> onOpenSettings;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onToggleTheme;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onOpenConsole;
  final DesktopWindowService? windowService;
  final TransferActivityController? transferController;
  final String userName;
  final String assistantName;

  @override
  State<ChatWorkspaceScreen> createState() => _ChatWorkspaceScreenState();
}

final class _ChatWorkspaceScreenState extends State<ChatWorkspaceScreen> {
  final TextEditingController _composer = TextEditingController();
  late final DesktopWindowService _windows =
      widget.windowService ?? DesktopWindowService();
  bool _routingMenuOpen = false;
  bool _transferPopoverOpen = false;
  bool _voiceCallOpen = false;
  bool _inspectorOpen = false;

  @override
  void initState() {
    super.initState();
    widget.viewModel.onWindowOpenRequested = widget.onOpenApp;
    unawaited(widget.viewModel.loadHistory.execute());
  }

  Future<void> _pickAttachments() async {
    final files = await _windows.pickFiles();
    if (files.isNotEmpty) {
      widget.viewModel.addAttachments(files);
    }
  }

  Future<void> _toggleDictation() async {
    final vm = widget.viewModel;
    if (!vm.isDictating) {
      final started = await _windows.startMicCapture();
      if (started) {
        vm.setDictating(true);
      } else {
        setState(() => _voiceCallOpen = !_voiceCallOpen);
      }
      return;
    }
    vm.setDictating(false);
    final wav = await _windows.stopMicCapture();
    if (wav.isEmpty) return;
    final res = await vm.transcribeWavBase64(wav);
    if (res.text.isNotEmpty && mounted) {
      final prev = _composer.text.trim();
      _composer.text = prev.isEmpty ? res.text : '$prev ${res.text}';
    }
  }

  @override
  void dispose() {
    _composer.dispose();
    super.dispose();
  }

  void _submit() {
    final text = _composer.text.trim();
    if (text.isEmpty && widget.viewModel.pendingAttachments.isEmpty) return;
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
        widget.viewModel.createNewChat,
        if (widget.transferController != null) widget.transferController!,
      ]),
      builder: (ctx, _) {
        final vm = widget.viewModel;
        final paneRadius = BorderRadius.circular(t.radii.shellPane);
        final chatSheet = ClipRRect(
          borderRadius: paneRadius,
          child: Container(
            decoration: BoxDecoration(
              color: t.colors.canvas,
              borderRadius: paneRadius,
              border: Border.all(color: t.colors.border),
            ),
            child: Stack(
              children: [
                Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _buildHeader(t, vm),
                    if (vm.errorMessage != null) _buildErrorBanner(t, vm),
                    Expanded(child: _buildTimeline(t, vm)),
                    ChatComposerBar(
                      vm: vm,
                      controller: _composer,
                      voiceCallOpen: _voiceCallOpen,
                      hydrationBanner: _buildHydrationBanner(),
                      onToggleRoutingMenu: () =>
                          setState(() => _routingMenuOpen = !_routingMenuOpen),
                      onPickAttachments: () => unawaited(_pickAttachments()),
                      onToggleDictation: () => unawaited(_toggleDictation()),
                      onSubmit: _submit,
                      onEndVoiceCall: () =>
                          setState(() => _voiceCallOpen = false),
                    ),
                  ],
                ),
                if (_transferPopoverOpen && widget.transferController != null)
                  Positioned(
                    right: t.space.p20,
                    top: 58,
                    child: IcTransferActivityPopover(
                      transfers: widget.transferController!.transfers,
                      onPause: (id) =>
                          unawaited(widget.transferController!.pause(id)),
                      onResume: (id) =>
                          unawaited(widget.transferController!.resume(id)),
                      onCancel: (id) =>
                          unawaited(widget.transferController!.cancel(id)),
                      onOpenAiSettings: () {
                        setState(() => _transferPopoverOpen = false);
                        widget.onOpenSettings('ai');
                      },
                      onClose: () =>
                          setState(() => _transferPopoverOpen = false),
                    ),
                  ),
                if (widget.transferController?.activeToast case final toast?)
                  Positioned(
                    right: t.space.p20,
                    top: 58,
                    child: IcToast(
                      message: '${toast.title} · ${toast.body}',
                      tone: IcStatusTone.done,
                      actionLabel: 'Settings',
                      onAction: () {
                        widget.transferController!.dismissToast();
                        widget.onOpenSettings('ai');
                      },
                      onDismiss: widget.transferController!.dismissToast,
                    ),
                  ),
                if (_routingMenuOpen)
                  Positioned(
                    left: t.space.p20,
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
                      onClose: () => setState(() => _routingMenuOpen = false),
                    ),
                  ),
              ],
            ),
          ),
        );

        return LayoutBuilder(
          builder: (_, constraints) {
            if (constraints.maxWidth.isFinite && constraints.maxWidth < 600) {
              return Container(
                color: t.colors.vellum,
                padding: EdgeInsets.all(t.space.p8),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: t.space.p8,
                  children: [
                    Expanded(child: chatSheet),
                    IcMobilePillDock(
                      items: const [
                        NavItemUiModel(
                          id: 'chat',
                          label: 'Chat',
                          icon: 'messages-square',
                          selected: true,
                        ),
                        NavItemUiModel(
                          id: 'notes',
                          label: 'Notes',
                          icon: 'file-text',
                        ),
                        NavItemUiModel(
                          id: 'tasks',
                          label: 'Tasks',
                          icon: 'check-square',
                        ),
                        NavItemUiModel(
                          id: 'spaces',
                          label: 'Spaces',
                          icon: 'users',
                        ),
                        NavItemUiModel(
                          id: 'settings',
                          label: 'Settings',
                          icon: 'settings',
                        ),
                      ],
                      onSelectItem: (item) {
                        if (item.id == 'settings') {
                          widget.onOpenSettings(null);
                        } else if (item.id != 'chat') {
                          widget.onOpenApp(item.id);
                        }
                      },
                    ),
                  ],
                ),
              );
            }

            return Container(
              color: t.colors.vellum,
              padding: EdgeInsets.all(t.space.p10),
              child: Row(
                spacing: t.space.p10,
                children: [
                  ChatSidebar(
                    threads: vm.threads,
                    activeThreadId: vm.activeThreadId,
                    userName: widget.userName,
                    onSelectThread: (id) => unawaited(vm.selectThread(id)),
                    onDeleteThread: (id) => unawaited(vm.deleteThread(id)),
                    onNewChat: () => unawaited(vm.createNewChat.execute()),
                    onOpenApp: widget.onOpenApp,
                    onOpenSettings: widget.onOpenSettings,
                    onToggleTheme: widget.onToggleTheme,
                    onToggleCompanion: widget.onToggleCompanion,
                    onOpenConsole: widget.onOpenConsole,
                  ),
                  Expanded(child: chatSheet),
                  if (_inspectorOpen && constraints.maxWidth >= 980)
                    ChatInspectorDrawer(
                      messages: vm.messages,
                      streamTools: vm.streamTools,
                      streamThinking: vm.streamThinking,
                      onOpenApp: widget.onOpenApp,
                      onClose: () => setState(() => _inspectorOpen = false),
                    ),
                ],
              ),
            );
          },
        );
      },
    );
  }

  Widget _buildHeader(IcThemeData t, ChatViewModel vm) {
    final rawTitle = vm.page?.title.trim() ?? '';
    final headerTitle =
        vm.messages.isEmpty || rawTitle.isEmpty || rawTitle == 'New chat'
        ? 'IntoChat'
        : rawTitle;
    return LayoutBuilder(
      builder: (_, constraints) {
        final compact =
            constraints.maxWidth.isFinite && constraints.maxWidth < 460;
        return Container(
          height: 52,
          padding: EdgeInsets.symmetric(
            horizontal: compact ? t.space.p12 : t.space.p20,
          ),
          decoration: BoxDecoration(
            border: Border(bottom: BorderSide(color: t.colors.border)),
          ),
          child: Row(
            spacing: compact ? t.space.p6 : t.space.p10,
            children: [
              Expanded(
                child: Text(
                  headerTitle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.h3,
                ),
              ),
              if (widget.transferController != null &&
                  widget.transferController!.transfers.isNotEmpty)
                IcTransferActivityPill(
                  transfers: widget.transferController!.transfers,
                  onTap: () => setState(
                    () => _transferPopoverOpen = !_transferPopoverOpen,
                  ),
                ),
              IcButton(
                semanticsId: 'chat/btn:trace-inspector',
                label: 'Trace',
                icon: 'terminal',
                tone: _inspectorOpen
                    ? IcButtonTone.primary
                    : IcButtonTone.ghost,
                size: IcControlSize.sm,
                onPressed: () =>
                    setState(() => _inspectorOpen = !_inspectorOpen),
              ),
              IcButton(
                semanticsId: 'chat/btn:call-assistant',
                label: _voiceCallOpen
                    ? (compact ? 'In Call' : 'In Voice Call')
                    : (compact ? 'Call' : 'Call ${widget.assistantName}'),
                icon: _voiceCallOpen ? 'phone-off' : 'phone',
                tone: _voiceCallOpen
                    ? IcButtonTone.primary
                    : IcButtonTone.secondary,
                size: IcControlSize.sm,
                onPressed: () =>
                    setState(() => _voiceCallOpen = !_voiceCallOpen),
              ),
            ],
          ),
        );
      },
    );
  }

  Widget? _buildHydrationBanner() {
    final ctrl = widget.transferController;
    if (ctrl == null || ctrl.hydrationDismissed) return null;
    final active = ctrl.primaryActiveTransfer;
    if (active == null) return null;
    final ratio = active.totalBytes > 0
        ? (active.bytesReceived / active.totalBytes).clamp(0.0, 1.0)
        : 0.0;
    final speedMb = active.speedBytesPerSec / (1024 * 1024);
    return IcHydrationBanner(
      modelName: active.displayName,
      progress: ratio,
      isVerifying: active.phase.toLowerCase() == 'verifying',
      speedLabel: speedMb >= 0.1 ? '${speedMb.toStringAsFixed(1)} MB/s' : null,
      etaLabel: active.etaSeconds != null ? '${active.etaSeconds}s' : null,
      onInstantBridge: ctrl.bridgeOptedIn
          ? null
          : () => unawaited(ctrl.optInInstantBridge()),
      onImportOfflinePack: () => widget.onOpenSettings('ai'),
      onDismiss: ctrl.dismissHydrationBanner,
    );
  }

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
                'Powered by IntoChat Inference — ask anything, attach files, or start a voice call.',
                textAlign: TextAlign.center,
                style: t.type.bodyMuted,
              ),
            ],
          ),
        ),
      );
    }
    return SelectableRegion(
      selectionControls: emptyTextSelectionControls,
      child: ListView(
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
                    ChatMessageBubble(
                      message: msg,
                      onOpenApp: widget.onOpenApp,
                      onInspectTrace: () =>
                          setState(() => _inspectorOpen = true),
                    ),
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
      ),
    );
  }
}
