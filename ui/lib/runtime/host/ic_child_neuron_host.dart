import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_empty_state.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_boundary_card.dart';
import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class IcChildNeuronHost extends StatefulWidget {
  const IcChildNeuronHost({
    super.key,
    required this.parentAppId,
    required this.neuronUri,
    required this.repository,
    required this.parentDispatch,
    this.onIntent,
    this.refreshEpoch = 0,
  });

  final String parentAppId;
  final String neuronUri;
  final ScreenRepository? repository;
  final void Function(UiCommand command) parentDispatch;
  final UiIntentHandler? onIntent;
  final int refreshEpoch;

  @override
  State<IcChildNeuronHost> createState() => _IcChildNeuronHostState();
}

final class _IcChildNeuronHostState extends State<IcChildNeuronHost> {
  ScreenViewModel? _vm;

  String get _childKey => widget.neuronUri.contains('/')
      ? widget.neuronUri.substring(widget.neuronUri.lastIndexOf('/') + 1)
      : widget.neuronUri;

  @override
  void initState() {
    super.initState();
    _initVm();
  }

  @override
  void didUpdateWidget(IcChildNeuronHost old) {
    super.didUpdateWidget(old);
    if (old.neuronUri != widget.neuronUri ||
        old.parentAppId != widget.parentAppId) {
      _vm?.dispose();
      _initVm();
    } else if (old.refreshEpoch != widget.refreshEpoch) {
      if (!(_vm?.isSseConnected ?? false)) {
        unawaited(_vm?.load());
      }
    }
  }

  void _initVm() {
    final repo = widget.repository;
    if (repo == null || widget.parentAppId.isEmpty || _childKey.isEmpty) {
      return;
    }
    _vm = ScreenViewModel(
      appId: widget.parentAppId,
      repository: repo,
      childPath: _childKey,
    );
    unawaited(_vm!.load().then((_) => _vm?.startWatching()));
  }

  @override
  void dispose() {
    _vm?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final vm = _vm;
    if (vm == null) {
      return const IcEmptyState(title: 'Child screen unavailable');
    }
    return ListenableBuilder(
      listenable: vm,
      builder: (ctx, _) {
        if (vm.error != null) {
          final friendly = FriendlyErrorFormatter.format(
            vm.error!,
            action: 'load $_childKey',
            nothingChanged: true,
          );
          return IcErrorBoundaryCard(
            title: 'Could not load $_childKey',
            summary: friendly.summary,
            technicalDetails: friendly.technicalDetails,
            statusCode: friendly.statusCode,
            onRetry: () => unawaited(vm.load()),
          );
        }
        final view = vm.view;
        if (view == null) {
          return const Padding(
            padding: EdgeInsets.all(24),
            child: IcStatusPill(label: 'Loading…'),
          );
        }
        return IcViewHost(
          node: view.root,
          parentAppId: widget.parentAppId,
          repository: widget.repository,
          onIntent: widget.onIntent,
          refreshEpoch: vm.refreshEpoch,
          onDispatch: (cmd) => widget.parentDispatch(cmd.prefixed(_childKey)),
        );
      },
    );
  }
}
