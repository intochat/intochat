part of 'compute_usage_panel.dart';

extension _ComputeUsagePanelSections on _ComputeUsagePanelState {
  Widget _overview(BuildContext context, UiColors c) {
    final summary = _summary;
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 14, 20, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Brain account Â· ${widget.workspaceName}',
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
                    'Loading computeâ€¦',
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
                        title: 'Spent Â· last 30 days',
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
              _rebuild(() => _grouping = group[0]);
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
        ? '${proof.dmVerityRootHash.substring(0, 16)}â€¦'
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
                '${proof.cpuTeeKind} + ${proof.gpuTeeKind} Â· Operator Blind',
                style: UiType.textStyle(12.5, color: c.textMuted),
              ),
            ],
            if (shortRoot.isNotEmpty) ...[
              const SizedBox(height: 2),
              Text(
                'Verified UKI Root $shortRoot Â· ${proof.verifiedAtUtc}',
                style: UiType.tabularStyle(12, color: c.textMuted),
              ),
            ],
          ],
        ),
      ),
    );
  }

}
