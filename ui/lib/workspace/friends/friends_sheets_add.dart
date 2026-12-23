part of 'friends_sheets.dart';

class _AddFriendSheet extends StatefulWidget {
  const _AddFriendSheet({required this.controller, this.startOnRedeem = false});

  final FriendsController controller;
  final bool startOnRedeem;

  @override
  State<_AddFriendSheet> createState() => _AddFriendSheetState();
}

class _AddFriendSheetState extends State<_AddFriendSheet> {
  final _handleCtrl = TextEditingController();
  final _noteCtrl = TextEditingController();
  final _codeCtrl = TextEditingController();
  late bool _redeemMode = widget.startOnRedeem;
  String? _fieldError;
  Timer? _searchTimer;

  @override
  void initState() {
    super.initState();
    widget.controller.clearLookup();
  }

  @override
  void dispose() {
    _searchTimer?.cancel();
    _handleCtrl.dispose();
    _noteCtrl.dispose();
    _codeCtrl.dispose();
    super.dispose();
  }

  void _onHandleChanged(String value) {
    if (_fieldError != null) {
      setState(() => _fieldError = null);
    }
    _searchTimer?.cancel();
    _searchTimer = Timer(const Duration(milliseconds: 250), () {
      unawaited(widget.controller.searchHandles(value));
    });
  }

  Future<void> _lookup() async {
    final raw = _handleCtrl.text.trim();
    if (raw.isEmpty) {
      setState(() => _fieldError = 'Enter an @handle to look up.');
      return;
    }
    setState(() => _fieldError = null);
    await widget.controller.lookupHandle(raw);
  }

  Future<void> _sendRequest([String? overrideHandle]) async {
    final handle = (overrideHandle ?? _handleCtrl.text).trim();
    if (handle.isEmpty) {
      setState(() => _fieldError = 'Enter an @handle first.');
      return;
    }
    setState(() => _fieldError = null);
    final sent = await widget.controller.sendFriendRequest(
      handle,
      note: _noteCtrl.text,
    );
    if (sent != null && mounted) {
      Navigator.of(context).pop();
    }
  }

  Future<void> _redeem() async {
    final raw = _codeCtrl.text.trim();
    if (raw.isEmpty) {
      setState(() => _fieldError = 'Enter a 12-character Friend Code.');
      return;
    }
    setState(() => _fieldError = null);
    final friend = await widget.controller.redeemCode(raw);
    if (friend != null && mounted) {
      Navigator.of(context).pop();
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return ListenableBuilder(
      listenable: widget.controller,
      builder: (context, _) {
        final ctrl = widget.controller;
        final lookup = ctrl.lookupResult;
        final activeError = ctrl.lookupError ?? ctrl.error;

        return _sheetFrame(
          context,
          sheetKey: const ValueKey('add-friend-sheet'),
          title: 'Add a friend',
          subtitle: 'Search by @handle to send a mutual request, or redeem a 15-minute Friend Code.',
          body: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Container(
                padding: const EdgeInsets.all(3),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(tokens.button),
                  border: Border.all(color: c.borderInput),
                ),
                child: Row(
                  children: [
                    _SegmentChip(
                      key: const ValueKey('add-friend-mode-handle'),
                      label: 'Find by @handle',
                      selected: !_redeemMode,
                      onTap: () => setState(() {
                        _redeemMode = false;
                        _fieldError = null;
                      }),
                    ),
                    _SegmentChip(
                      key: const ValueKey('add-friend-mode-code'),
                      label: 'Redeem code',
                      selected: _redeemMode,
                      onTap: () => setState(() {
                        _redeemMode = true;
                        _fieldError = null;
                      }),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 16),
              if (activeError != null) ...[
                FriendlyErrorBanner(
                  key: const ValueKey('add-friend-sheet-error'),
                  error: activeError,
                  margin: const EdgeInsets.only(bottom: 12),
                  onDismiss: () {
                    ctrl.clearLookup();
                    ctrl.dismissError();
                  },
                ),
              ],
              if (!_redeemMode)
                ..._buildHandleSection(context, ctrl, lookup)
              else
                ..._buildRedeemSection(context),
              if (_fieldError != null) ...[
                const SizedBox(height: 8),
                Text(
                  _fieldError!,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w500,
                    color: c.error,
                  ),
                ),
              ],
            ],
          ),
          actions: [
            UiMixButton.preset(
              label: 'Cancel',
              style: UiMixButtonStyle.secondary,
              onPressed: () => Navigator.of(context).pop(),
            ),
            if (!_redeemMode)
              UiMixButton.preset(
                key: const ValueKey('add-friend-submit-btn'),
                label: ctrl.mutating ? 'Sending…' : 'Send request',
                iconData: LucideIcons.send,
                style: UiMixButtonStyle.primary,
                onPressed: ctrl.mutating
                    ? null
                    : () => unawaited(_sendRequest()),
              )
            else
              UiMixButton.preset(
                key: const ValueKey('redeem-code-submit-btn'),
                label: ctrl.mutating ? 'Connecting…' : 'Connect',
                iconData: LucideIcons.keyRound,
                style: UiMixButtonStyle.primary,
                onPressed: ctrl.mutating ? null : () => unawaited(_redeem()),
              ),
          ],
        );
      },
    );
  }

  List<Widget> _buildHandleSection(
    BuildContext context,
    FriendsController ctrl,
    FriendHandleLookupDto? lookup,
  ) {
    final c = UiColors.of(context);
    return [
      Text(
        'Handle',
        style: UiType.textStyle(
          13,
          weight: FontWeight.w600,
          color: c.textStrong,
        ),
      ),
      const SizedBox(height: 6),
      Row(
        children: [
          Expanded(
            child: UiMixField(
              key: const ValueKey('add-friend-handle-field'),
              label: '',
              controller: _handleCtrl,
              placeholder: '@alice',
              onChanged: _onHandleChanged,
              onSubmitted: (_) => unawaited(_lookup()),
            ),
          ),
          const SizedBox(width: 8),
          UiMixButton.preset(
            key: const ValueKey('add-friend-lookup-btn'),
            label: ctrl.lookingUp ? 'Looking up…' : 'Look up',
            iconData: LucideIcons.search,
            style: UiMixButtonStyle.secondary,
            onPressed: ctrl.lookingUp ? null : () => unawaited(_lookup()),
          ),
        ],
      ),
      if (ctrl.suggestions.isNotEmpty) ...[
        const SizedBox(height: 8),
        _FriendSuggestionsList(
          suggestions: ctrl.suggestions,
          onSelect: (suggestion) {
            _handleCtrl.text = suggestion.atHandle;
            ctrl.clearLookup();
            unawaited(_lookup());
          },
        ),
      ] else if (ctrl.searching) ...[
        const SizedBox(height: 8),
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            WorkingSpinner(size: 13, color: c.accent),
            const SizedBox(width: 8),
            Text('Searching…', style: UiType.textStyle(12, color: c.textMuted)),
          ],
        ),
      ],
      if (lookup != null) ...[
        const SizedBox(height: 12),
        _LookupPreviewCard(
          lookup: lookup,
          busy: ctrl.mutating,
          onSend: () => unawaited(_sendRequest(lookup.atHandle)),
        ),
      ],
      const SizedBox(height: 14),
      UiMixField(
        key: const ValueKey('add-friend-note-field'),
        label: 'Note (optional)',
        controller: _noteCtrl,
        placeholder: 'Say hello or add context',
        onSubmitted: (_) => unawaited(_sendRequest()),
      ),
    ];
  }

  List<Widget> _buildRedeemSection(BuildContext context) {
    final c = UiColors.of(context);
    return [
      UiMixField(
        key: const ValueKey('add-friend-code-field'),
        label: '15-minute Friend Code',
        controller: _codeCtrl,
        placeholder: 'ABCD-EFGH-JKMN',
        onChanged: (_) {
          if (_fieldError != null) {
            setState(() => _fieldError = null);
          }
        },
        onSubmitted: (_) => unawaited(_redeem()),
      ),
      const SizedBox(height: 6),
      Text(
        'Paste the 12-character code your friend shared. Codes expire after 15 minutes.',
        style: UiType.textStyle(12.5, color: c.textMuted, height: 1.4),
      ),
    ];
  }
}
