import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/design/patterns/ui_avatar.dart';
import '../../src/design/patterns/ui_error_banner.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'friends_client.dart';
import 'friends_controller.dart';

Widget _sheetFrame(
  BuildContext context, {
  required Key sheetKey,
  required String title,
  String? subtitle,
  required Widget body,
  required List<Widget> actions,
  double maxWidth = 520,
}) {
  final c = UiColors.of(context);
  final tokens = UiTokens.of(context);
  return Center(
    child: Padding(
      padding: const EdgeInsets.all(20),
      child: Material(
        color: UiColors.transparent,
        child: Container(
          key: sheetKey,
          constraints: BoxConstraints(maxWidth: maxWidth, maxHeight: 540),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.panel),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.xl(c),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(24, 18, 16, 12),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Text(
                            title,
                            style: UiType.displayStyle(
                              20,
                              weight: FontWeight.w700,
                              color: c.textStrong,
                            ),
                          ),
                          if (subtitle != null && subtitle.isNotEmpty) ...[
                            const SizedBox(height: 4),
                            Text(
                              subtitle,
                              style: UiType.textStyle(
                                13,
                                color: c.textMuted,
                                height: 1.4,
                              ),
                            ),
                          ],
                        ],
                      ),
                    ),
                    UiMixIconButton(
                      key: const ValueKey('friends-sheet-close'),
                      icon: LucideIcons.x,
                      tooltip: 'Close',
                      onPressed: () => Navigator.of(context).pop(),
                    ),
                  ],
                ),
              ),
              Container(height: 1, color: c.borderHairline),
              Flexible(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.fromLTRB(24, 16, 24, 18),
                  child: body,
                ),
              ),
              Container(height: 1, color: c.borderHairline),
              Padding(
                padding: const EdgeInsets.fromLTRB(24, 12, 24, 14),
                child: Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  children: [
                    for (var i = 0; i < actions.length; i++) ...[
                      if (i > 0) const SizedBox(width: 8),
                      actions[i],
                    ],
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

Color _friendsSheetBarrier(BuildContext context) {
  final c = UiColors.of(context);
  final isDark = Theme.of(context).brightness == Brightness.dark;
  return c.surfaceInk.withValues(alpha: isDark ? 0.5 : 0.28);
}

/// Modal sheet (`DESIGN.md §10.10 & §15.7`) to find a friend by `@handle`
/// (with live preview + optional note) or redeem a 15-minute Friend Code.
Future<void> showAddFriendSheet(
  BuildContext context, {
  required FriendsController controller,
  bool startOnRedeem = false,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) =>
      _AddFriendSheet(controller: controller, startOnRedeem: startOnRedeem),
);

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
              // Mode segmented toggle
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
                UiErrorBanner(
                  key: const ValueKey('add-friend-sheet-error'),
                  error: activeError,
                  margin: const EdgeInsets.only(bottom: 12),
                  onDismiss: () {
                    ctrl.clearLookup();
                    ctrl.dismissError();
                  },
                ),
              ],
              if (!_redeemMode) ...[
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
                      onPressed: ctrl.lookingUp
                          ? null
                          : () => unawaited(_lookup()),
                    ),
                  ],
                ),
                if (ctrl.suggestions.isNotEmpty) ...[
                  const SizedBox(height: 8),
                  Container(
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(tokens.button),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Column(
                      children: [
                        for (final suggestion in ctrl.suggestions)
                          InkWell(
                            key: ValueKey(
                              'friend-suggestion:${suggestion.handle}',
                            ),
                            onTap: () {
                              _handleCtrl.text = suggestion.atHandle;
                              ctrl.clearLookup();
                              unawaited(_lookup());
                            },
                            child: Padding(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 10,
                                vertical: 8,
                              ),
                              child: Row(
                                children: [
                                  UiAvatar(
                                    name:
                                        suggestion.displayName ??
                                        suggestion.handle,
                                    imageUrl: suggestion.avatarUrl,
                                    size: 26,
                                  ),
                                  const SizedBox(width: 8),
                                  Expanded(
                                    child: Text(
                                      suggestion.displayName ??
                                          suggestion.atHandle,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: UiType.textStyle(
                                        13.5,
                                        color: c.textStrong,
                                      ),
                                    ),
                                  ),
                                  Text(
                                    suggestion.atHandle,
                                    style: UiType.textStyle(
                                      12.5,
                                      color: c.textMuted,
                                    ),
                                  ),
                                  if (suggestion.alreadyFriend) ...[
                                    const SizedBox(width: 8),
                                    Text(
                                      'Friend',
                                      style: UiType.textStyle(
                                        11.5,
                                        weight: FontWeight.w600,
                                        color: c.done,
                                      ),
                                    ),
                                  ],
                                ],
                              ),
                            ),
                          ),
                      ],
                    ),
                  ),
                ] else if (ctrl.searching) ...[
                  const SizedBox(height: 8),
                  LinearProgressIndicator(
                    minHeight: 2,
                    color: c.accent,
                    backgroundColor: c.surfaceSunk,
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
              ] else ...[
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
                  style: UiType.textStyle(
                    12.5,
                    color: c.textMuted,
                    height: 1.4,
                  ),
                ),
              ],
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
}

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

/// Focused sheet (`DESIGN.md §15.7`) to generate, copy, monitor countdown,
/// and revoke a 15-minute single-use Friend Code.
Future<void> showShareFriendCodeSheet(
  BuildContext context, {
  required FriendsController controller,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) => _ShareFriendCodeSheet(controller: controller),
);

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
                UiErrorBanner(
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
                      SelectableText(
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

/// 460px confirmation sheet (`DESIGN.md §10.10 & §15.7`) before removing a friend.
Future<void> showUnfriendConfirmSheet(
  BuildContext context, {
  required FriendEntryDto friend,
  required Future<void> Function() onConfirm,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _friendsSheetBarrier(context),
  builder: (_) => _UnfriendConfirmSheet(friend: friend, onConfirm: onConfirm),
);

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

class _SegmentChip extends StatelessWidget {
  const _SegmentChip({
    super.key,
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Expanded(
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: onTap,
          child: AnimatedContainer(
            duration: tokens.fast,
            height: 30,
            alignment: Alignment.center,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: selected ? c.surfaceCard : UiColors.transparent,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: selected ? Border.all(color: c.borderHairline) : null,
              boxShadow: selected ? UiShadows.sm(c) : null,
            ),
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: selected ? FontWeight.w600 : FontWeight.w500,
                color: selected ? c.textStrong : c.textMuted,
              ),
            ),
          ),
        ),
      ),
    );
  }
}
