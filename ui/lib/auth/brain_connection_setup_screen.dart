import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

typedef LanScannerCallback = Future<List<DiscoveredLanBrain>> Function();

final class BrainConnectionSetupScreen extends StatefulWidget {
  const BrainConnectionSetupScreen({
    super.key,
    required this.onConnectTarget,
    this.onCancel,
    this.initialTarget = '',
    this.cloudUrl = SovereignPeerInvite.defaultCloudUrl,
    this.scanLanPeers = scanLanMeshBeacons,
  });

  final void Function(Uri targetUri, {SovereignPeerInvite? invite})
  onConnectTarget;
  final VoidCallback? onCancel;
  final String initialTarget;
  final String cloudUrl;
  final LanScannerCallback scanLanPeers;

  @override
  State<BrainConnectionSetupScreen> createState() =>
      _BrainConnectionSetupScreenState();
}

final class _BrainConnectionSetupScreenState
    extends State<BrainConnectionSetupScreen> {
  late final TextEditingController _input = TextEditingController(
    text: widget.initialTarget,
  );
  List<DiscoveredLanBrain> _lanPeers = const [];
  bool _scanning = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_scanLan());
  }

  @override
  void dispose() {
    _input.dispose();
    super.dispose();
  }

  Future<void> _scanLan() async {
    if (_scanning) return;
    setState(() {
      _scanning = true;
      _error = null;
    });
    try {
      final peers = await widget.scanLanPeers();
      if (!mounted) return;
      setState(() {
        _lanPeers = peers;
        _scanning = false;
      });
    } on Object {
      if (!mounted) return;
      setState(() => _scanning = false);
    }
  }

  void _connectCloud() {
    final uri = Uri.tryParse(widget.cloudUrl);
    if (uri == null || uri.host.isEmpty) {
      setState(() => _error = 'Invalid IntoChat Cloud address.');
      return;
    }
    widget.onConnectTarget(uri);
  }

  void _submitCustomOrInvite() {
    final raw = _input.text.trim();
    if (raw.isEmpty) {
      setState(
        () => _error = 'Paste a Sovereign Mesh invite (intochat://peer/v1?…) or enter a Brain URL.',
      );
      return;
    }
    if (raw.startsWith(SovereignPeerInvite.schemePrefix)) {
      final invite = SovereignPeerInvite.tryParse(raw);
      final target = invite?.resolvePrimaryUiBaseUri();
      if (invite == null || target == null) {
        setState(
          () => _error = 'Could not verify Sovereign Mesh invite URI. Generate a fresh invite in Settings → Devices.',
        );
        return;
      }
      widget.onConnectTarget(target, invite: invite);
      return;
    }
    final normalized = (raw.startsWith('http://') || raw.startsWith('https://'))
        ? raw
        : 'https://$raw';
    final uri = Uri.tryParse(normalized);
    if (uri == null || uri.host.isEmpty) {
      setState(() => _error = 'Enter a valid https:// or http:// Brain URL.');
      return;
    }
    widget.onConnectTarget(uri);
  }

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    return Scaffold(
      backgroundColor: colors.page,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 28),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 480),
              child: Container(
                padding: const EdgeInsets.all(24),
                decoration: BoxDecoration(
                  color: colors.surfaceCard,
                  borderRadius: BorderRadius.circular(tokens.panel),
                  border: Border.all(color: colors.borderHairline),
                  boxShadow: UiShadows.lg(colors),
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _buildHeader(type, tokens),
                    const SizedBox(height: 24),
                    Text('CONNECT YOUR BRAIN', style: type.menuLabel),
                    const SizedBox(height: 6),
                    Text('Choose where your Brain runs', style: type.heading),
                    const SizedBox(height: 8),
                    Text(
                      'Connect to IntoChat Cloud or pair directly with your PC or Sovereign OS node over the zero-trust Mesh.',
                      style: type.bodyMuted,
                    ),
                    const SizedBox(height: 20),
                    UiMixButton.preset(
                      key: const Key('brain-setup-connect-cloud'),
                      label: 'Continue with IntoChat Cloud',
                      onPressed: _connectCloud,
                      fullWidth: true,
                    ),
                    const SizedBox(height: 20),
                    _buildLanSection(colors, type, tokens),
                    const SizedBox(height: 20),
                    UiMixField(
                      key: const Key('brain-setup-input'),
                      label: 'Sovereign Mesh invite or Brain URL',
                      controller: _input,
                      autocorrect: false,
                      helper: 'Paste intochat://peer/v1?… from your PC or enter https://host:7443',
                      error: _error,
                      textInputAction: TextInputAction.done,
                      onChanged: (_) {
                        if (_error != null) setState(() => _error = null);
                      },
                      onSubmitted: (_) => _submitCustomOrInvite(),
                    ),
                    const SizedBox(height: 14),
                    UiMixButton.preset(
                      key: const Key('brain-setup-submit'),
                      label: 'Pair & connect',
                      style: UiMixButtonStyle.secondary,
                      onPressed: _submitCustomOrInvite,
                      fullWidth: true,
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildHeader(UiTypeSet type, UiTokens tokens) => Row(
    mainAxisAlignment: MainAxisAlignment.spaceBetween,
    children: [
      Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          ClipRRect(
            borderRadius: BorderRadius.circular(tokens.xs),
            child: SvgPicture.asset(
              'assets/brand/ic-mark.svg',
              width: 26,
              height: 26,
              semanticsLabel: 'IntoChat mark',
            ),
          ),
          const SizedBox(width: 10),
          Text('IntoChat', style: type.title),
        ],
      ),
      if (widget.onCancel != null)
        UiMixButton.preset(
          key: const Key('brain-setup-cancel'),
          label: 'Back',
          style: UiMixButtonStyle.link,
          onPressed: widget.onCancel,
        ),
    ],
  );

  Widget _buildLanSection(UiColors colors, UiTypeSet type, UiTokens tokens) =>
      Container(
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(
          color: colors.surfaceSunk,
          borderRadius: BorderRadius.circular(tokens.radiusSmall),
          border: Border.all(color: colors.borderHairline),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    _scanning
                        ? 'Scanning Wi-Fi Mesh…'
                        : 'Nearby Brains on Wi-Fi (${_lanPeers.length})',
                    style: type.menuLabel,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
                const SizedBox(width: 8),
                UiMixButton.preset(
                  key: const Key('brain-setup-scan-lan'),
                  label: _scanning ? 'Scanning…' : 'Scan Wi-Fi',
                  style: UiMixButtonStyle.link,
                  onPressed: _scanning ? null : _scanLan,
                ),
              ],
            ),
            if (_lanPeers.isEmpty && !_scanning)
              Padding(
                padding: const EdgeInsets.only(top: 4),
                child: Text(
                  'No signed LAN beacons detected yet. Make sure your PC is on the same Wi-Fi.',
                  style: type.bodyMuted,
                ),
              ),
            for (final peer in _lanPeers)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: OutlinedButton(
                  key: Key('brain-setup-lan-${peer.brainId}'),
                  onPressed: () =>
                      widget.onConnectTarget(peer.toHttpKernelUri()),
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    children: [
                      Flexible(
                        child: Text(
                          '${peer.hostName} (${peer.brainId})',
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                      Text(peer.address, style: type.bodyMuted),
                    ],
                  ),
                ),
              ),
          ],
        ),
      );
}
