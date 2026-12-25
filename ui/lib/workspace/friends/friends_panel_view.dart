import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/feedback/friendly_error_banner.dart';
import '../../src/primitives/media/ui_avatar.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../profile/personal_profile_sheet.dart';
import 'friends_client.dart';
import 'friends_controller.dart';
import 'friends_sheets.dart';

part 'friends_panel_chrome.dart';
part 'friends_panel_rows.dart';
part 'friends_panel_rows_requests.dart';
part 'friends_panel_view_codes.dart';
part 'friends_panel_view_tabs.dart';

class FriendsPanelView extends StatefulWidget {
  const FriendsPanelView({
    super.key,
    this.session,
    this.client,
    this.controller,
    this.onOpenThread,
    this.onStartAudioCall,
    this.onStartVideoCall,
    this.onToast,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final FriendsClient? client;
  final FriendsController? controller;
  final ValueChanged<FriendEntryDto>? onOpenThread;
  final ValueChanged<FriendEntryDto>? onStartAudioCall;
  final ValueChanged<FriendEntryDto>? onStartVideoCall;
  final ValueChanged<String>? onToast;

  @override
  State<FriendsPanelView> createState() => _FriendsPanelViewState();
}

class _FriendsPanelViewState extends State<FriendsPanelView> {
  late final FriendsController _controller;
  late final bool _ownsController;
  final _inlineRedeemCtrl = TextEditingController();
  final _searchCtrl = TextEditingController();
  String _searchQuery = '';
  bool _searchOpen = false;
  String? _inlineRedeemError;
  String? _copiedCode;

  void _rebuild(VoidCallback fn) {
    if (mounted) setState(fn);
  }

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
    } else {
      final client =
          widget.client ?? BrainFriendsClient(session: widget.session!);
      _controller = FriendsController(client: client);
      _ownsController = true;
      unawaited(_controller.initialize());
    }
  }

  @override
  void dispose() {
    _inlineRedeemCtrl.dispose();
    _searchCtrl.dispose();
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  void _openMyProfile(BuildContext context) {
    final session = widget.session ?? BrainSessionScope.readOf(context);
    unawaited(
      showPersonalProfileDialog(
        context,
        session: session,
        friendsClient: widget.client,
        onProfileUpdated: (_) {
          unawaited(_controller.refresh());
          unawaited(session?.refreshPersonalProfile());
        },
      ),
    );
  }

  Future<void> _copyCode(String code) async {
    await Clipboard.setData(ClipboardData(text: code));
    if (!mounted) return;
    setState(() => _copiedCode = code);
    widget.onToast?.call('Friend code copied.');
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted && _copiedCode == code) {
        setState(() => _copiedCode = null);
      }
    });
  }

  Future<void> _redeemInline() async {
    final raw = _inlineRedeemCtrl.text.trim();
    if (raw.isEmpty) {
      setState(() => _inlineRedeemError = 'Enter a 12-character Friend Code.');
      return;
    }
    setState(() => _inlineRedeemError = null);
    final friend = await _controller.redeemCode(raw);
    if (friend != null && mounted) {
      _inlineRedeemCtrl.clear();
      widget.onToast?.call('Connected with ${friend.displayName}.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: ListenableBuilder(
        listenable: _controller,
        builder: (context, _) => LayoutBuilder(
          builder: (context, constraints) {
            final compact =
                constraints.hasBoundedWidth && constraints.maxWidth < 580;
            final horizontalPad = compact ? 16.0 : 32.0;

            return SingleChildScrollView(
              padding: EdgeInsets.fromLTRB(
                horizontalPad,
                compact ? 20 : 28,
                horizontalPad,
                32,
              ),
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 760),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      _buildHeader(context, compact),
                      if (_controller.error != null) ...[
                        const SizedBox(height: 14),
                        FriendlyErrorBanner(
                          key: const ValueKey('friends-panel-error'),
                          error: _controller.error!,
                          margin: EdgeInsets.zero,
                          detailsTitle: 'Friends diagnostics',
                          onRetry: _controller.loading
                              ? null
                              : () => unawaited(_controller.refresh()),
                          onDismiss: _controller.dismissError,
                        ),
                      ],
                      if (_controller.notice != null) ...[
                        const SizedBox(height: 12),
                        _NoticeStrip(
                          message: _controller.notice!,
                          onDismiss: _controller.dismissNotice,
                        ),
                      ],
                      const SizedBox(height: 20),
                      _buildTabs(context),
                      if (_searchOpen &&
                          _controller.tab != FriendsTab.codes) ...[
                        const SizedBox(height: 12),
                        UiMixField(
                          fieldKey: const ValueKey('friends-search-input'),
                          label: '',
                          controller: _searchCtrl,
                          placeholder: 'Search friends by name or @handle…',
                          leadingIcon: 'search',
                          clearable: true,
                          autofocus: true,
                          onChanged: (v) => setState(() => _searchQuery = v),
                        ),
                      ],
                      const SizedBox(height: 16),
                      if (_controller.loading && !_controller.initialized)
                        _buildLoadingSkeleton(context)
                      else
                        switch (_controller.tab) {
                          FriendsTab.connected => _buildConnectedTab(
                            context,
                            compact,
                          ),
                          FriendsTab.requests => _buildRequestsTab(
                            context,
                            compact,
                          ),
                          FriendsTab.codes => _buildCodesTab(context, compact),
                        },
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}
