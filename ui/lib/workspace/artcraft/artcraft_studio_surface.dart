import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'artcraft_embed_stub.dart'
    if (dart.library.js_interop) 'artcraft_embed_web.dart'
    if (dart.library.io) 'artcraft_embed_io.dart';

typedef ArtCraftStateLoader = Future<Map<String, dynamic>?> Function(
  String brainId,
  String studioId,
);

class ArtCraftStudioSurface extends StatefulWidget {
  const ArtCraftStudioSurface({
    super.key,
    required this.session,
    required this.appId,
    this.documentPath,
    this.stateLoader,
    this.refreshInterval = const Duration(seconds: 5),
  });

  final BrainSessionController session;
  final String appId;
  final String? documentPath;
  final ArtCraftStateLoader? stateLoader;
  final Duration? refreshInterval;

  @override
  State<ArtCraftStudioSurface> createState() => _ArtCraftStudioSurfaceState();
}

class _ArtCraftStudioSurfaceState extends State<ArtCraftStudioSurface> {
  Map<String, dynamic>? _state;
  bool _loading = true;
  String? _error;
  Timer? _refreshTimer;
  int _reloadNonce = 0;

  String get _studioId {
    var norm = widget.appId.trim().toLowerCase();
    if (norm.startsWith('app.')) {
      norm = norm.substring('app.'.length);
    }
    if (norm.startsWith('artcraft:')) {
      norm = norm.substring('artcraft:'.length);
    } else if (norm.startsWith('artcraft/')) {
      norm = norm.substring('artcraft/'.length);
    }
    if (norm == 'videocraft') return 'filmcraft';
    return norm;
  }

  String get _origin => resolveHttpOrigin(widget.session.client?.baseUri);

  String get _embedUrl {
    final doc = widget.documentPath?.trim();
    final raw = (doc != null && doc.isNotEmpty)
        ? '/artcraft/$_studioId/index.html?doc=${Uri.encodeQueryComponent(doc)}'
        : '/artcraft/$_studioId/index.html';
    return resolveArtCraftWebUrl(
      raw,
      hint: _studioId,
      isWeb: kIsWeb,
      baseUri: widget.session.client?.baseUri,
      uiBaseOrigin: _origin,
    );
  }

  @override
  void initState() {
    super.initState();
    unawaited(_loadState());
    final interval = widget.refreshInterval;
    if (interval != null && interval > Duration.zero) {
      _refreshTimer = Timer.periodic(interval, (_) {
        unawaited(_loadState(silent: true));
      });
    }
  }

  @override
  void didUpdateWidget(covariant ArtCraftStudioSurface oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.appId != widget.appId ||
        oldWidget.documentPath != widget.documentPath ||
        oldWidget.session.brainId != widget.session.brainId) {
      unawaited(_loadState());
    }
  }

  @override
  void dispose() {
    _refreshTimer?.cancel();
    super.dispose();
  }

  Future<void> _loadState({bool silent = false}) async {
    if (!silent && mounted) {
      setState(() {
        _loading = true;
        _error = null;
      });
    }
    try {
      final brainId = widget.session.brainId;
      final Map<String, dynamic>? loaded;
      if (widget.stateLoader != null) {
        loaded = await widget.stateLoader!(brainId, _studioId);
      } else {
        final uri = Uri.parse(
          '$_origin/brains/${Uri.encodeComponent(brainId)}/studios/${Uri.encodeComponent(_studioId)}/state',
        );
        final response = await http.get(uri);
        if (response.statusCode >= 200 && response.statusCode < 300) {
          final decoded = jsonDecode(response.body);
          loaded = decoded is Map
              ? Map<String, dynamic>.from(decoded)
              : const <String, dynamic>{};
        } else {
          throw StateError('HTTP ${response.statusCode}');
        }
      }
      if (!mounted) return;
      setState(() {
        _state = loaded;
        _loading = false;
        _error = null;
      });
    } catch (err) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _error = '$err';
      });
    }
  }

  void _handleReload() {
    setState(() => _reloadNonce++);
    unawaited(_loadState());
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    final revision = _state?['revision'];
    final docPath =
        widget.documentPath ?? _state?['documentPath']?.toString() ?? '';

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: colors.surfaceContainerLow,
            border: Border(
              bottom: BorderSide(color: colors.outlineVariant),
            ),
          ),
          child: Row(
            children: [
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                decoration: BoxDecoration(
                  color: colors.primaryContainer,
                  borderRadius: BorderRadius.circular(6),
                ),
                child: Text(
                  _studioId,
                  style: theme.textTheme.labelMedium?.copyWith(
                    color: colors.onPrimaryContainer,
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ),
              if (docPath.isNotEmpty) ...[
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    docPath,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: colors.onSurfaceVariant,
                    ),
                  ),
                ),
              ] else
                const Spacer(),
              if (revision != null) ...[
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 2,
                  ),
                  decoration: BoxDecoration(
                    color: colors.secondaryContainer,
                    borderRadius: BorderRadius.circular(999),
                  ),
                  child: Text(
                    'rev $revision',
                    style: theme.textTheme.labelSmall?.copyWith(
                      color: colors.onSecondaryContainer,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
              ],
              IconButton(
                tooltip: 'Reload studio',
                icon: const Icon(Icons.refresh, size: 18),
                onPressed: _handleReload,
              ),
            ],
          ),
        ),
        Expanded(
          child: KeyedSubtree(
            key: ValueKey('artcraft:$_studioId:$_reloadNonce'),
            child: buildArtCraftEmbed(
              studioId: _studioId,
              embedUrl: _embedUrl,
              studioState: _state,
              loading: _loading,
              error: _error,
              onReload: _handleReload,
            ),
          ),
        ),
      ],
    );
  }
}
