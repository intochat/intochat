part of 'workspace_app.dart';

extension _WorkspaceAppCalls on WorkspaceAppState {
  void _joinIncomingCallNotification(
    OsNotificationItem item, {
    required bool video,
  }) {
    final session = _session;
    final client = widget.programmingClient;
    session?.dismissIncomingCallNotification(item.id);
    final parsed = BrainSessionController.parseIncomingCallActionUrl(
      item.actionUrl,
    );
    if (item.actionUrl != null && item.actionUrl!.trim().isNotEmpty) {
      unawaited(_activate(OpenWindowActivation(uri: item.actionUrl!.trim())));
    }
    if (client == null ||
        parsed.conversationId == null ||
        (_activeGlobalCallRoomId != null &&
            parsed.roomId != null &&
            _activeGlobalCallRoomId == parsed.roomId)) {
      return;
    }
    final overlayContext =
        _navigator.currentState?.overlay?.context ?? _navigator.currentContext;
    if (!mounted || overlayContext == null) return;
    _closeGlobalCall?.call();
    final targetRoomId = parsed.roomId;
    _activeGlobalCallRoomId = targetRoomId;
    _closeGlobalCall = showLiveKitCallOverlay(
      context: overlayContext,
      api: CallApi.fromUiClient(client),
      conversationId: parsed.conversationId!,
      callTitle: item.title.replaceFirst(
        RegExp(
          r'^Incoming\s+(?:video|voice)\s+call\s+from\s+',
          caseSensitive: false,
        ),
        '',
      ),
      includeIno: true,
      initialVideoEnabled: video,
      roomId: targetRoomId,
      hostBrain: parsed.hostBrain,
      displayName:
          session?.profileDisplayName ??
          client.displayName ??
          client.principalId,
      onClosed: () {
        if (_activeGlobalCallRoomId == targetRoomId) {
          _activeGlobalCallRoomId = null;
          _closeGlobalCall = null;
        }
      },
    );
  }

  Future<void> _promptJoinCall() async {
    if (_isGuestSession) {
      _toast(
        'Save your brain to join a call, then join again.',
        tone: UiTone.neutral,
      );
      _triggerSaveGuestBrain();
      return;
    }
    final navigatorContext = _navigator.currentContext;
    if (navigatorContext == null || !mounted) return;
    final input = await showDialog<String>(
      context: navigatorContext,
      builder: (_) => const _JoinCallDialog(),
    );
    if (!mounted || input == null) return;
    if (callInviteCodeFromInput(input) case final code?) {
      _handleCallInvite(code, fromLink: false);
    }
  }

  void _handleCallInviteDeepLink(String inviteCode) =>
      _handleCallInvite(inviteCode, fromLink: true);

  void _handleCallInvite(String inviteCode, {required bool fromLink}) {
    final client = widget.programmingClient;
    if (client == null || !mounted) return;
    if (_isGuestSession) {
      _triggerSaveGuestBrain();
      return;
    }
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final overlayContext =
          _navigator.currentState?.overlay?.context ??
          _navigator.currentContext;
      if (!mounted || overlayContext == null) return;
      _closeGlobalCall?.call();
      _activeGlobalCallRoomId = null;
      _closeGlobalCall = showLiveKitCallOverlay(
        context: overlayContext,
        api: CallApi.fromUiClient(client),
        conversationId: 'main',
        callTitle: 'Shared Call',
        includeIno: true,
        inviteCode: inviteCode,
        displayName: client.displayName ?? client.principalId,
        onClosed: () {
          _activeGlobalCallRoomId = null;
          _closeGlobalCall = null;
        },
      );
      if (fromLink) {
        unawaited(
          SystemNavigator.routeInformationUpdated(
            uri: Uri.parse('/'),
            replace: true,
          ),
        );
      }
    });
  }
}

class _JoinCallDialog extends StatefulWidget {
  const _JoinCallDialog();

  @override
  State<_JoinCallDialog> createState() => _JoinCallDialogState();
}

class _JoinCallDialogState extends State<_JoinCallDialog> {
  final _controller = TextEditingController();
  String? _error;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _submit() {
    final input = _controller.text.trim();
    if (callInviteCodeFromInput(input) == null) {
      setState(() => _error = 'That is not a call link or an invite code.');
      return;
    }
    Navigator.of(context).pop(input);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return AlertDialog(
      key: const ValueKey('join-call-dialog'),
      backgroundColor: c.surfaceElevated,
      title: const Text('Join a call'),
      content: SizedBox(
        width: 420,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'Paste the link a friend shared, or the invite code.',
              style: UiType.textStyle(13, color: c.textMuted),
            ),
            const SizedBox(height: 12),
            TextField(
              key: const ValueKey('join-call-input'),
              controller: _controller,
              autofocus: true,
              onChanged: (_) {
                if (_error != null) setState(() => _error = null);
              },
              onSubmitted: (_) => _submit(),
              decoration: InputDecoration(
                hintText: 'https://…/join/… or invite code',
                errorText: _error,
              ),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          key: const ValueKey('join-call-cancel'),
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        FilledButton(
          key: const ValueKey('join-call-submit'),
          onPressed: _submit,
          child: const Text('Join'),
        ),
      ],
    );
  }
}
