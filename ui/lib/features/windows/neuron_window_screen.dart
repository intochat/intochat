import 'dart:async';

import 'package:flutter/widgets.dart';

import '../../core/design/ic_icon.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_status.dart';
import '../../core/neuron_ui/ic_view_host.dart';
import '../../core/neuron_ui/screen_view_model.dart';
import '../../core/neuron_ui/ui_node.dart';
import '../../core/transport/host_env.dart';
import '../calls/calls_stage_screen.dart';
import '../studios/artcraft_viewport_screen.dart';

final class NeuronWindowScreen extends StatefulWidget {
  const NeuronWindowScreen({
    super.key,
    required this.appId,
    required this.repository,
    this.title,
    this.onClose,
    this.onIntent,
  });

  final String appId;
  final ScreenRepository repository;
  final String? title;
  final VoidCallback? onClose;
  final UiIntentHandler? onIntent;

  @override
  State<NeuronWindowScreen> createState() => _NeuronWindowScreenState();
}

final class _NeuronWindowScreenState extends State<NeuronWindowScreen> {
  late ScreenViewModel _vm;

  String get _normApp {
    final lower = widget.appId.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring(4) : lower;
  }

  @override
  void initState() {
    super.initState();
    _vm = ScreenViewModel(appId: _normApp, repository: widget.repository);
    if (_normApp != 'gridcraft' && _normApp != 'calls') {
      unawaited(_loadInitial());
    }
  }

  Future<void> _loadInitial() async {
    await _vm.load();
    final uri = IntoChatOSHostEnv.cliWindowUri?.trim().toLowerCase() ?? '';
    if (_normApp == 'settings' && uri.startsWith('settings/')) {
      final pane = uri.substring('settings/'.length).trim();
      if (pane.isNotEmpty) {
        await _vm.dispatch(
          UiCommand(
            target: '.',
            signal: 'settings.select-pane',
            args: {'pane': pane},
          ),
        );
      }
    }
  }

  @override
  void didUpdateWidget(NeuronWindowScreen old) {
    super.didUpdateWidget(old);
    if (old.appId != widget.appId) {
      _vm.dispose();
      _vm = ScreenViewModel(appId: _normApp, repository: widget.repository);
      if (_normApp != 'gridcraft' && _normApp != 'calls') {
        unawaited(_vm.load());
      }
    }
  }

  @override
  void dispose() {
    _vm.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final displayTitle = widget.title?.isNotEmpty == true
        ? widget.title!
        : _normApp.isEmpty
        ? 'IntoChat'
        : '${_normApp[0].toUpperCase()}${_normApp.substring(1)}';

    return ColoredBox(
      color: t.colors.canvas,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 46,
            padding: EdgeInsets.symmetric(horizontal: t.space.p16),
            decoration: BoxDecoration(
              color: t.colors.rail,
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p8,
              children: [
                IcIcon(name: _normApp, size: 16, color: t.colors.accent),
                Expanded(child: Text(displayTitle, style: t.type.h3)),
                if (_normApp != 'gridcraft' && _normApp != 'calls')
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
          ),
          Expanded(child: _buildBody(t)),
        ],
      ),
    );
  }

  Widget _buildBody(IcThemeData t) {
    if (ArtCraftViewportScreen.isStudioApp(_normApp)) {
      return ArtCraftViewportScreen(
        studioId: _normApp,
        onClose: widget.onClose,
      );
    }
    if (_normApp == 'calls') return const CallsStageScreen();

    return ListenableBuilder(
      listenable: _vm,
      builder: (ctx, _) {
        if (_vm.error != null) {
          return IcEmptyState(
            title: 'Could not load $_normApp',
            body: _vm.error.toString(),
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
        return SingleChildScrollView(
          padding: EdgeInsets.all(t.space.p20),
          child: IcViewHost(
            node: view.root,
            parentAppId: _normApp,
            repository: widget.repository,
            refreshEpoch: _vm.refreshEpoch,
            onIntent: widget.onIntent,
            onDispatch: (cmd) => unawaited(_vm.dispatch(cmd)),
          ),
        );
      },
    );
  }
}
