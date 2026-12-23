part of 'friends_sheets.dart';

class _LookupPreviewCard extends StatelessWidget {
  const _LookupPreviewCard({
    required this.lookup,
    required this.busy,
    required this.onSend,
  });

  final FriendHandleLookupDto lookup;
  final bool busy;
  final VoidCallback onSend;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final label = lookup.displayName ?? lookup.atHandle;
    final statusText = !lookup.found
        ? 'No brain found for ${lookup.atHandle}.'
        : lookup.alreadyFriend
        ? 'Already connected'
        : lookup.hasPendingRequest
        ? 'Friend request pending'
        : (lookup.brainId != null && lookup.brainId!.isNotEmpty
              ? 'Brain ${lookup.brainId}'
              : 'Ready to connect');

    return Container(
      key: const ValueKey('handle-lookup-preview'),
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          if (lookup.found)
            UiAvatar(name: label, size: 36)
          else
            Container(
              width: 36,
              height: 36,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: c.surfaceCard,
                shape: BoxShape.circle,
                border: Border.all(color: c.borderHairline),
              ),
              child: Icon(LucideIcons.searchX, size: 16, color: c.textMuted),
            ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  lookup.found ? label : lookup.atHandle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  lookup.found
                      ? '${lookup.atHandle} · $statusText'
                      : statusText,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12.5, color: c.textMuted),
                ),
              ],
            ),
          ),
          if (lookup.found &&
              !lookup.alreadyFriend &&
              !lookup.hasPendingRequest) ...[
            const SizedBox(width: 8),
            UiMixButton.preset(
              key: const ValueKey('lookup-send-request-btn'),
              label: 'Send request',
              style: UiMixButtonStyle.primary,
              compact: true,
              onPressed: busy ? null : onSend,
            ),
          ],
        ],
      ),
    );
  }
}

class _ShareFriendCodeSheet extends StatefulWidget {
  const _ShareFriendCodeSheet({required this.controller});

  final FriendsController controller;

  @override
  State<_ShareFriendCodeSheet> createState() => _ShareFriendCodeSheetState();
}

class _ShareFriendCodeSheetState extends State<_ShareFriendCodeSheet> {
  bool _copied = false;

  @override
  void initState() {
    super.initState();
    if (widget.controller.activeCodes.isEmpty) {
      unawaited(widget.controller.mintShortCode());
    }
  }

  Future<void> _copy(String code) async {
    await Clipboard.setData(ClipboardData(text: code));
    if (!mounted) return;
    setState(() => _copied = true);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return ListenableBuilder(
      listenable: widget.controller,
      builder: (context, _) {
        final ctrl = widget.controller;
        final active = ctrl.activeCodes.isNotEmpty
            ? ctrl.activeCodes.first
            : null;

        return _sheetFrame(
          context,
          sheetKey: const ValueKey('share-friend-code-sheet'),
          title: '15-minute Friend Code',
          subtitle: 'Share this single-use code with someone you trust to link your brains.',
          body: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (ctrl.error != null)
                FriendlyErrorBanner(
                  error: ctrl.error!,
                  margin: const EdgeInsets.only(bottom: 12),
                  onDismiss: ctrl.dismissError,
                ),
              if (active != null)
                Container(
                  padding: const EdgeInsets.all(18),
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text(
                        active.code,
                        key: const ValueKey('share-sheet-code-value'),
                        style: UiType.tabularStyle(
                          20,
                          weight: FontWeight.w700,
                          color: c.textStrong,
                        ),
                      ),
                      const SizedBox(height: 8),
                      Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(LucideIcons.clock, size: 13, color: c.textMuted),
                          const SizedBox(width: 5),
                          Text(
                            'Expires in ${ctrl.formatRemaining(active)}',
                            style: UiType.tabularStyle(
                              12.5,
                              color: c.textMuted,
                            ),
                          ),
                        ],
                      ),
                    ],
                  ),
                )
              else
                Container(
                  padding: const EdgeInsets.all(18),
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Text(
                    ctrl.mutating
                        ? 'Generating 15-minute code…'
                        : 'No active code right now.',
                    style: UiType.textStyle(13.5, color: c.textMuted),
                  ),
                ),
            ],
          ),
          actions: [
            if (active != null)
              UiMixButton.preset(
                key: const ValueKey('share-sheet-revoke-btn'),
                label: 'Revoke',
                style: UiMixButtonStyle.danger,
                onPressed: ctrl.mutating
                    ? null
                    : () => unawaited(ctrl.revokeCode(active.code)),
              ),
            UiMixButton.preset(
              key: const ValueKey('share-sheet-generate-btn'),
              label: active == null ? 'Generate code' : 'New code',
              style: UiMixButtonStyle.secondary,
              onPressed: ctrl.mutating
                  ? null
                  : () => unawaited(ctrl.mintShortCode()),
            ),
            if (active != null)
              UiMixButton.preset(
                key: const ValueKey('share-sheet-copy-btn'),
                label: _copied ? 'Copied' : 'Copy code',
                iconData: _copied ? LucideIcons.check : LucideIcons.copy,
                style: UiMixButtonStyle.primary,
                onPressed: () => unawaited(_copy(active.code)),
              )
            else
              UiMixButton.preset(
                label: 'Close',
                style: UiMixButtonStyle.primary,
                onPressed: () => Navigator.of(context).pop(),
              ),
          ],
        );
      },
    );
  }
}

class _UnfriendConfirmSheet extends StatefulWidget {
  const _UnfriendConfirmSheet({required this.friend, required this.onConfirm});

  final FriendEntryDto friend;
  final Future<void> Function() onConfirm;

  @override
  State<_UnfriendConfirmSheet> createState() => _UnfriendConfirmSheetState();
}

class _UnfriendConfirmSheetState extends State<_UnfriendConfirmSheet> {
  bool _busy = false;

  Future<void> _confirm() async {
    setState(() => _busy = true);
    try {
      await widget.onConfirm();
      if (mounted) Navigator.of(context).pop();
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final label = widget.friend.atHandle.isNotEmpty
        ? '${widget.friend.displayName} (${widget.friend.atHandle})'
        : widget.friend.displayName;
    return _sheetFrame(
      context,
      sheetKey: const ValueKey('unfriend-confirm-sheet'),
      title: 'Remove ${widget.friend.displayName}?',
      maxWidth: 460,
      body: Text(
        'Removing $label ends cross-brain messaging and calls with them. '
        'Your past conversation history stays on this brain, and you can connect again later with a new request or Friend Code.',
        style: UiType.textStyle(14, color: c.textBody, height: 1.45),
      ),
      actions: [
        UiMixButton.preset(
          label: 'Cancel',
          style: UiMixButtonStyle.secondary,
          onPressed: _busy ? null : () => Navigator.of(context).pop(),
        ),
        UiMixButton.preset(
          key: const ValueKey('unfriend-confirm-btn'),
          label: _busy ? 'Removing…' : 'Remove friend',
          style: UiMixButtonStyle.danger,
          onPressed: _busy ? null : () => unawaited(_confirm()),
        ),
      ],
    );
  }
}
