import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'auth_controller.dart';
import 'auth_screen.dart';

typedef AuthenticatedShellBuilder = Widget Function(
  IntoChatOSUiClient client,
  Future<void> Function() signOut,
);

final class AuthGate extends StatefulWidget {
  const AuthGate({
    super.key,
    required this.shellBuilder,
    this.controller,
  });

  final AuthenticatedShellBuilder shellBuilder;
  final AuthController? controller;

  @override
  State<AuthGate> createState() => _AuthGateState();
}

final class _AuthGateState extends State<AuthGate> {
  late final AuthController _controller = widget.controller ?? AuthController();
  late final bool _ownsController = widget.controller == null;

  @override
  void initState() {
    super.initState();
    unawaited(_controller.checkSession());
  }

  @override
  void dispose() {
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: _controller,
    builder: (context, _) => switch (_controller.state) {
      AuthAuthenticated(:final client) =>
        widget.shellBuilder(client, _controller.signOut),
      AuthLoading() => const _AuthFrame(child: _ConnectingView()),
      AuthUnavailable(:final message) => _AuthFrame(
        child: _UnavailableView(
          message: message,
          onRetry: _controller.checkSession,
        ),
      ),
      AuthUnauthenticated() && final auth => _AuthFrame(
        child: AuthScreen(state: auth, controller: _controller),
      ),
    },
  );
}

final class _AuthFrame extends StatelessWidget {
  const _AuthFrame({required this.child});

  final Widget child;

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'IntoChat',
    debugShowCheckedModeBanner: false,
    theme: UiTheme.light('intochat'),
    darkTheme: UiTheme.dark('intochat'),
    themeMode: UiTheme.modeFor('intochat'),
    home: child,
  );
}

final class _ConnectingView extends StatelessWidget {
  const _ConnectingView();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Scaffold(
      backgroundColor: c.surfacePage,
      body: Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const UiLottie(
              asset: 'assets/lottie/loading_orbit.json',
              width: 64,
              height: 64,
              fallbackIcon: 'sparkles',
              semanticsLabel: 'Connecting to IntoChat',
            ),
            const SizedBox(height: 12),
            Text(
              'Connecting to your brain…',
              style: UiType.textStyle(
                13.5,
                weight: FontWeight.w500,
                color: c.textMuted,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

final class _UnavailableView extends StatelessWidget {
  const _UnavailableView({required this.message, required this.onRetry});

  final String message;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Scaffold(
      backgroundColor: c.surfacePage,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 520),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  SvgPicture.asset(
                    'assets/illustrations/error_boundary_calm.svg',
                    width: 168,
                    height: 112,
                    semanticsLabel: 'Connection paused illustration',
                  ),
                  const SizedBox(height: 16),
                  UiErrorBoundaryCard(
                    title: 'Brain connection paused',
                    message: message,
                    retryLabel: 'Retry',
                    onRetry: onRetry,
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
