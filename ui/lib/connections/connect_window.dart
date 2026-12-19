import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'windows_storage_setup.dart';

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

/// The connection id a `{kind: connections}` activation names: its `connection` when well formed (the Apps app's
/// Add new names one per app and slot), else the connector's own id as the gallery's Connect always used.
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
  // The desktop gallery's Connect names the connection after its connector.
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

  /// Warm Ink & Paper connection card row with status badge and actions.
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: ListView(
        padding: EdgeInsets.zero,
        children: [
          Container(
            padding: const EdgeInsets.fromLTRB(20, 18, 16, 16),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.center,
              children: [
                Container(
                  width: 48,
                  height: 48,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: c.accentTint,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.accent.withValues(alpha: 0.25)),
                  ),
                  child: Icon(LucideIcons.plug, size: 20, color: c.accent),
                ),
                const SizedBox(width: 14),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Connections',
                        style: UiType.displayStyle(
                          20,
                          weight: FontWeight.w700,
                          color: c.textStrong,
                        ),
                      ),
                      const SizedBox(height: 2),
                      Text(
                        'IntoChat only gets the access you approve.',
                        style: type.bodyMuted,
                      ),
                    ],
                  ),
                ),
                UiMixIconButton(
                  tooltip: 'Refresh connections',
                  icon: LucideIcons.refreshCw,
                  enabled: !busy,
                  onPressed: load,
                ),
              ],
            ),
          ),
          if (error != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 14, 20, 0),
              child: UiErrorBoundaryCard(
                title: 'Connection notice',
                message: error!,
                onRetry: busy ? null : load,
              ),
            ),
          if (notice != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 0),
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 10,
                ),
                decoration: BoxDecoration(
                  color: c.doneBg,
                  borderRadius: BorderRadius.circular(tokens.sm),
                  border: Border.all(color: c.done.withValues(alpha: 0.35)),
                ),
                child: Row(
                  children: [
                    Icon(LucideIcons.circleCheck, size: 15, color: c.done),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        notice!,
                        style: UiType.textStyle(13, color: c.textStrong),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          if (busy)
            LinearProgressIndicator(
              minHeight: 2,
              color: c.accent,
              backgroundColor: c.surfaceSunk,
            ),
          Padding(
            padding: const EdgeInsets.all(20),
            child: Container(
              padding: const EdgeInsets.all(18),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(tokens.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  UiMixSelect<String>(
                    key: ValueKey('connect_source_$source'),
                    label: 'Source',
                    value: source,
                    items: [
                      for (final connector in connectors)
                        UiMixSelectItem(
                          '${connector['id']}',
                          '${connector['displayName']}',
                        ),
                    ],
                    onChanged: busy ? null : _pickSource,
                  ),
                  const SizedBox(height: 16),
                  if (source == 'windows' && widget.windowsRequest != null)
                    ConstrainedBox(
                      constraints: const BoxConstraints(maxHeight: 320),
                      child: SingleChildScrollView(
                        child: WindowsStorageSetup(
                          key: ValueKey(
                            connections
                                .where((row) => row['connectorId'] == 'windows')
                                .map(
                                  (row) =>
                                      '${row['connectionId']}:${row['status']}',
                                )
                                .join(','),
                          ),
                          request: widget.request,
                          windowsRequest: widget.windowsRequest!,
                          onChanged: load,
                        ),
                      ),
                    ),
                  if (source != 'windows' || widget.windowsRequest == null) ...[
                    UiMixField(
                      fieldKey: const Key('connect_name'),
                      label: 'Connection name',
                      controller: _connectionId,
                    ),
                    const SizedBox(height: 16),
                    if (!usesOAuth) ...[
                      UiMixField(
                        fieldKey: const Key('connect_value'),
                        label: 'Connection string or token',
                        controller: _value,
                        secret: true,
                        autocorrect: false,
                      ),
                      const SizedBox(height: 16),
                    ],
                    if (connectors.isEmpty && loaded) ...[
                      Text(
                        'No connectors are available for this deployment.',
                        style: type.bodyMuted,
                      ),
                      const SizedBox(height: 16),
                    ],
                    if (authMethods.length > 1) ...[
                      UiMixSelect<String>(
                        key: ValueKey('auth_method_$source'),
                        label: 'Authentication method',
                        value: authMethod,
                        items: [
                          for (final method in authMethods)
                            UiMixSelectItem(method, method),
                        ],
                        onChanged: busy
                            ? null
                            : (value) => setState(() => authMethod = value),
                      ),
                      const SizedBox(height: 16),
                    ],
                    if (!usesOAuth)
                      UiMixButton.preset(
                        key: const Key('connect_submit'),
                        label: 'Connect',
                        icon: 'link',
                        fullWidth: true,
                        allowEllipsis: false,
                        onPressed: busy || source == null ? null : connect,
                      ),
                    if (usesOAuth)
                      UiMixButton.preset(
                        key: const Key('connect_oauth'),
                        label: 'Sign in with the provider',
                        icon: 'external-link',
                        fullWidth: true,
                        allowEllipsis: false,
                        onPressed: busy ? null : startOAuth,
                      ),
                  ],
                ],
              ),
            ),
          ),
          if (!loaded)
            error != null
                ? const SizedBox.shrink()
                : Padding(
                    padding: const EdgeInsets.all(24),
                    child: Center(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const UiLottie(
                            asset: 'assets/lottie/loading_orbit.json',
                            width: 48,
                            height: 48,
                            fallbackIcon: 'plug',
                            semanticsLabel: 'Loading connections',
                          ),
                          const SizedBox(height: 8),
                          Text(
                            'Loading connections…',
                            style: UiType.textStyle(13, color: c.textMuted),
                          ),
                        ],
                      ),
                    ),
                  )
          else if (connections.isEmpty)
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 4, 20, 24),
              child: Container(
                padding: const EdgeInsets.all(20),
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  borderRadius: BorderRadius.circular(tokens.card),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.plug, size: 22, color: c.textMuted),
                    const SizedBox(height: 8),
                    Text('No connections yet.', style: type.empty),
                  ],
                ),
              ),
            )
          else
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 0, 20, 20),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(
                    'CONNECTED SERVICES',
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.textMuted,
                      letterSpacing: 0.6,
                    ),
                  ),
                  const SizedBox(height: 10),
                  for (final connection in connections)
                    _row(context, connection),
                ],
              ),
            ),
        ],
      ),
    );
  }
}
