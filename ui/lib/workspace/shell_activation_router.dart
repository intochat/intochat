import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'cross_window_router.dart';

part 'shell_activation_router_dispatch.dart';
part 'shell_activation_router_models.dart';
part 'shell_activation_router_targets.dart';

const Set<String> _nativeOnlySurfaceAppIds = {
  'ino',
  'chat',
  'friends',
  'files',
  'media',
  'vault',
  'browser',
};

Map<String, dynamic> settingsActivation(Map<String, dynamic> action) =>
    ShellActivation.fromWireMap(action).toWireMap();

class ShellActivationRouter {
  ShellActivationRouter({
    required this.readState,
    required this.sendAct,
    this.requestApp,
    this.listBrainIds,
    this.selectBrain,
    this.onSwitchAccount,
    this.onReconnect,
    this.onAppLifecycle,
    this.onOpenConnections,
    this.onOpenSecretVault,
    this.onSaveBrain,
    this.onShowNeuron,
    this.onSwitchExplicitSurface,
    this.onDepartureRefused,
    this.onRegisterKnownApp,
    this.onToast,
    this.isMounted,
    this.navigationCoordinator,
    this._desktopDelegate,
  });

  final ShellRoutingState Function() readState;
  final Future<Object?> Function(String brain, UiAction action) sendAct;
  final Future<void> Function(
    String brain,
    String app,
    String operation,
    String input,
  )?
  requestApp;
  final Future<List<String>> Function()? listBrainIds;
  final Future<void> Function(String brain, {String? show})? selectBrain;
  final Future<void> Function()? onSwitchAccount;
  final Future<void> Function(ReconnectActivation activation)? onReconnect;
  final Future<void> Function(String brain, AppLifecycleActivation activation)?
  onAppLifecycle;
  final void Function(String brain, ConnectionsActivation activation)?
  onOpenConnections;
  final void Function(String brain, SecretVaultActivation activation)?
  onOpenSecretVault;
  final VoidCallback? onSaveBrain;
  final Future<void> Function(String brain, String neuron)? onShowNeuron;
  final void Function(String brain, String app, String neuron)?
  onSwitchExplicitSurface;
  final void Function(String refusal)? onDepartureRefused;
  final void Function(String appId)? onRegisterKnownApp;
  final void Function(String message, {UiTone tone})? onToast;
  final bool Function()? isMounted;
  final NavigationCoordinator? navigationCoordinator;

  DesktopActivationDelegate? _desktopDelegate;
  int _recordingDepth = 0;
  int _recordingSeq = 0;
  final Set<String> _recordingCorrelationIds = <String>{};

  bool get _mounted => isMounted?.call() ?? true;

  bool get isRecordingNavigation => _recordingDepth > 0;

  bool isRecordingEntry(NavigationEntry entry) {
    final id = entry.correlationId;
    return id != null && _recordingCorrelationIds.contains(id);
  }

  void attachDesktop(DesktopActivationDelegate delegate) {
    _desktopDelegate = delegate;
  }

  void detachDesktop(DesktopActivationDelegate delegate) {
    if (identical(_desktopDelegate, delegate)) {
      _desktopDelegate = null;
    }
  }

  static String? _nonEmptyField(Object? value) {
    if (value is! String) return null;
    final trimmed = value.trim();
    return trimmed.isEmpty ? null : value;
  }

  static WorkspaceAppActivation? resolveOpenWindow(
    OpenWindowActivation activation, {
    String? fallbackFromNeuron,
  }) {
    final openRoute = openWindowRouteOf(
      activation.uri,
      intent: activation.intent,
      fallbackFromNeuron: fallbackFromNeuron,
    );
    if (openRoute != null) {
      if (openRoute.app == 'settings' && !openRoute.hasNavigationPayload) {
        return WorkspaceAppActivation.settings(
          brainId: activation.brainId,
          tab: openRoute.section ?? '',
          section: openRoute.section,
        );
      }
      return WorkspaceAppActivation(
        application: openRoute.app,
        brainId: activation.brainId,
        operation: 'open',
        input: openRoute.input,
        argsJson: openRoute.argsJson,
        rawTransition: openRoute.hasExplicitTransition
            ? openRoute.rawTransition
            : null,
        fromNeuron: openRoute.fromNeuron,
        settingsSection: openRoute.section,
        hasNavigationPayload: openRoute.hasNavigationPayload,
      );
    }
    if (activation.uri.contains('settings')) {
      final uri = Uri.tryParse(activation.uri);
      final section = _nonEmptyField(uri?.queryParameters['section']);
      return WorkspaceAppActivation.settings(
        brainId: activation.brainId,
        tab: section ?? '',
        section: section,
      );
    }
    return null;
  }

  Future<ShellActivationResult> launchOrFocusApp(
    String appId, {
    String? brainId,
    String? settingsSection,
    String? openInput,
    OpenWindowRoute? openRoute,
    String operation = 'open',
    Map<String, dynamic>? extra,
    bool recordHistory = true,
  }) {
    final effectiveBrain = brainId ?? readState().currentBrain;
    final effectiveInput =
        openRoute?.input ??
        (openInput != null && openInput.isNotEmpty ? openInput : null);
    final argsJson = openRoute?.argsJson;
    final hasExplicitTransition = openRoute?.hasExplicitTransition ?? false;
    final rawTransition = openRoute?.rawTransition;
    final fromNeuron = openRoute?.fromNeuron;
    final hasNavPayload =
        effectiveInput != null || argsJson != null || hasExplicitTransition;

    if (appId == 'settings' && !hasNavPayload && operation == 'open') {
      return activate(
        WorkspaceAppActivation.settings(
          brainId: effectiveBrain,
          tab: settingsSection ?? '',
          section: settingsSection,
        ),
        recordHistory: recordHistory,
      );
    }

    return activate(
      WorkspaceAppActivation(
        application: appId,
        brainId: effectiveBrain,
        operation: operation,
        input: effectiveInput,
        argsJson: argsJson,
        rawTransition: hasExplicitTransition ? rawTransition : null,
        fromNeuron: fromNeuron,
        hasNavigationPayload: hasNavPayload,
        extra: extra ?? const {},
      ),
      recordHistory: recordHistory,
    );
  }

  Future<ShellActivationResult> activateWire(
    Map<String, dynamic> rawAction, {
    String? sourceAppId,
    bool recordHistory = true,
  }) async {
    final activation = ShellActivation.tryFromWireMap(rawAction);
    if (activation == null) return const ShellActivationResult();
    return activate(
      activation,
      sourceAppId: sourceAppId,
      recordHistory: recordHistory,
    );
  }

  Future<void> _switchBrainIfAllowed(
    String brain, {
    required String? show,
  }) async {
    if (listBrainIds != null) {
      final brains = await listBrainIds!();
      if (!brains.contains(brain)) {
        throw StateError('This account is not a member of that brain.');
      }
    }
    if (!_mounted) return;
    await selectBrain?.call(brain, show: show);
  }

  Future<void> _recordNavigationHistory(
    String targetUri, {
    String? fromNeuron,
    required String transition,
    String? argsJson,
  }) async {
    final nav = navigationCoordinator;
    if (nav == null) return;
    final correlationId = 'shell-record:${++_recordingSeq}';
    _recordingDepth++;
    _recordingCorrelationIds.add(correlationId);
    try {
      await nav.navigateTo(
        targetUri,
        fromNeuron: fromNeuron,
        transition: transition,
        argsJson: argsJson,
        correlationId: correlationId,
        checkDepartureGuard: false,
      );
    } finally {
      _recordingCorrelationIds.remove(correlationId);
      if (_recordingDepth > 0) {
        _recordingDepth--;
      }
    }
  }
}
