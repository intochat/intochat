import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/colors/ui_colors.dart';

class LanPeersPanel extends StatefulWidget {
  const LanPeersPanel({super.key, required this.apiBaseUrl});

  final String apiBaseUrl;

  @override
  State<LanPeersPanel> createState() => _LanPeersPanelState();
}

class _LanPeersPanelState extends State<LanPeersPanel> {
  List<Map<String, dynamic>> _peers = const [];
  bool _loading = true;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_refresh());
  }

  Future<void> _refresh() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final res = await http.get(
        Uri.parse('${widget.apiBaseUrl}/api/mesh/lan-peers'),
      );
      if (res.statusCode == 200 && mounted) {
        final data = jsonDecode(res.body) as Map<String, dynamic>;
        final peers = (data['peers'] as List<dynamic>? ?? const [])
            .whereType<Map<String, dynamic>>()
            .toList(growable: false);
        setState(() {
          _peers = peers;
          _loading = false;
        });
      } else if (mounted) {
        setState(() {
          _error = 'HTTP ${res.statusCode}';
          _loading = false;
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = '$e';
          _loading = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.radar, size: 18, color: c.accent),
              const SizedBox(width: 8),
              Text(
                'Nearby LAN Brains',
                style: TextStyle(
                  color: c.strong,
                  fontSize: 15,
                  fontWeight: FontWeight.w600,
                ),
              ),
              const Spacer(),
              IconButton(
                tooltip: 'Refresh',
                icon: Icon(LucideIcons.refreshCw, size: 15, color: c.muted),
                onPressed: () => unawaited(_refresh()),
              ),
            ],
          ),
          const SizedBox(height: 10),
          if (_loading)
            const Padding(
              padding: EdgeInsets.all(24),
              child: Center(child: CircularProgressIndicator()),
            )
          else if (_error != null)
            Text(_error!, style: TextStyle(color: c.error, fontSize: 12.5))
          else if (_peers.isEmpty)
            Text(
              'No nearby IntoChat brains discovered on Wi-Fi yet (UDP :41973).',
              style: TextStyle(color: c.muted, fontSize: 12.5),
            )
          else
            for (final p in _peers)
              ListTile(
                dense: true,
                leading: Icon(LucideIcons.laptop, size: 16, color: c.accent),
                title: Text(
                  (p['hostName'] as String?) ?? (p['brainId'] as String? ?? ''),
                  style: TextStyle(color: c.strong, fontSize: 13),
                ),
                subtitle: Text(
                  '${p['address']}:${p['meshPort']}',
                  style: TextStyle(color: c.muted, fontSize: 11.5),
                ),
              ),
        ],
      ),
    );
  }
}
