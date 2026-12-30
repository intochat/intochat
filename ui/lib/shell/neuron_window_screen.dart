import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_empty_state.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_banner.dart';
import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_viewport_screen.dart';

final class NeuronWindowScreen extends StatefulWidget {
  const NeuronWindowScreen({
    super.key,
    required this.appId,
    required this.repository,
    this.title,
    this.initialPane,
    this.onClose,
    this.onIntent,
    this.onCommandDispatched,
    this.showHeader = false,
  });

  final String appId;
  final ScreenRepository repository;
  final String? title;
  final String? initialPane;
  final VoidCallback? onClose;
  final UiIntentHandler? onIntent;
  final void Function(String appId, UiCommand command)? onCommandDispatched;
  final bool showHeader;

  @override
  State<NeuronWindowScreen> createState() => _NeuronWindowScreenState();
}

final class _NeuronWindowScreenState extends State<NeuronWindowScreen> {
  late ScreenViewModel _vm;
  String? _copyConfirmation;
  Timer? _copyBannerTimer;

  String get _normApp {
    final lower = widget.appId.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring(4) : lower;
  }

  @override
  void initState() {
    super.initState();
    _vm = ScreenViewModel(appId: _normApp, repository: widget.repository);
    if (!ArtCraftViewportScreen.isStudioApp(_normApp)) {
      unawaited(_loadInitial());
    }
  }

  Future<void> _loadInitial() async {
    await _vm.load();
    _vm.startWatching();
    final uri = IntoChatOSHostEnv.cliWindowUri?.trim().toLowerCase() ?? '';
    final pane = widget.initialPane?.trim().isNotEmpty == true
        ? widget.initialPane!.trim().toLowerCase()
        : (uri.startsWith('settings/')
              ? uri.substring('settings/'.length).trim()
              : '');
    if (_normApp == 'settings' && pane.isNotEmpty) {
      await _vm.dispatch(
        UiCommand(
          target: '.',
          signal: 'settings.select-pane',
          args: {'pane': pane},
        ),
      );
    }
  }

  @override
  void didUpdateWidget(NeuronWindowScreen old) {
    super.didUpdateWidget(old);
    if (old.appId != widget.appId) {
      _vm.dispose();
      _vm = ScreenViewModel(appId: _normApp, repository: widget.repository);
      if (!ArtCraftViewportScreen.isStudioApp(_normApp)) {
        unawaited(_loadInitial());
      }
    }
  }

  @override
  void dispose() {
    _copyBannerTimer?.cancel();
    _vm.dispose();
    super.dispose();
  }

  void _handleIntent(UiIntent intent) {
    if (intent.kind.toLowerCase() == 'copy' &&
        (intent.arg?.isNotEmpty ?? false)) {
      _copyBannerTimer?.cancel();
      if (mounted) {
        setState(() => _copyConfirmation = 'Copied to clipboard');
      }
      _copyBannerTimer = Timer(const Duration(milliseconds: 2400), () {
        if (mounted) {
          setState(() => _copyConfirmation = null);
        }
      });
    }
    widget.onIntent?.call(intent);
  }

  Widget _buildWebHeader(IcThemeData t, String displayTitle) => Container(
    height: 46,
    padding: EdgeInsets.symmetric(horizontal: t.space.p16),
    decoration: BoxDecoration(
      color: t.colors.vellumSidebar,
      border: Border(bottom: BorderSide(color: t.colors.borderSpecular)),
    ),
    child: Row(
      spacing: t.space.p8,
      children: [
        IcIcon(name: _normApp, size: 16, color: t.colors.accent),
        Expanded(child: Text(displayTitle, style: t.type.h3)),
        if (!ArtCraftViewportScreen.isStudioApp(_normApp))
          IcIconButton(
            icon: 'refresh-cw',
            tooltip: 'Refresh',
            size: 28,
            onPressed: () => unawaited(_vm.load()),
          ),
        if (widget.onClose != null)
          IcIconButton(
            icon: 'x',
            tooltip: 'Close',
            size: 28,
            onPressed: widget.onClose,
          ),
      ],
    ),
  );

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final displayTitle = widget.title?.isNotEmpty == true
        ? widget.title!
        : _normApp.isEmpty
        ? 'IntoChat'
        : '${_normApp[0].toUpperCase()}${_normApp.substring(1)}';

    final body = _buildBody(t);
    final showInnerHeader = widget.showHeader;

    return ColoredBox(
      color: t.colors.canvas,
      child: showInnerHeader
          ? Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                _buildWebHeader(t, displayTitle),
                Expanded(child: body),
              ],
            )
          : body,
    );
  }

  Widget _buildBody(IcThemeData t) {
    if (ArtCraftViewportScreen.isStudioApp(_normApp)) {
      return ArtCraftViewportScreen(
        studioId: _normApp,
        documentPath: IntoChatOSHostEnv.cliWindowUri,
        screenRepository: widget.repository,
      );
    }

    return ListenableBuilder(
      listenable: _vm,
      builder: (ctx, _) {
        if (_vm.error != null) {
          final friendly = FriendlyErrorFormatter.format(
            _vm.error!,
            action: 'load $_normApp',
          );
          return IcEmptyState(
            title: 'Could not load $_normApp',
            body: friendly.summary,
            actions: [
              IcButton(
                label: 'Try again',
                onPressed: () => unawaited(_vm.load()),
              ),
            ],
          );
        }
        final view = _vm.view;
        if (view == null) {
          return const Center(child: IcStatusPill(label: 'Loading…'));
        }
        Widget buildHost(UiNode target) => IcViewHost(
          node: target,
          parentAppId: _normApp,
          repository: widget.repository,
          refreshEpoch: _vm.refreshEpoch,
          onIntent: _handleIntent,
          onDispatch: (cmd) {
            unawaited(_vm.dispatch(cmd));
            widget.onCommandDispatched?.call(_normApp, cmd);
          },
        );
        final root = view.root;
        if (root is ColumnUiNode) {
          final overlays = [
            for (final c in root.children)
              if (c is ModalOverlayUiNode || c is DrawerUiNode) c,
          ];
          if (overlays.isNotEmpty) {
            final flowChildren = [
              for (final c in root.children)
                if (c is! ModalOverlayUiNode && c is! DrawerUiNode) c,
            ];
            final baseNode = ColumnUiNode(
              children: flowChildren,
              gap: root.gap,
              padding: root.padding,
            );
            return Stack(
              fit: StackFit.expand,
              children: [
                SingleChildScrollView(
                  padding: EdgeInsets.all(t.space.p20),
                  child: buildHost(baseNode),
                ),
                for (final overlay in overlays) buildHost(overlay),
              ],
            );
          }
        }
        final host = buildHost(root);
        final bool isFullViewportRoot =
            root is NavigationViewUiNode ||
            root is MasterDetailUiNode ||
            root is SplitPaneUiNode ||
            root is DockPanelUiNode ||
            root is StepFlowUiNode ||
            root is ScrollViewerUiNode ||
            root is ViewportUiNode;

        final content = FocusTraversalGroup(
          policy: OrderedTraversalPolicy(),
          child: isFullViewportRoot
              ? SizedBox.expand(child: host)
              : SingleChildScrollView(
                  padding: EdgeInsets.all(t.space.p20),
                  child: host,
                ),
        );
        final actionError = _vm.actionError;
        final copyNotice = _copyConfirmation;
        if (actionError == null && copyNotice == null) {
          return content;
        }
        final friendlyActionError = actionError != null
            ? FriendlyErrorFormatter.format(
                actionError,
                action: 'complete that action',
              )
            : null;
        return Stack(
          fit: StackFit.expand,
          children: [
            content,
            if (friendlyActionError != null)
              Positioned(
                top: 12,
                left: 16,
                right: 16,
                child: IcErrorBanner(
                  title: 'Action failed',
                  summary: friendlyActionError.summary,
                  technicalDetails: friendlyActionError.technicalDetails,
                  statusCode: friendlyActionError.statusCode,
                  retryable: friendlyActionError.retryable,
                  onRetry: _vm.failedCommand != null
                      ? () => unawaited(_vm.retryFailedAction())
                      : null,
                  onDismiss: _vm.clearActionError,
                ),
              ),
            if (copyNotice != null)
              Positioned(
                bottom: 16,
                right: 16,
                child: IcStatusPill(label: copyNotice, tone: IcStatusTone.done),
              ),
          ],
        );
      },
    );
  }
}
