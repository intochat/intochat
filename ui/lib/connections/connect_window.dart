import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'windows_storage_setup.dart';

part 'connect_window_view.dart';

String connectionStatus(Object? status) => switch (status) {
  'Connected' => 'Connected',
  'Expired' => 'Expired',
  'Failing' => 'Failing',
  'Disconnected' => 'Disconnected',
  _ => 'Unavailable',
};

typedef OpenUrl = Future<void> Function(Uri url);

typedef ConnectionsRequest = Future<Object?> Function(
  String path, {
  Map<String, Object?>? body,
});

String? connectWindowConnectionId(Map<String, dynamic> action) =>
    switch (action['connection']) {
      final String id when _connectionIdPattern.hasMatch(id) => id,
      _ => action['connector'] as String?,
    };

final _connectionIdPattern = RegExp(r'^[a-z0-9][a-z0-9_-]{0,127}$');

class ConnectWindow extends StatefulWidget {
  const ConnectWindow({
    super.key,
    required this.request,
    this.connectorRequest,
    this.windowsRequest,
    this.initialConnectorId,
    this.initialConnectionId,
    this.onOpen,
  });

  final ConnectionsRequest request;
  final ConnectionsRequest? connectorRequest;
  final ConnectionsRequest? windowsRequest;
  final String? initialConnectorId;
  final String? initialConnectionId;
  final Future<void> Function(Uri url)? onOpen;

  @override
  State<ConnectWindow> createState() => _ConnectWindowState();
}

class _ConnectWindowState extends State<ConnectWindow> {
  final _connectionId = TextEditingController();
  final _value = TextEditingController();
  List<Map<String, dynamic>> connections = [];
  List<Map<String, dynamic>> connectors = [];
  String? source;
  String? authMethod;

  List<String> get authMethods => [
    for (final row in connectors.where((c) => c['id'] == source))
      ...List<String>.from(row['authMethods'] as List? ?? []),
  ];
  bool get usesOAuth => authMethod?.contains('oauth') ?? false;
  String? error;
  String? notice;
  bool busy = false;
  bool loaded = false;
  int generation = 0;

  @override
  void initState() {
    super.initState();
    _connectionId.text = widget.initialConnectionId ?? '';
    unawaited(load());
  }

  @override
  void dispose() {
    _connectionId.dispose();
    _value.dispose();
    super.dispose();
  }

  Future<void> load() async {
    final ticket = ++generation;
    setState(() => busy = true);
    try {
      final result = await widget.request('');
      final offered = await widget.connectorRequest?.call('');
      if (!mounted || ticket != generation) return;
      setState(() {
        connections = [
          for (final item in (result as List? ?? const []))
            Map<String, dynamic>.from(item as Map),
        ];
        connectors = [
          for (final item in offered as List? ?? [])
            Map<String, dynamic>.from(item as Map),
        ];
        if (!connectors.any((c) => c['id'] == source)) {
          source = connectors.any((c) => c['id'] == widget.initialConnectorId)
              ? widget.initialConnectorId
              : connectors.isEmpty
              ? null
              : '${connectors.first['id']}';
        }
        if (!authMethods.contains(authMethod)) {
          authMethod = authMethods.firstOrNull;
        }
        loaded = true;
        error = null;
      });
    } catch (failure) {
      if (mounted && ticket == generation) {
        setState(() => error = 'Connections are unavailable. $failure');
      }
    } finally {
      if (mounted && ticket == generation) setState(() => busy = false);
    }
  }

  Future<void> connect() async {
    if (source == null ||
        authMethod == null ||
        _connectionId.text.trim().isEmpty ||
        _value.text.isEmpty) {
      setState(() => error = 'Provide a connection name and a value.');
      return;
    }
    final ticket = ++generation;
    setState(() {
      busy = true;
      notice = null;
      error = null;
    });
    final secret = _value.text;
    _value.clear();
    try {
      final result = await widget.request(
        '${Uri.encodeComponent(_connectionId.text.trim())}/connect',
        body: {
          'connectorId': source,
          'authMethodId': authMethod,
          'value': secret,
        },
      );
      if (!mounted || ticket != generation) return;
      final record = Map<String, dynamic>.from(result as Map);
      setState(() {
        _connectionId.clear();
        notice =
            'Connected ${record['connectorId']} (${connectionStatus(record['status'])}).';
      });
      await load();
    } catch (failure) {
      if (mounted && ticket == generation) {
        setState(() => error = 'The connection was refused. $failure');
      }
    } finally {
      if (mounted && ticket == generation) setState(() => busy = false);
    }
  }

  Future<void> probe(String id) =>
      act('${Uri.encodeComponent(id)}/probe', id, 'Probed $id.');
  Future<void> disconnect(String id) =>
      act('${Uri.encodeComponent(id)}/disconnect', id, 'Disconnected $id.');

  Future<void> act(String action, String id, String message) async {
    final ticket = ++generation;
    setState(() {
      busy = true;
      notice = null;
      error = null;
    });
    try {
      await widget.request(action, body: const {});
      if (!mounted || ticket != generation) return;
      setState(() => notice = message);
      await load();
    } catch (failure) {
      if (mounted && ticket == generation) {
        setState(() => error = '$action failed. $failure');
      }
    } finally {
      if (mounted && ticket == generation) setState(() => busy = false);
    }
  }

  Future<void> startOAuth() async {
    final open = widget.onOpen;
    if (source == null ||
        authMethod == null ||
        open == null ||
        _connectionId.text.trim().isEmpty) {
      setState(() => error = 'Provide a connection name to authorize.');
      return;
    }
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final result = await widget.request(
        '${Uri.encodeComponent(_connectionId.text.trim())}/login',
        body: {'connectorId': source, 'authMethodId': authMethod},
      );
      final url = Uri.parse((result as Map)['url'] as String);
      if (!url.hasAuthority || !['https', 'http'].contains(url.scheme)) {
        throw const FormatException();
      }
      await open(url);
      if (mounted) {
        setState(
          () => notice = 'Authorization opened. Complete sign-in, then refresh connections.',
        );
      }
    } catch (_) {
      if (mounted) {
        setState(
          () => error = 'Provider authorization could not start. Try again.',
        );
      }
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  void _pickSource(String value) => setState(() {
    source = value;
    authMethod = authMethods.firstOrNull;
  });

  Widget _row(BuildContext context, Map<String, dynamic> connection) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final status = connectionStatus(connection['status']);
    final id = '${connection['connectionId']}';
    final badgeTone = switch (status) {
      'Connected' => UiBadgeTone.success,
      'Expired' => UiBadgeTone.warning,
      _ => UiBadgeTone.danger,
    };
    final badgeIcon = switch (status) {
      'Connected' => LucideIcons.circleCheck,
      'Expired' => LucideIcons.clock,
      _ => LucideIcons.triangleAlert,
    };

    return Container(
      margin: const EdgeInsets.only(bottom: 8),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          Container(
            width: 34,
            height: 34,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: Border.all(color: c.borderHairline),
            ),
            child: Icon(
              status == 'Connected'
                  ? LucideIcons.plug
                  : LucideIcons.triangleAlert,
              size: 16,
              color: status == 'Connected' ? c.done : c.error,
            ),
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  '${connection['connectorId']} · $id',
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                  overflow: TextOverflow.ellipsis,
                ),
                const SizedBox(height: 4),
                UiBadge(
                  label: status,
                  tone: badgeTone,
                  icon: badgeIcon,
                  statusBadge: true,
                ),
              ],
            ),
          ),
          UiMixIconButton(
            tooltip: 'Probe connection',
            icon: LucideIcons.refreshCw,
            enabled: !busy,
            onPressed: busy ? null : () => probe(id),
          ),
          const SizedBox(width: 4),
          UiMixIconButton(
            tooltip: 'Disconnect',
            icon: LucideIcons.x,
            enabled: !busy,
            onPressed: busy ? null : () => disconnect(id),
          ),
        ],
      ),
    );
  }

  void _update(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildWindow(context);
}
