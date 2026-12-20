part of 'shell_activation_router.dart';

extension _ShellActivationRouterTargets on ShellActivationRouter {
  Future<ShellActivationResult> _activateDesktopWindow({
    required String brain,
    required String app,
    required String? neuron,
    required bool changingBrain,
    required ShellActivation activation,
    required String? operation,
    required String? input,
    required String? rawInput,
    required String? argsJson,
    required String transition,
    required String? fromNeuron,
    required String? settingsSection,
    required bool hasNavigationPayload,
    required ShellRoutingState state,
    required DesktopActivationDelegate desktop,
  }) async {
    desktop.onShowDesktopCleared();

    if (app == 'settings' &&
        !hasNavigationPayload &&
        settingsSection != null &&
        settingsSection.isNotEmpty) {
      unawaited(
        desktop.requestShellOperation('settings', 'navigate', settingsSection),
      );
    }

    final normalizedApp = app.trim().toLowerCase();
    final canonicalApp = normalizedApp.startsWith('app.')
        ? normalizedApp.substring('app.'.length)
        : normalizedApp;
    final skipBackendOpenRequest =
        operation == 'open' &&
        _nativeOnlySurfaceAppIds.contains(canonicalApp) &&
        (rawInput == null || rawInput.trim().isEmpty) &&
        (argsJson == null || argsJson.trim().isEmpty);
    final isFriendsApp =
        normalizedApp == 'friends' || normalizedApp == 'app.friends';
    final isChatApp =
        normalizedApp == 'ino' ||
        normalizedApp == 'app.ino' ||
        normalizedApp == 'chat' ||
        normalizedApp == 'app.chat';

    var targetApp = app;
    if (isFriendsApp) {
      targetApp = 'ino';
      final section =
          ShellActivationRouter._nonEmptyField(settingsSection) ??
          _extractRouteField(input, const ['section', 'tab']) ??
          _extractRouteField(argsJson, const ['section', 'tab']);
      desktop.onChatNavigate?.call(mode: 'people', section: section);
    } else if (isChatApp) {
      final threadId =
          _extractRouteField(input, const [
            'threadId',
            'conversationId',
            'args',
          ]) ??
          _extractRouteField(argsJson, const [
            'threadId',
            'conversationId',
            'args',
          ]);
      if (threadId != null) {
        desktop.onChatNavigate?.call(mode: 'thread', threadId: threadId);
      }
    }

    final existing =
        desktop.findOpenWindow(targetApp) ??
        ((isFriendsApp || isChatApp)
            ? (desktop.findOpenWindow('ino') ?? desktop.findOpenWindow('chat'))
            : null);
    final focusedExisting = existing != null;
    if (existing != null) {
      desktop.focusWindow(existing);
    } else {
      unawaited(desktop.openApp(targetApp));
    }

    if (!state.hasExplicitRoot && neuron != null && !changingBrain) {
      await onShowNeuron?.call(brain, neuron);
    }

    var navDelivered = false;
    if (neuron != null && hasNavigationPayload) {
      navDelivered = await dispatchNavigateTo(
        sendAct: (event) => sendAct(brain, event),
        targetNeuron: neuron,
        fromNeuron: fromNeuron,
        argsJson: argsJson,
        transition: transition,
        input: input,
      );
      if (navDelivered && _mounted) {
        desktop.onWindowNavigated(windowId: existing?.id, appId: app);
      }
    }

    if (state.hasExplicitRoot) {
      final receiver = state.activationApp;
      if (receiver != null) {
        await requestApp?.call(
          brain,
          receiver,
          'activate',
          jsonEncode(activation.toWireMap()),
        );
      }
      if (operation != null &&
          !navDelivered &&
          app != receiver &&
          !skipBackendOpenRequest) {
        await requestApp?.call(brain, app, operation, rawInput ?? '');
      }
    } else if (operation != null && !navDelivered && !skipBackendOpenRequest) {
      await requestApp?.call(brain, app, operation, rawInput ?? '');
    }

    final standaloneActivation = activation is WorkspaceAppActivation
        ? WorkspaceAppActivation(
            application: activation.application,
            brainId: brain,
            neuron: activation.neuron,
            operation: activation.operation,
            input: activation.input,
            argsJson: activation.argsJson,
            rawTransition: activation.rawTransition,
            fromNeuron: activation.fromNeuron,
            settingsSection: activation.settingsSection,
            hasNavigationPayload: activation.hasNavigationPayload,
            extra: activation.extra,
            includeWireKind: activation.includeWireKind,
          )
        : activation;
    desktop.onNotifyStandaloneActivation?.call(standaloneActivation);

    return ShellActivationResult(
      handled: true,
      dispatchedNavigateTo: navDelivered,
      focusedExistingWindow: focusedExisting,
      openedNewWindow: !focusedExisting,
    );
  }

  Future<ShellActivationResult> _activateExplicitRoot({
    required String brain,
    required String? app,
    required String? neuron,
    required bool changingBrain,
    required ShellActivation activation,
    required String? operation,
    required String? input,
    required String? rawInput,
    required String? argsJson,
    required String transition,
    required String? fromNeuron,
    required bool hasNavigationPayload,
    required ShellRoutingState state,
  }) async {
    final receiver = state.activationApp;
    if (receiver == null && !state.isDesktopRoot) {
      if (app == null || neuron == null) {
        throw StateError('This root has no navigation receiver.');
      }
      final currentScreen = screenNeuronFromViewName(
        state.rootName,
        brain: brain,
      );
      if (!changingBrain && currentScreen != null && currentScreen != neuron) {
        final refusal = await checkDepartureGuard(
          sendAct: (event) => sendAct(brain, event),
          fromNeuron: currentScreen,
          toNeuron: neuron,
          route: argsJson ?? input,
        );
        if (refusal != null) {
          if (_mounted) {
            onDepartureRefused?.call(refusal);
            onToast?.call(refusal, tone: UiTone.error);
          }
          return ShellActivationResult(
            handled: true,
            refusedByDepartureGuard: true,
            refusalMessage: refusal,
          );
        }
      }
      var navDelivered = false;
      if (hasNavigationPayload) {
        navDelivered = await dispatchNavigateTo(
          sendAct: (event) => sendAct(brain, event),
          targetNeuron: neuron,
          fromNeuron: fromNeuron ?? currentScreen,
          argsJson: argsJson,
          transition: transition,
          input: input,
        );
      }
      if (operation != null && !navDelivered) {
        if (requestApp != null) {
          unawaited(
            requestApp!(
              brain,
              app,
              operation,
              rawInput ?? '',
            ).then<void>((_) {}, onError: (Object _) {}),
          );
        }
      }
      if (_mounted) {
        onSwitchExplicitSurface?.call(brain, app, neuron);
      }
      return ShellActivationResult(
        handled: true,
        dispatchedNavigateTo: navDelivered,
      );
    }

    if (receiver != null) {
      await requestApp?.call(
        brain,
        receiver,
        'activate',
        jsonEncode(activation.toWireMap()),
      );
    }
    var navDelivered = false;
    if (state.isDesktopRoot) {
      if (neuron != null && hasNavigationPayload) {
        navDelivered = await dispatchNavigateTo(
          sendAct: (event) => sendAct(brain, event),
          targetNeuron: neuron,
          fromNeuron: fromNeuron,
          argsJson: argsJson,
          transition: transition,
          input: input,
        );
      }
      if (operation != null &&
          !navDelivered &&
          app != null &&
          app != receiver) {
        await requestApp?.call(brain, app, operation, rawInput ?? '');
      }
    }
    return ShellActivationResult(
      handled: true,
      dispatchedNavigateTo: navDelivered,
    );
  }
}
