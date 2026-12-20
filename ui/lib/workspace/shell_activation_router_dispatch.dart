part of 'shell_activation_router.dart';

extension ShellActivationRouterDispatch on ShellActivationRouter {
  Future<ShellActivationResult> activate(
    ShellActivation activation, {
    String? sourceAppId,
    bool recordHistory = true,
  }) async {
    final state = readState();
    final fallbackFrom =
        sourceAppId != null &&
            sourceAppId.isNotEmpty &&
            state.currentBrain != null
        ? '${state.currentBrain}/apps/$sourceAppId'
        : screenNeuronFromViewName(
            state.rootName ?? state.focusedNeuron,
            brain: state.currentBrain,
          );

    try {
      switch (activation) {
        case AccountActivation():
          await onSwitchAccount?.call();
          return const ShellActivationResult(handled: true);

        case ReconnectActivation():
          if (activation.application == 'desktop' &&
              state.currentBrain != null) {
            await onReconnect?.call(activation);
          }
          return const ShellActivationResult(handled: true);

        case AppLifecycleActivation():
          final brain = activation.brainId ?? state.currentBrain;
          if (brain == null || brain.isEmpty) {
            return const ShellActivationResult();
          }
          if (brain != state.currentBrain && listBrainIds != null) {
            final brains = await listBrainIds!();
            if (!brains.contains(brain)) {
              throw StateError('This account is not a member of that brain.');
            }
          }
          await onAppLifecycle?.call(brain, activation);
          return const ShellActivationResult(handled: true);

        case ConnectionsActivation():
          final brain = activation.brainId ?? state.currentBrain;
          if (brain == null || brain.isEmpty) {
            return const ShellActivationResult();
          }
          final changingBrain = brain != state.currentBrain;
          if (changingBrain) {
            await _switchBrainIfAllowed(brain, show: null);
            if (!_mounted) return const ShellActivationResult();
          }
          if (_mounted) {
            onOpenConnections?.call(brain, activation);
          }
          return const ShellActivationResult(handled: true);

        case SaveBrainActivation():
          if (onSaveBrain == null) return const ShellActivationResult();
          if (_mounted) onSaveBrain!();
          return const ShellActivationResult(handled: true);

        case SecretVaultActivation():
          final brain = activation.brainId ?? state.currentBrain;
          if (brain == null || brain.isEmpty || onOpenSecretVault == null) {
            return const ShellActivationResult();
          }
          if (_mounted) onOpenSecretVault!(brain, activation);
          return const ShellActivationResult(handled: true);

        case OpenWindowActivation():
          final resolved = ShellActivationRouter.resolveOpenWindow(
            activation,
            fallbackFromNeuron: fallbackFrom,
          );
          if (resolved == null) return const ShellActivationResult();
          return await _routeSurfaceActivation(
            state: state,
            activation: resolved,
            brainId: resolved.brainId,
            appId: resolved.application,
            explicitNeuron: resolved.neuron,
            operation: resolved.operation,
            input: resolved.nonEmptyInput,
            rawInput: resolved.input,
            argsJson: resolved.argsJson,
            rawTransition: resolved.rawTransition,
            fromNeuron: resolved.fromNeuron,
            settingsSection: resolved.settingsSection,
            hasNavigationPayload: resolved.hasNavigationPayload,
            recordHistory: recordHistory,
          );

        case WorkspaceAppActivation():
          return await _routeSurfaceActivation(
            state: state,
            activation: activation,
            brainId: activation.brainId,
            appId: activation.application,
            explicitNeuron: activation.neuron,
            operation: activation.operation,
            input: activation.nonEmptyInput,
            rawInput: activation.input,
            argsJson: activation.argsJson,
            rawTransition: activation.rawTransition,
            fromNeuron: activation.fromNeuron,
            settingsSection: activation.settingsSection,
            hasNavigationPayload: activation.hasNavigationPayload,
            recordHistory: recordHistory,
          );

        case ShowNeuronActivation():
          return await _routeSurfaceActivation(
            state: state,
            activation: activation,
            brainId: activation.brainId,
            appId: null,
            explicitNeuron: activation.neuron,
            operation: activation.operation,
            input: ShellActivationRouter._nonEmptyField(activation.input),
            rawInput: activation.input,
            argsJson: activation.argsJson,
            rawTransition: activation.rawTransition,
            fromNeuron: activation.fromNeuron,
            settingsSection: null,
            hasNavigationPayload: activation.hasNavigationPayload,
            recordHistory: recordHistory,
          );
      }
    } on StateError catch (error) {
      if (_mounted) {
        onToast?.call(error.message, tone: UiTone.error);
      }
      return const ShellActivationResult();
    } catch (_) {
      if (_mounted) {
        onToast?.call(
          'Could not navigate there. Try again.',
          tone: UiTone.error,
        );
      }
      return const ShellActivationResult();
    }
  }

  Future<ShellActivationResult> _routeSurfaceActivation({
    required ShellRoutingState state,
    required ShellActivation activation,
    required String? brainId,
    required String? appId,
    required String? explicitNeuron,
    required String? operation,
    required String? input,
    required String? rawInput,
    required String? argsJson,
    required String? rawTransition,
    required String? fromNeuron,
    required String? settingsSection,
    required bool hasNavigationPayload,
    required bool recordHistory,
  }) async {
    final brain = brainId ?? state.currentBrain;
    if (brain == null || brain.isEmpty) {
      return const ShellActivationResult();
    }
    final neuron =
        explicitNeuron ?? (appId == null ? null : '$brain/apps/$appId');
    final transition = normalizeViewTransition(rawTransition);
    final changingBrain = brain != state.currentBrain;

    if (changingBrain) {
      await _switchBrainIfAllowed(brain, show: neuron);
      if (!_mounted) return const ShellActivationResult();
    } else if (appId != null && appId.trim().isNotEmpty) {
      onRegisterKnownApp?.call(appId.trim().toLowerCase());
    }

    if (recordHistory) {
      if (appId != null && appId.trim().isNotEmpty) {
        unawaited(
          _recordNavigationHistory(
            appId.trim().toLowerCase(),
            fromNeuron: fromNeuron,
            transition: transition,
            argsJson: argsJson,
          ),
        );
      } else if (explicitNeuron != null && explicitNeuron.trim().isNotEmpty) {
        unawaited(
          _recordNavigationHistory(
            explicitNeuron.trim(),
            fromNeuron: fromNeuron,
            transition: transition,
            argsJson: argsJson,
          ),
        );
      }
    }

    final latestState = readState();
    final desktop = _desktopDelegate;

    if (latestState.isDesktopRoot && desktop != null && appId != null) {
      return await _activateDesktopWindow(
        brain: brain,
        app: appId,
        neuron: neuron,
        changingBrain: changingBrain,
        activation: activation,
        operation: operation,
        input: input,
        rawInput: rawInput,
        argsJson: argsJson,
        transition: transition,
        fromNeuron: fromNeuron,
        settingsSection: settingsSection,
        hasNavigationPayload: hasNavigationPayload,
        state: latestState,
        desktop: desktop,
      );
    }

    if (latestState.hasExplicitRoot) {
      return await _activateExplicitRoot(
        brain: brain,
        app: appId,
        neuron: neuron,
        changingBrain: changingBrain,
        activation: activation,
        operation: operation,
        input: input,
        rawInput: rawInput,
        argsJson: argsJson,
        transition: transition,
        fromNeuron: fromNeuron,
        hasNavigationPayload: hasNavigationPayload,
        state: latestState,
      );
    }

    final previousScreen = screenNeuronFromViewName(
      latestState.focusedNeuron,
      brain: brain,
    );
    if (!latestState.isDesktopRoot &&
        neuron != null &&
        !changingBrain &&
        previousScreen != null &&
        previousScreen != neuron) {
      final refusal = await checkDepartureGuard(
        sendAct: (event) => sendAct(brain, event),
        fromNeuron: previousScreen,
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

    if (neuron != null && !changingBrain) {
      await onShowNeuron?.call(brain, neuron);
    }

    var navDelivered = false;
    if (neuron != null && hasNavigationPayload) {
      navDelivered = await dispatchNavigateTo(
        sendAct: (event) => sendAct(brain, event),
        targetNeuron: neuron,
        fromNeuron: fromNeuron ?? previousScreen,
        argsJson: argsJson,
        transition: transition,
        input: input,
      );
    }

    if (operation != null && !navDelivered && appId != null) {
      await requestApp?.call(brain, appId, operation, rawInput ?? '');
    }

    return ShellActivationResult(
      handled: true,
      dispatchedNavigateTo: navDelivered,
    );
  }
}
