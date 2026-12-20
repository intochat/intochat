part of 'connect_window.dart';

extension _ConnectWindowView on _ConnectWindowState {
  Widget _buildWindow(BuildContext context) {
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
                            : (value) => _update(() => authMethod = value),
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
