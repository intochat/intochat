import 'package:flutter/material.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import 'mesh_models.dart';

final class MeshPairingPanel extends StatelessWidget {
  const MeshPairingPanel({
    super.key,
    required this.localBrainId,
    required this.pairingCode,
    required this.peers,
    this.onPairViaQr,
    this.onDiscoverMdns,
    this.onRecoverIdentity,
    this.onSelectPeer,
  });

  final MeshBrainId localBrainId;
  final String pairingCode;
  final List<MeshPeerSummary> peers;
  final VoidCallback? onPairViaQr;
  final VoidCallback? onDiscoverMdns;
  final VoidCallback? onRecoverIdentity;
  final ValueChanged<MeshPeerSummary>? onSelectPeer;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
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
          _buildHeader(colors, tokens),
          SizedBox(height: tokens.p12),
          _buildPairingCard(colors, tokens),
          SizedBox(height: tokens.p12),
          _buildActions(colors, tokens),
          SizedBox(height: tokens.p16),
          _buildPeerSection(colors, tokens),
        ],
      ),
    );
  }

  Widget _buildHeader(UiColors colors, UiTokens tokens) => Row(
    children: [
      Icon(Icons.hub_outlined, color: colors.accent, size: tokens.p20),
      SizedBox(width: tokens.p8),
      Expanded(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'Peer Pairing & Recovery Center',
              style: TextStyle(
                color: colors.strong,
                fontWeight: FontWeight.w600,
              ),
            ),
            Text(
              'Brain ${localBrainId.shortLabel}',
              style: TextStyle(color: colors.muted, fontSize: tokens.p12),
            ),
          ],
        ),
      ),
    ],
  );

  Widget _buildPairingCard(UiColors colors, UiTokens tokens) => Container(
    width: double.infinity,
    padding: EdgeInsets.all(tokens.p12),
    decoration: BoxDecoration(
      color: colors.recessed,
      borderRadius: BorderRadius.circular(tokens.sm),
      border: Border.all(color: colors.hairline),
    ),
    child: Row(
      children: [
        Icon(Icons.qr_code_2, color: colors.ink, size: tokens.p32),
        SizedBox(width: tokens.p12),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'QR / mDNS Pairing Code',
                style: TextStyle(color: colors.muted, fontSize: tokens.p12),
              ),
              SizedBox(height: tokens.p2),
              SelectableText(
                pairingCode,
                style: TextStyle(
                  color: colors.strong,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
          ),
        ),
      ],
    ),
  );

  Widget _buildActions(UiColors colors, UiTokens tokens) => Wrap(
    spacing: tokens.p8,
    runSpacing: tokens.p8,
    children: [
      _buildActionButton(
        colors: colors,
        tokens: tokens,
        icon: Icons.qr_code_scanner,
        label: 'Pair QR',
        onPressed: onPairViaQr,
      ),
      _buildActionButton(
        colors: colors,
        tokens: tokens,
        icon: Icons.wifi_tethering,
        label: 'Scan mDNS',
        onPressed: onDiscoverMdns,
      ),
      _buildActionButton(
        colors: colors,
        tokens: tokens,
        icon: Icons.shield_outlined,
        label: 'Recover Key',
        onPressed: onRecoverIdentity,
      ),
    ],
  );

  Widget _buildActionButton({
    required UiColors colors,
    required UiTokens tokens,
    required IconData icon,
    required String label,
    required VoidCallback? onPressed,
  }) => OutlinedButton.icon(
    onPressed: onPressed,
    icon: Icon(icon, size: tokens.p16, color: colors.accent),
    label: Text(label, style: TextStyle(color: colors.strong)),
    style: OutlinedButton.styleFrom(
      side: BorderSide(color: colors.accentBorder),
      backgroundColor: colors.accentTint,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(tokens.button),
      ),
    ),
  );

  Widget _buildPeerSection(UiColors colors, UiTokens tokens) {
    if (peers.isEmpty) {
      return Text(
        'No paired peers yet.',
        style: TextStyle(color: colors.muted),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'Paired Peers (${peers.length})',
          style: TextStyle(
            color: colors.body,
            fontWeight: FontWeight.w600,
            fontSize: tokens.p12,
          ),
        ),
        SizedBox(height: tokens.p8),
        for (final peer in peers) _buildPeerRow(peer, colors, tokens),
      ],
    );
  }

  Widget _buildPeerRow(
    MeshPeerSummary peer,
    UiColors colors,
    UiTokens tokens,
  ) => InkWell(
    onTap: onSelectPeer == null ? null : () => onSelectPeer!(peer),
    borderRadius: BorderRadius.circular(tokens.sm),
    child: Padding(
      padding: EdgeInsets.symmetric(vertical: tokens.p6, horizontal: tokens.p8),
      child: Row(
        children: [
          Icon(
            Icons.circle,
            size: tokens.p8,
            color: peer.isOnline ? colors.done : colors.muted,
          ),
          SizedBox(width: tokens.p8),
          Expanded(
            child: Text(
              peer.displayName,
              style: TextStyle(color: colors.strong),
            ),
          ),
          Text(
            peer.transport.name.toUpperCase(),
            style: TextStyle(color: colors.muted, fontSize: tokens.p12),
          ),
        ],
      ),
    ),
  );
}
