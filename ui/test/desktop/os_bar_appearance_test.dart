import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/command_palette.dart';
import 'package:intochat_os_flutter_shell/desktop/live_desktop_shell.dart';
import 'package:intochat_os_flutter_shell/desktop/os_bar.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

BrainSessionController _session({
  Future<Map<String, dynamic>?> Function(
    String contract,
    String key,
    String method,
    List<Object?> args,
  )?
  callNeuron,
  Future<Map<String, dynamic>?> Function(
    String contract,
    String key,
    String method,
  )?
  readContract,
  Stream<void> Function(String kind, String name)? watchNode,
  ValueChanged<IcStylePreset>? onRemoteStylePreset,
  ValueChanged<ThemeMode>? onRemoteThemeMode,
}) => BrainSessionController(
  brainId: 'brain-1',
  desktopEnabled: true,
  loadProjection: (_) async => const DesktopShellProjection(),
  loadNode: (kind, name) async => PublishedViewPayload.fromJson({
    'generation': 1,
    'view': {
      'title': name,
      'root': {'kind': 'text', 'value': 'Viewport: $name'},
    },
  }),
  watchNode: watchNode ?? (_, _) => const Stream.empty(),
  watchSignal: (_, _, _) => const Stream.empty(),
  readContract: readContract ?? (_, _, _) async => null,
  callNeuron: callNeuron,
  onRemoteStylePreset: onRemoteStylePreset,
  onRemoteThemeMode: onRemoteThemeMode,
  onAction: (_) async => const <String, dynamic>{},
  onActivate: (_) {},
  knowsApp: (_) => true,
);

class _AppearanceShell extends StatefulWidget {
  const _AppearanceShell({
    super.key,
    required this.session,
    this.onSelectPreset,
    this.onSelectMode,
  });

  final BrainSessionController session;
  final ValueChanged<IcStylePreset>? onSelectPreset;
  final ValueChanged<ThemeMode>? onSelectMode;

  @override
  State<_AppearanceShell> createState() => _AppearanceShellState();
}

class _AppearanceShellState extends State<_AppearanceShell> {
  IcStylePreset _preset = IcStylePreset.warmPaper;
  ThemeMode _mode = ThemeMode.system;

  Brightness get _brightness => switch (_mode) {
    ThemeMode.light => Brightness.light,
    ThemeMode.dark => Brightness.dark,
    ThemeMode.system => Brightness.light,
  };

  /// Applies a value the brain confirmed, the way WorkspaceApp mirrors the
  /// `os.settings.changed` projection.
  void syncPreset(IcStylePreset preset) {
    if (mounted) setState(() => _preset = preset);
  }

  void syncMode(ThemeMode mode) {
    if (mounted) setState(() => _mode = mode);
  }

  @override
  Widget build(BuildContext context) {
    final seeds = UiThemeSeeds.forPreset(_preset, brightness: _brightness);
    return BrainSessionScope(
      controller: widget.session,
      child: UiSeedThemeScope(
        key: const ValueKey('appearance-shell-theme'),
        seeds: seeds,
        wrapTheme: false,
        child: MaterialApp(
          theme: seeds.toThemeData(),
          home: Scaffold(
            body: LiveDesktopShell(
              stylePreset: _preset,
              appearanceMode: _mode,
              barLayout: BarLayout.floatingGlass,
              paletteOpen: false,
              onTogglePalette: () {},
              onSelectPreset: (preset) {
                setState(() => _preset = preset);
                widget.onSelectPreset?.call(preset);
              },
              onSelectThemeMode: (mode) {
                setState(() => _mode = mode);
                widget.onSelectMode?.call(mode);
              },
              onCycleBarLayout: () {},
            ),
          ),
        ),
      ),
    );
  }
}

Future<void> _openAppearance(WidgetTester tester) async {
  await tester.tap(find.byKey(const ValueKey('os-bar-appearance')));
  await tester.pumpAndSettle();
}

UiThemeSeeds _seeds(WidgetTester tester) => tester
    .widget<UiSeedThemeScope>(
      find.byKey(const ValueKey('appearance-shell-theme')),
    )
    .seeds;

void main() {
  setUp(() {
    TestWidgetsFlutterBinding.ensureInitialized();
  });

  testWidgets('opening the appearance menu lists all seven identities', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);

    await tester.pumpWidget(_AppearanceShell(session: session));
    await tester.pumpAndSettle();
    await _openAppearance(tester);

    expect(
      find.byKey(const ValueKey('desktop-popover-appearance')),
      findsOneWidget,
    );
    for (final preset in IcStylePreset.values) {
      expect(
        find.byKey(ValueKey('appearance-preset-${preset.id}')),
        findsOneWidget,
      );
      expect(find.text(preset.label), findsWidgets);
    }
  });

  testWidgets('each preset selection paints the shell palette', (tester) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);

    await tester.pumpWidget(_AppearanceShell(session: session));
    await tester.pumpAndSettle();
    expect(_seeds(tester).preset, IcStylePreset.warmPaper);

    for (final preset in IcStylePreset.values) {
      await _openAppearance(tester);
      await tester.tap(find.byKey(ValueKey('appearance-preset-${preset.id}')));
      await tester.pumpAndSettle();

      expect(_seeds(tester).preset, preset);
      expect(tester.widget<OsBar>(find.byType(OsBar)).stylePreset, preset);
      expect(
        find.byKey(const ValueKey('desktop-popover-appearance')),
        findsNothing,
      );
    }
  });

  testWidgets('the bar button exposes preset, mode, role and expanded state', (
    tester,
  ) async {
    final semantics = tester.ensureSemantics();
    try {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      final session = _session();
      addTearDown(session.dispose);

      await tester.pumpWidget(_AppearanceShell(session: session));
      await tester.pumpAndSettle();

      final button = find.bySemanticsLabel(RegExp(r'^Appearance:'));
      expect(button, findsOneWidget);
      var data = tester.getSemantics(button).getSemanticsData();
      expect(data.label, contains('Appearance: Warm Ink & Paper, Auto'));
      expect(data.flagsCollection.isButton, isTrue);
      expect(data.flagsCollection.isExpanded.toBoolOrNull(), isFalse);

      await _openAppearance(tester);
      data = tester.getSemantics(button).getSemanticsData();
      expect(data.flagsCollection.isExpanded.toBoolOrNull(), isTrue);
    } finally {
      semantics.dispose();
    }
  });

  testWidgets('the selected identity row carries the checkmark', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);

    await tester.pumpWidget(_AppearanceShell(session: session));
    await tester.pumpAndSettle();
    await _openAppearance(tester);

    final selectedRow = find.byKey(
      const ValueKey('appearance-preset-warm-paper'),
    );
    expect(
      find.descendant(
        of: selectedRow,
        matching: find.byIcon(LucideIcons.check),
      ),
      findsOneWidget,
    );
    expect(find.byIcon(LucideIcons.check), findsOneWidget);
  });

  testWidgets('Light, Dark and Auto write through the shell callbacks', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);
    final modes = <ThemeMode>[];

    await tester.pumpWidget(
      _AppearanceShell(session: session, onSelectMode: modes.add),
    );
    await tester.pumpAndSettle();

    for (final mode in const [
      ThemeMode.light,
      ThemeMode.dark,
      ThemeMode.system,
    ]) {
      await _openAppearance(tester);
      await tester.tap(
        find.byKey(ValueKey('appearance-mode-${mode.appearanceId}')),
      );
      await tester.pumpAndSettle();
      expect(_seeds(tester).brightness, switch (mode) {
        ThemeMode.light => Brightness.light,
        ThemeMode.dark => Brightness.dark,
        ThemeMode.system => Brightness.light,
      });
    }

    expect(modes, [ThemeMode.light, ThemeMode.dark, ThemeMode.system]);
  });

  testWidgets('Escape and click-outside close the appearance menu', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);

    await tester.pumpWidget(_AppearanceShell(session: session));
    await tester.pumpAndSettle();

    await _openAppearance(tester);
    await tester.sendKeyEvent(LogicalKeyboardKey.escape);
    await tester.pumpAndSettle();
    expect(
      find.byKey(const ValueKey('desktop-popover-appearance')),
      findsNothing,
    );

    await _openAppearance(tester);
    await tester.tapAt(const Offset(12, 12));
    await tester.pumpAndSettle();
    expect(
      find.byKey(const ValueKey('desktop-popover-appearance')),
      findsNothing,
    );
  });

  testWidgets('arrow keys and Enter select a preset without a mouse', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final session = _session();
    addTearDown(session.dispose);

    await tester.pumpWidget(_AppearanceShell(session: session));
    await tester.pumpAndSettle();
    await _openAppearance(tester);

    await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
    await tester.pump();
    await tester.sendKeyEvent(LogicalKeyboardKey.enter);
    await tester.pumpAndSettle();

    // Warm Paper is index 3; one step down is Fluent Warm Mica.
    expect(_seeds(tester).preset, IcStylePreset.fluentWarmMica);
    expect(
      find.byKey(const ValueKey('desktop-popover-appearance')),
      findsNothing,
    );
  });

  testWidgets('narrow bars truncate the identity label without overflow', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(420, 200));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final seeds = UiThemeSeeds.forPreset(
      IcStylePreset.fluentWarmMica,
      brightness: Brightness.light,
    );

    await tester.pumpWidget(
      UiSeedThemeScope(
        seeds: seeds,
        child: MaterialApp(
          theme: seeds.toThemeData(),
          home: Scaffold(
            body: Align(
              alignment: Alignment.topCenter,
              child: SizedBox(
                width: 420,
                height: kOsBarHeight,
                child: OsBar(
                  stylePreset: IcStylePreset.fluentWarmMica,
                  onOpenAppearanceMenu: () {},
                ),
              ),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    final label = tester.widget<Text>(
      find.text(IcStylePreset.fluentWarmMica.label),
    );
    expect(label.maxLines, 1);
    expect(label.overflow, TextOverflow.ellipsis);
    expect(
      tester.getSize(find.text(IcStylePreset.fluentWarmMica.label)).width,
      lessThanOrEqualTo(104),
    );
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'an OS-bar selection and a Settings write share the brain source',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final settingsEvents = StreamController<void>.broadcast();
      addTearDown(settingsEvents.close);
      var brainPreset = IcStylePreset.warmPaper;
      var brainMode = ThemeMode.system;
      var applied = 0;
      final writes = <String>[];
      Map<String, dynamic>? lastPayload;

      final harnessKey = GlobalKey<_AppearanceShellState>();

      final session = _session(
        watchNode: (kind, name) => kind == 'os.settings'
            ? settingsEvents.stream
            : const Stream.empty(),
        readContract: (contract, key, method) async {
          if (method != 'Read') return null;
          if (contract.endsWith('IUserSettings')) {
            return {
              'stylePreset': brainPreset.id,
              'themeMode': brainMode.appearanceId,
              'barLayout': 'floating-glass',
              'desktopTone': 'cream',
              'variables': const <Object>[],
            };
          }
          if (contract.endsWith('IAppearanceSettings')) {
            return {
              'mode': brainMode.appearanceWireValue,
              'preset': brainPreset.wireValue,
              'tone': 0,
              'language': 'English',
              'timeZone': 'UTC',
              'dateFormat': '17 Oct 2026',
              'accent': 'default',
              'density': 'comfortable',
              'radius': 'fluent',
              'motion': 'spring',
            };
          }
          return null;
        },
        callNeuron: (contract, key, method, args) async {
          writes.add('$contract.$method');
          if (contract.endsWith('IAppearanceSettings') && method == 'Apply') {
            final next = args.first! as Map<String, dynamic>;
            lastPayload = Map<String, dynamic>.from(next);
            brainPreset = IcStylePreset.values[next['preset']! as int];
            brainMode = switch (next['mode']! as int) {
              1 => ThemeMode.light,
              2 => ThemeMode.dark,
              _ => ThemeMode.system,
            };
            applied++;
            settingsEvents.add(null);
            return const <String, dynamic>{};
          }
          return null;
        },
        onRemoteStylePreset: (preset) =>
            harnessKey.currentState?.syncPreset(preset),
        onRemoteThemeMode: (mode) => harnessKey.currentState?.syncMode(mode),
      );
      addTearDown(session.dispose);

      await tester.pumpWidget(
        _AppearanceShell(
          key: harnessKey,
          session: session,
          onSelectPreset: (preset) =>
              unawaited(session.applyAppearance(preset: preset)),
        ),
      );
      await tester.pumpAndSettle();

      // OS bar -> brain.
      await _openAppearance(tester);
      await tester.tap(
        find.byKey(const ValueKey('appearance-preset-linear-carbon')),
      );
      await tester.pumpAndSettle();
      expect(applied, 1);
      expect(
        writes.where(
          (call) => call.startsWith('IntoChat.OS.Modules.Apps.IUserSettings.'),
        ),
        isEmpty,
      );
      expect(writes.last, 'IntoChat.OS.Modules.Apps.IAppearanceSettings.Apply');
      expect(lastPayload?['preset'], IcStylePreset.linearCarbon.wireValue);
      expect(lastPayload?['tone'], 0);
      expect(lastPayload?['language'], 'English');
      expect(_seeds(tester).preset, IcStylePreset.linearCarbon);

      // Settings -> brain -> OS bar.
      brainPreset = IcStylePreset.nordicTactical;
      brainMode = ThemeMode.dark;
      settingsEvents.add(null);
      await tester.pumpAndSettle();

      expect(_seeds(tester).preset, IcStylePreset.nordicTactical);
      expect(
        tester.widget<OsBar>(find.byType(OsBar)).stylePreset,
        IcStylePreset.nordicTactical,
      );
      expect(
        tester.widget<OsBar>(find.byType(OsBar)).appearanceMode,
        ThemeMode.dark,
      );
    },
  );

  test(
    'an unavailable brain aggregate fails loudly instead of writing local',
    () async {
      final calls = <String>[];
      final session = _session(
        readContract: (_, _, _) async => null,
        callNeuron: (contract, key, method, args) async {
          calls.add('$contract.$method');
          return const <String, dynamic>{};
        },
      );
      addTearDown(session.dispose);

      await expectLater(
        session.applyAppearance(preset: IcStylePreset.linearCarbon),
        throwsStateError,
      );
      expect(
        calls.where((call) => call.endsWith('IAppearanceSettings.Apply')),
        isEmpty,
      );
    },
  );

  testWidgets('the command palette no longer duplicates preset writers', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(900, 700));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final seeds = UiThemeSeeds.warmPaper;

    await tester.pumpWidget(
      UiSeedThemeScope(
        seeds: seeds,
        child: MaterialApp(
          theme: seeds.toThemeData(),
          home: Scaffold(body: CommandPalette(onClose: () {})),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.textContaining('UI Identity'), findsNothing);
    expect(find.text('Cycle OS Bar Layout'), findsOneWidget);
  });
}
