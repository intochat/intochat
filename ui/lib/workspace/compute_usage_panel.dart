import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'compute_usage_panel_sections.dart';


String computeDollars(int micros) {
  final dollars = micros / 1e6;
  return '\$${dollars.toStringAsFixed(6).replaceFirst(RegExp(r'\.?0+$'), '')}';
}

class ComputeUsagePanel extends StatefulWidget {
  const ComputeUsagePanel({
    super.key,
    required this.client,
    required this.workspaceId,
    required this.workspaceName,
    required this.onClose,
    this.refreshSignal,
  });
  final IntoChatOSUiClient? client;
  final String workspaceId, workspaceName;
  final VoidCallback onClose;
  final Listenable? refreshSignal;
  @override
  State<ComputeUsagePanel> createState() => _ComputeUsagePanelState();
}

class _ComputeUsagePanelState extends State<ComputeUsagePanel> {
  ComputeSummary? _summary;
  String _grouping = 'app';
  String? _error;
  bool _busy = false, _pendingRefresh = false;
  int _generation = 0;
  Timer? _autoRefresh;

  @override
  void initState() {
    super.initState();
    widget.refreshSignal?.addListener(_refresh);
    _autoRefresh = Timer.periodic(
      const Duration(seconds: 30),
      (_) => _refresh(),
    );
    unawaited(_load());
  }

  void _refresh() => unawaited(_load());

  @override
  void didUpdateWidget(ComputeUsagePanel oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.refreshSignal != widget.refreshSignal) {
      oldWidget.refreshSignal?.removeListener(_refresh);
      widget.refreshSignal?.addListener(_refresh);
    }
    if (oldWidget.workspaceId != widget.workspaceId ||
        oldWidget.client != widget.client) {
      _generation++;
      _summary = null;
      _grouping = 'app';
      _error = null;
      _busy = _pendingRefresh = false;
      unawaited(_load());
    }
  }

  @override
  void dispose() {
    _generation++;
    _autoRefresh?.cancel();
    widget.refreshSignal?.removeListener(_refresh);
    super.dispose();
  }

  Future<void> _load() async {
    final client = widget.client;
    if (client == null) return;
    if (_busy) {
      _pendingRefresh = true;
      return;
    }
    final generation = ++_generation;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final summary = await client.readCompute(
        widget.workspaceId,
        by: _grouping,
        since: DateTime.now().subtract(const Duration(days: 30)),
      );
      if (mounted && generation == _generation) {
        setState(() => _summary = summary);
      }
    } catch (_) {
      if (mounted && generation == _generation) {
        setState(
          () => _error =
              'Could not load usage. Displayed totals may be out of date.',
        );
      }
    }
    if (mounted && generation == _generation) {
      setState(() => _busy = false);
      if (_pendingRefresh) {
        _pendingRefresh = false;
        unawaited(_load());
      }
    }
  }


  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final client = widget.client;
    final header = Container(
      height: 52,
      padding: const EdgeInsets.symmetric(horizontal: 16),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Expanded(
            child: Text(
              'Compute',
              style: UiType.displayStyle(
                20,
                weight: FontWeight.w700,
                color: c.textStrong,
              ),
            ),
          ),
          UiMixIconButton(
            tooltip: 'Refresh usage',
            enabled: !_busy,
            icon: LucideIcons.refreshCw,
            onPressed: _busy ? null : _refresh,
          ),
          const SizedBox(width: 4),
          UiMixIconButton(
            tooltip: 'Close Compute',
            icon: LucideIcons.x,
            onPressed: widget.onClose,
          ),
        ],
      ),
    );
    if (client == null) {
      return ColoredBox(
        color: c.surfacePage,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            header,
            Expanded(
              child: Center(
                child: Text(
                  'Not connected to a brain',
                  style: UiType.textStyle(14, color: c.textMuted),
                ),
              ),
            ),
          ],
        ),
      );
    }
    return ColoredBox(
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          header,
          if (_busy)
            LinearProgressIndicator(
              minHeight: 2,
              color: c.accent,
              backgroundColor: c.surfaceSunk,
            ),
          Expanded(
            child: SingleChildScrollView(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  _overview(context, c),
                  _enclaveAttestationCard(context, c),
                  _groupingRow(context, c),
                  _breakdown(context, c),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

String _accountingCounts(int? pending, int? unpriced, int? unknown) => [
  if (pending != null && pending > 0) '$pending pending',
  if (unpriced != null && unpriced > 0) '$unpriced unpriced',
  if (unknown != null && unknown > 0) '$unknown unknown',
].join(' Â· ');
