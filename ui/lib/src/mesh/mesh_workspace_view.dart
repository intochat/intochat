import 'dart:async';

import 'package:flutter/material.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import 'knowledge_pack_browser.dart';
import 'mesh_models.dart';
import 'mesh_offline_outbox.dart';
import 'mesh_pairing_panel.dart';
import 'mesh_workspace_client.dart';

final class MeshWorkspaceView extends StatefulWidget {
  const MeshWorkspaceView({
    super.key,
    required this.apiBaseUrl,
    required this.localBrainId,
    this.client,
    this.outbox,
    this.initialPairingCode,
  });

  final String apiBaseUrl;
  final MeshBrainId localBrainId;
  final MeshWorkspaceClient? client;
  final MeshOfflineOutbox? outbox;
  final String? initialPairingCode;

  @override
  State<MeshWorkspaceView> createState() => _MeshWorkspaceViewState();
}

final class _MeshWorkspaceViewState extends State<MeshWorkspaceView> {
  late final MeshWorkspaceClient _client;
  late final bool _ownsClient;
  late final MeshOfflineOutbox _outbox;

  List<MeshPeerSummary> _peers = const <MeshPeerSummary>[];
  List<KnowledgePackSummary> _packs = const <KnowledgePackSummary>[];
  String? _statusMessage;
  bool _loading = false;

  String get _pairingCode =>
      widget.initialPairingCode ?? 'INTO-${widget.localBrainId.shortLabel}';

  @override
  void initState() {
    super.initState();
    _ownsClient = widget.client == null;
    _client =
        widget.client ?? MeshWorkspaceClient(apiBaseUrl: widget.apiBaseUrl);
    _outbox = widget.outbox ?? MeshOfflineOutbox();
    unawaited(_refreshAll());
  }

  @override
  void dispose() {
    if (_ownsClient) {
      _client.dispose();
    }
    super.dispose();
  }

  Future<void> _refreshAll() async {
    if (!mounted) return;
    setState(() => _loading = true);
    try {
      final results = await Future.wait<Object>(<Future<Object>>[
        _client.fetchLanPeers(),
        _client.searchKnowledgePacks(),
        _client.fetchOutbox(),
      ]);
      final peers = results[0] as List<MeshPeerSummary>;
      final packs = results[1] as List<KnowledgePackSummary>;
      final remoteOutbox = results[2] as List<OfflineMutationEntry>;
      for (final entry in remoteOutbox) {
        _outbox.enqueue(entry);
      }
      if (!mounted) return;
      setState(() {
        _peers = peers;
        _packs = packs;
        _loading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _statusMessage = 'Mesh endpoint offline; queued mutations stay local.';
      });
    }
  }

  Future<void> _handlePair(MeshPairingTransport transport) async {
    final ok = await _safeCall(
      () => _client.pairPeer(pairingCode: _pairingCode, transport: transport),
    );
    if (!ok) {
      _enqueueOffline('pair:${transport.name}', '{"code":"$_pairingCode"}');
      return;
    }
    if (!mounted) return;
    setState(() => _statusMessage = 'Pairing initiated via ${transport.name}.');
    await _refreshAll();
  }

  Future<void> _handleToggleMount(KnowledgePackSummary pack, bool mount) async {
    final ok = await _safeCall(
      () => _client.setPackMounted(cid: pack.cid, mount: mount),
    );
    if (!ok) {
      _enqueueOffline(
        mount ? 'pack.mount' : 'pack.unmount',
        '{"cid":"${pack.cid.value}"}',
      );
      return;
    }
    if (!mounted) return;
    setState(() {
      _packs = _packs
          .map(
            (item) =>
                item.cid == pack.cid ? item.copyWith(isMounted: mount) : item,
          )
          .toList(growable: false);
      _statusMessage = mount
          ? 'Mounted ${pack.name}.'
          : 'Unmounted ${pack.name}.';
    });
  }

  Future<void> _handleFlushOutbox() async {
    final result = await _outbox.flush(
      (entry) => _safeCall(() => _client.retryOutboxMutation(entry)),
    );
    if (!mounted) return;
    setState(() {
      _statusMessage =
          'Flushed ${result.flushedCount} mutations (${result.remainingCount} remaining).';
    });
  }

  void _enqueueOffline(String operation, String payloadJson) {
    final now = DateTime.now().toUtc();
    _outbox.enqueue(
      OfflineMutationEntry(
        mutationId: '${now.microsecondsSinceEpoch}-$operation',
        brainId: widget.localBrainId,
        operation: operation,
        payloadJson: payloadJson,
        enqueuedAtUtc: now,
      ),
    );
    if (!mounted) return;
    setState(() => _statusMessage = 'Queued $operation in offline outbox.');
  }

  Future<bool> _safeCall(Future<bool> Function() action) async {
    try {
      return await action();
    } catch (_) {
      return false;
    }
  }

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return DefaultTabController(
      length: 3,
      child: Container(
        color: colors.page,
        child: Column(
          children: [
            _buildHeader(colors, tokens),
            if (_statusMessage != null) _buildStatusStrip(colors, tokens),
            Expanded(child: _buildTabViews(colors, tokens)),
          ],
        ),
      ),
    );
  }

  Widget _buildHeader(UiColors colors, UiTokens tokens) => Container(
    padding: EdgeInsets.fromLTRB(tokens.p16, tokens.p12, tokens.p16, 0),
    decoration: BoxDecoration(
      color: colors.surface,
      border: Border(bottom: BorderSide(color: colors.hairline)),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Icon(Icons.hub_outlined, color: colors.accent, size: tokens.p20),
            SizedBox(width: tokens.p8),
            Expanded(
              child: Text(
                'Sovereign Mesh',
                style: TextStyle(
                  color: colors.strong,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ),
            IconButton(
              onPressed: _loading ? null : () => unawaited(_refreshAll()),
              icon: Icon(Icons.refresh, color: colors.muted, size: tokens.p20),
              tooltip: 'Refresh mesh state',
            ),
          ],
        ),
        TabBar(
          labelColor: colors.strong,
          unselectedLabelColor: colors.muted,
          indicatorColor: colors.accent,
          tabs: <Widget>[
            const Tab(text: 'Peers'),
            const Tab(text: 'Knowledge Packs'),
            Tab(text: 'Outbox (${_outbox.length})'),
          ],
        ),
      ],
    ),
  );

  Widget _buildStatusStrip(UiColors colors, UiTokens tokens) => Container(
    width: double.infinity,
    padding: EdgeInsets.symmetric(horizontal: tokens.p16, vertical: tokens.p8),
    color: colors.recessed,
    child: Text(
      _statusMessage!,
      style: TextStyle(color: colors.body, fontSize: tokens.p12),
    ),
  );

  Widget _buildTabViews(UiColors colors, UiTokens tokens) => TabBarView(
    children: <Widget>[
      SingleChildScrollView(
        padding: EdgeInsets.all(tokens.p16),
        child: MeshPairingPanel(
          localBrainId: widget.localBrainId,
          pairingCode: _pairingCode,
          peers: _peers,
          onPairViaQr: () => unawaited(_handlePair(MeshPairingTransport.qr)),
          onDiscoverMdns: () => unawaited(_refreshAll()),
          onRecoverIdentity: () =>
              unawaited(_handlePair(MeshPairingTransport.recoverySeed)),
        ),
      ),
      SingleChildScrollView(
        padding: EdgeInsets.all(tokens.p16),
        child: KnowledgePackBrowser(
          packs: _packs,
          onToggleMount: (pack, mount) =>
              unawaited(_handleToggleMount(pack, mount)),
        ),
      ),
      SingleChildScrollView(
        padding: EdgeInsets.all(tokens.p16),
        child: _buildOutboxPanel(colors, tokens),
      ),
    ],
  );

  Widget _buildOutboxPanel(UiColors colors, UiTokens tokens) => Container(
    padding: EdgeInsets.all(tokens.cardPad),
    decoration: BoxDecoration(
      color: colors.surface,
      borderRadius: BorderRadius.circular(tokens.card),
      border: Border.all(color: colors.hairline),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Row(
          children: [
            Expanded(
              child: Text(
                'Offline Outbox (${_outbox.length})',
                style: TextStyle(
                  color: colors.strong,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ),
            OutlinedButton(
              onPressed: _outbox.isEmpty
                  ? null
                  : () => unawaited(_handleFlushOutbox()),
              child: const Text('Flush Outbox'),
            ),
          ],
        ),
        SizedBox(height: tokens.p12),
        if (_outbox.isEmpty)
          Text(
            'No pending offline mutations.',
            style: TextStyle(color: colors.muted),
          )
        else
          for (final entry in _outbox.pending)
            Padding(
              padding: EdgeInsets.only(bottom: tokens.p8),
              child: Text(
                '${entry.operation} (${entry.mutationId})',
                style: TextStyle(color: colors.body, fontSize: tokens.p12),
              ),
            ),
      ],
    ),
  );
}
