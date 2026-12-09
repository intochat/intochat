import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/desktop/today_home.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/stage/stage_shell.dart';

/// Visual harness for the first Stage slice. It is a preview entrypoint, not a
/// product route: `flutter run -t tool/stage_preview.dart`.
void main() => runApp(const _StagePreviewApp());

final class _StagePreviewApp extends StatelessWidget {
  const _StagePreviewApp();

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      theme: UiThemeSeeds.warmPaper.toThemeData(),
      home: const _PreviewPage(),
    );
  }
}

final class _PreviewPage extends StatelessWidget {
  const _PreviewPage();

  @override
  Widget build(BuildContext context) {
    final frame = Uri.base.queryParameters['frame'];
    if (frame != null) {
      return switch (frame) {
        'today-desktop' => const _ExactFrame(
          size: Size(1440, 1000),
          child: TodayHome(
            presence: PresenceState.idle,
            unreadNotifications: 3,
            onOpenStage: _noop,
            onOpenChat: _noop,
            onOpenApps: _noop,
            onOpenSettings: _noop,
          ),
        ),
        'today-mobile' => const _ExactFrame(
          size: Size(390, 844),
          child: _TodayMobileShell(),
        ),
        'stage-desktop' => const _ExactFrame(
          size: Size(1440, 900),
          child: StageShell(),
        ),
        'stage-mobile' => const _ExactFrame(
          size: Size(390, 844),
          child: StageShell(),
        ),
        _ => const _PreviewPage(),
      };
    }
    return ColoredBox(
      color: const Color(0xFF0F0D0A),
      child: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(28),
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 1180),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'IntoChat OS · Stage preview',
                    style: TextStyle(
                      color: Color(0xFFFBFAF7),
                      fontSize: 22,
                      fontWeight: FontWeight.w700,
                      letterSpacing: -0.4,
                      fontFamily: 'Inter',
                    ),
                  ),
                  const SizedBox(height: 4),
                  const Text(
                    'Today + a live stage with conversation, canvas and the agent run. '
                    'One model, every width.',
                    style: TextStyle(
                      color: Color(0xFF9C9182),
                      fontSize: 13,
                      fontFamily: 'Inter',
                    ),
                  ),
                  const SizedBox(height: 22),
                  _Frame(
                    label: 'Today · 1280 × 800',
                    size: const Size(1280, 800),
                    child: TodayHome(
                      presence: PresenceState.idle,
                      unreadNotifications: 3,
                      onOpenStage: () {},
                      onOpenChat: () {},
                      onOpenApps: () {},
                      onOpenSettings: () {},
                    ),
                  ),
                  const SizedBox(height: 22),
                  _Frame(
                    label: 'Today · 390 × 844',
                    size: const Size(390, 844),
                    child: TodayHome(
                      presence: PresenceState.idle,
                      unreadNotifications: 3,
                      onOpenStage: () {},
                      onOpenChat: () {},
                      onOpenApps: () {},
                      onOpenSettings: () {},
                    ),
                  ),
                  const SizedBox(height: 22),
                  const _Frame(
                    label: 'Stage · 1280 × 800',
                    size: Size(1280, 800),
                    child: StageShell(),
                  ),
                  const SizedBox(height: 22),
                  const _Frame(
                    label: 'Stage · 390 × 844',
                    size: Size(390, 844),
                    child: StageShell(),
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

void _noop() {}

final class _TodayMobileShell extends StatelessWidget {
  const _TodayMobileShell();

  @override
  Widget build(BuildContext context) {
    return Column(
      children: [
        const Expanded(
          child: TodayHome(
            presence: PresenceState.idle,
            unreadNotifications: 3,
            onOpenStage: _noop,
            onOpenChat: _noop,
            onOpenApps: _noop,
            onOpenSettings: _noop,
          ),
        ),
        UiAdaptiveNavBar(
          compactBreakpoint: 600,
          selectedIndex: 0,
          items: const [
            UiNavBarItem(id: 'today', label: 'Today', icon: LucideIcons.house),
            UiNavBarItem(
              id: 'chat',
              label: 'Chat',
              icon: LucideIcons.messageSquare,
            ),
            UiNavBarItem(
              id: 'active',
              label: 'Active',
              icon: LucideIcons.layers,
            ),
            UiNavBarItem(
              id: 'apps',
              label: 'Apps',
              icon: LucideIcons.layoutGrid,
            ),
            UiNavBarItem(id: 'you', label: 'You', icon: LucideIcons.user),
          ],
          onSelected: (_) {},
        ),
      ],
    );
  }
}

final class _ExactFrame extends StatelessWidget {
  const _ExactFrame({required this.size, required this.child});

  final Size size;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return ColoredBox(
      color: const Color(0xFF0F0D0A),
      child: SizedBox.expand(
        child: FittedBox(
          fit: BoxFit.contain,
          child: SizedBox(
            width: size.width,
            height: size.height,
            child: MediaQuery(
              data: MediaQueryData(
                size: size,
                devicePixelRatio: 1,
                padding: EdgeInsets.zero,
                viewPadding: EdgeInsets.zero,
                viewInsets: EdgeInsets.zero,
              ),
              child: child,
            ),
          ),
        ),
      ),
    );
  }
}

final class _Frame extends StatelessWidget {
  const _Frame({required this.label, required this.size, required this.child});

  final String label;
  final Size size;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          label,
          style: const TextStyle(
            color: Color(0xFFC9C1B4),
            fontSize: 11.5,
            fontWeight: FontWeight.w600,
            letterSpacing: 0.2,
            fontFamily: 'Inter',
          ),
        ),
        const SizedBox(height: 6),
        FittedBox(
          fit: BoxFit.scaleDown,
          alignment: Alignment.topLeft,
          child: Container(
            width: size.width,
            height: size.height,
            clipBehavior: Clip.antiAlias,
            decoration: BoxDecoration(
              color: const Color(0xFFFBFAF7),
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: const Color(0xFF423B31)),
              boxShadow: const [
                BoxShadow(
                  color: Color(0x66000000),
                  blurRadius: 30,
                  offset: Offset(0, 14),
                ),
              ],
            ),
            child: MediaQuery(
              data: MediaQueryData(
                size: size,
                devicePixelRatio: 1,
                padding: EdgeInsets.zero,
                viewPadding: EdgeInsets.zero,
                viewInsets: EdgeInsets.zero,
              ),
              child: child,
            ),
          ),
        ),
      ],
    );
  }
}
