import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Micro-credits as dollars with up to six decimals: 1500 micros -> "$0.0015".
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
    // Cancellation can prevent the final receipt reaching chat. Recover committed
    // usage while this panel remains open, without depending on that event.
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

  Widget _overview(BuildContext context, UiColors c) {
    final summary = _summary;
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 14, 20, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Brain account · ${widget.workspaceName}',
            style: UiType.textStyle(12.5, color: c.textMuted),
          ),
          const SizedBox(height: 12),
          if (_error != null) ...[
            UiErrorBoundaryCard(
              title: 'Usage update paused',
              message: _error!,
              onRetry: _busy ? null : _refresh,
            ),
            const SizedBox(height: 12),
          ],
          if (summary == null && _error == null)
            Container(
              padding: const EdgeInsets.all(18),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(UiRadius.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Row(
                children: [
                  const UiLottie(
                    asset: 'assets/lottie/loading_orbit.json',
                    width: 28,
                    height: 28,
                    fallbackIcon: 'sparkles',
                  ),
                  const SizedBox(width: 10),
                  Text(
                    'Loading compute…',
                    style: UiType.textStyle(13.5, color: c.textMuted),
                  ),
                ],
              ),
            )
          else if (summary != null)
            LayoutBuilder(
              builder: (context, constraints) {
                final twoCols = constraints.maxWidth >= 440;
                const gap = 12.0;
                final tileW = twoCols
                    ? (constraints.maxWidth - gap) / 2
                    : constraints.maxWidth;
                final spark = summary.rows.length > 1
                    ? [
                        for (final r in summary.rows.take(12))
                          r.micros.toDouble(),
                      ]
                    : null;
                return Wrap(
                  spacing: gap,
                  runSpacing: gap,
                  children: [
                    SizedBox(
                      width: tileW,
                      child: UiMetricTile(
                        tileId: 'compute-balance',
                        appId: 'usage',
                        title: 'Balance',
                        value: computeDollars(summary.balanceMicros),
                        statusLabel: summary.balanceMicros > 0
                            ? 'Active'
                            : 'Empty',
                        statusTone: summary.balanceMicros > 0
                            ? TagTone.done
                            : TagTone.neutral,
                      ),
                    ),
                    SizedBox(
                      width: tileW,
                      child: UiMetricTile(
                        tileId: 'compute-spent',
                        appId: 'usage',
                        title: 'Spent · last 30 days',
                        value: computeDollars(summary.spentMicros),
                        sparkline: spark,
                        statusLabel: '${summary.rows.length} groups',
                        statusTone: TagTone.accent,
                      ),
                    ),
                  ],
                );
              },
            ),
          if (summary != null &&
              _accountingCounts(
                summary.pendingCount,
                summary.unpricedCount,
                summary.unknownCount,
              ).isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 10),
              child: Text(
                _accountingCounts(
                  summary.pendingCount,
                  summary.unpricedCount,
                  summary.unknownCount,
                ),
                style: UiType.tabularStyle(12, color: c.textMuted),
              ),
            ),
          if (summary?.knownListPriceMicros case final int value)
            Padding(
              padding: const EdgeInsets.only(top: 4),
              child: Text(
                'Known list price ${computeDollars(value)}',
                style: UiType.tabularStyle(12, color: c.textMuted),
              ),
            ),
        ],
      ),
    );
  }

  Widget _groupingRow(BuildContext context, UiColors c) => Padding(
    padding: const EdgeInsets.fromLTRB(20, 0, 20, 12),
    child: Wrap(
      spacing: 8,
      runSpacing: 8,
      children: [
        for (final group in const [
          ['origin', 'Origin'],
          ['app', 'App'],
          ['synapse', 'Synapse'],
          ['neuron', 'Neuron'],
          ['kind', 'Kind'],
        ])
          InkWell(
            key: Key('compute-group-${group[0]}'),
            borderRadius: BorderRadius.circular(UiRadius.pill),
            onTap: () {
              if (_grouping == group[0]) return;
              setState(() => _grouping = group[0]);
              unawaited(_load());
            },
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
              decoration: BoxDecoration(
                color: _grouping == group[0] ? c.accentTint : c.surfaceCard,
                borderRadius: BorderRadius.circular(UiRadius.pill),
                border: Border.all(
                  color: _grouping == group[0]
                      ? c.accent.withValues(alpha: 0.45)
                      : c.borderHairline,
                ),
              ),
              child: Text(
                group[1],
                style: UiType.textStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: _grouping == group[0] ? c.accent : c.textMuted,
                ),
              ),
            ),
          ),
      ],
    ),
  );

  Widget _breakdown(BuildContext context, UiColors c) {
    final summary = _summary;
    if (summary == null) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 4, 20, 20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Spend by $_grouping',
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 10),
          Container(
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(UiRadius.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: summary.rows.isEmpty
                ? Padding(
                    padding: const EdgeInsets.all(18),
                    child: Text(
                      'No usage recorded yet.',
                      style: UiType.textStyle(13.5, color: c.textMuted),
                    ),
                  )
                : Column(
                    children: [
                      for (var i = 0; i < summary.rows.length; i++) ...[
                        if (i > 0)
                          Container(height: 1, color: c.borderHairline),
                        Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 14,
                            vertical: 11,
                          ),
                          child: Row(
                            children: [
                              Expanded(
                                child: Text(
                                  summary.rows[i].key,
                                  maxLines: 2,
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    13,
                                    weight: FontWeight.w500,
                                    color: c.textStrong,
                                  ),
                                ),
                              ),
                              const SizedBox(width: 10),
                              Text(
                                '${summary.rows[i].count} calls',
                                style: UiType.tabularStyle(
                                  12.5,
                                  color: c.textMuted,
                                ),
                              ),
                              const SizedBox(width: 14),
                              Text(
                                computeDollars(summary.rows[i].micros),
                                style: UiType.tabularStyle(
                                  13,
                                  weight: FontWeight.w600,
                                  color: c.textStrong,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ],
                  ),
          ),
        ],
      ),
    );
  }

  Widget _enclaveAttestationCard(BuildContext context, UiColors c) {
    final proof = _summary?.enclaveAttestation;
    if (proof == null) return const SizedBox.shrink();
    final shortRoot = proof.dmVerityRootHash.length > 16
        ? '${proof.dmVerityRootHash.substring(0, 16)}…'
        : proof.dmVerityRootHash;
    final hasHardwareTee =
        proof.cpuTeeKind.isNotEmpty && proof.gpuTeeKind.isNotEmpty;
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 0, 20, 14),
      child: Container(
        key: const ValueKey('verified-enclave-receipt-card'),
        padding: const EdgeInsets.all(14),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(UiRadius.card),
          border: Border.all(color: c.borderHairline),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Icon(LucideIcons.shieldCheck, size: 16, color: c.done),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    proof.activeExecutionTier,
                    key: const ValueKey('verified-enclave-tier-title'),
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                UiMixButton.preset(
                  key: const ValueKey('copy-enclave-quote-json'),
                  label: 'Copy Quote JSON',
                  style: UiMixButtonStyle.ghost,
                  compact: true,
                  allowEllipsis: false,
                  onPressed: () => Clipboard.setData(
                    ClipboardData(text: proof.rawQuoteJson),
                  ),
                ),
              ],
            ),
            if (hasHardwareTee) ...[
              const SizedBox(height: 4),
              Text(
                '${proof.cpuTeeKind} + ${proof.gpuTeeKind} · Operator Blind',
                style: UiType.textStyle(12.5, color: c.textMuted),
              ),
            ],
            if (shortRoot.isNotEmpty) ...[
              const SizedBox(height: 2),
              Text(
                'Verified UKI Root $shortRoot · ${proof.verifiedAtUtc}',
                style: UiType.tabularStyle(12, color: c.textMuted),
              ),
            ],
          ],
        ),
      ),
    );
  }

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
].join(' · ');
