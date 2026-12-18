import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';
import '../../workspace/workspace_preferences_io.dart'
    if (dart.library.js_interop) '../../workspace/workspace_preferences_web.dart'
    as preferences;
import '../../workspace/workspace_store.dart';
import '../windowing/host_window_manager.dart';
import 'host_tray_and_orb_controller.dart';

/// Dedicated `Companion & Shortcuts` settings panel with a 3-card live
/// animated mascot picker (`Ino`, `Sizzy`, `Yasya`), floating companion &
/// flavor toggles, interactive Global Console Hotkey recorder, and Start at
/// Login toggle wired to `intochat.os/host_shell`.
class CompanionSettingsPanel extends StatefulWidget {
  const CompanionSettingsPanel({
    super.key,
    required this.controller,
    this.channel = kHostShellChannel,
    this.initialMatchFlavor = true,
    this.initialStartAtLogin = false,
    this.initialRestorePreviousWindowsOnStartup = false,
    this.onMatchFlavorChanged,
    this.onStartAtLoginChanged,
    this.onRestorePreviousWindowsChanged,
  });

  final HostTrayAndOrbController controller;
  final MethodChannel channel;
  final bool initialMatchFlavor;
  final bool initialStartAtLogin;
  final bool initialRestorePreviousWindowsOnStartup;
  final ValueChanged<bool>? onMatchFlavorChanged;
  final ValueChanged<bool>? onStartAtLoginChanged;
  final ValueChanged<bool>? onRestorePreviousWindowsChanged;

  @override
  State<CompanionSettingsPanel> createState() => _CompanionSettingsPanelState();
}

class _CompanionSettingsPanelState extends State<CompanionSettingsPanel> {
  static const List<MascotPersona> _personas = [
    MascotPersonas.ino,
    MascotPersonas.sizzy,
    MascotPersonas.yasya,
  ];

  late bool _matchFlavor;
  late bool _startAtLogin;
  late bool _restorePreviousWindowsOnStartup;
  bool _recordingHotkey = false;
  final FocusNode _hotkeyFocus = FocusNode();

  @override
  void initState() {
    super.initState();
    _matchFlavor = widget.initialMatchFlavor;
    _startAtLogin = widget.initialStartAtLogin;
    _restorePreviousWindowsOnStartup =
        widget.initialRestorePreviousWindowsOnStartup;
    widget.controller.addListener(_onControllerChanged);
  }

  @override
  void didUpdateWidget(covariant CompanionSettingsPanel oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      oldWidget.controller.removeListener(_onControllerChanged);
      widget.controller.addListener(_onControllerChanged);
    }
  }

  @override
  void dispose() {
    widget.controller.removeListener(_onControllerChanged);
    _hotkeyFocus.dispose();
    super.dispose();
  }

  void _onControllerChanged() {
    if (mounted) setState(() {});
  }

  Future<void> _setStartAtLogin(bool enabled) async {
    setState(() => _startAtLogin = enabled);
    widget.onStartAtLoginChanged?.call(enabled);
    try {
      await widget.channel.invokeMethod<void>('setStartAtLogin', {
        'enabled': enabled,
      });
    } on MissingPluginException {
      // No-op in headless widget tests.
    } on PlatformException {
      // Keep UI responsive on platform error.
    }
  }

  static bool _isModifierKey(LogicalKeyboardKey key) =>
      key == LogicalKeyboardKey.altLeft ||
      key == LogicalKeyboardKey.altRight ||
      key == LogicalKeyboardKey.controlLeft ||
      key == LogicalKeyboardKey.controlRight ||
      key == LogicalKeyboardKey.metaLeft ||
      key == LogicalKeyboardKey.metaRight ||
      key == LogicalKeyboardKey.shiftLeft ||
      key == LogicalKeyboardKey.shiftRight;

  static String? _formatKeyLabel(LogicalKeyboardKey key) {
    if (key == LogicalKeyboardKey.space) return 'Space';
    final label = key.keyLabel.trim();
    if (label.isEmpty) return null;
    return label.length == 1 ? label.toUpperCase() : label;
  }

  KeyEventResult _handleHotkeyEvent(FocusNode node, KeyEvent event) {
    if (!_recordingHotkey || event is! KeyDownEvent) {
      return KeyEventResult.ignored;
    }
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      setState(() => _recordingHotkey = false);
      return KeyEventResult.handled;
    }
    if (_isModifierKey(event.logicalKey)) {
      return KeyEventResult.handled;
    }
    final keyLabel = _formatKeyLabel(event.logicalKey);
    if (keyLabel == null) return KeyEventResult.handled;

    final kb = HardwareKeyboard.instance;
    final parts = <String>[
      if (kb.isControlPressed) 'Ctrl',
      if (kb.isAltPressed) 'Alt',
      if (kb.isShiftPressed) 'Shift',
      if (kb.isMetaPressed) 'Meta',
      keyLabel,
    ];
    final combo = parts.join('+');
    setState(() => _recordingHotkey = false);
    widget.controller.setGlobalHotkey(combo);
    return KeyEventResult.handled;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final activeMascot = MascotId.fromId(widget.controller.mascotId);
    final duration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 180),
    );

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          'Companion & Shortcuts',
          style: UiType.textStyle(
            16,
            weight: FontWeight.w600,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 4),
        Text(
          'Choose your desktop companion mascot, global Console hotkey, and startup behavior.',
          style: UiType.textStyle(13, color: c.textMuted),
        ),
        const SizedBox(height: 16),
        Row(
          children: [
            for (var i = 0; i < _personas.length; i++) ...[
              if (i > 0) const SizedBox(width: 12),
              Expanded(
                child: _MascotPickerCard(
                  persona: _personas[i],
                  selected: activeMascot == _personas[i].id,
                  matchFlavor: _matchFlavor,
                  duration: duration,
                  onTap: () =>
                      widget.controller.setMascot(_personas[i].id.name),
                ),
              ),
            ],
          ],
        ),
        const SizedBox(height: 16),
        _ToggleRow(
          title: 'Show Floating Companion',
          subtitle:
              'Display the live animated mascot orb above desktop windows',
          value: widget.controller.companionOrbEnabled,
          onChanged: (v) => widget.controller.setCompanionOrbEnabled(v),
          switchKey: const ValueKey('companion-toggle-floating'),
        ),
        const SizedBox(height: 10),
        _ToggleRow(
          title: 'Match Mascot Flavor',
          subtitle: 'Subtle greetings and status lines tailored to your chosen mascot',
          value: _matchFlavor,
          onChanged: (v) {
            setState(() => _matchFlavor = v);
            widget.onMatchFlavorChanged?.call(v);
          },
          switchKey: const ValueKey('companion-toggle-flavor'),
        ),
        const SizedBox(height: 10),
        _ToggleRow(
          title: 'Start IntoChat at Login',
          subtitle:
              'Keep the global Console hotkey and tray companion ready at boot',
          value: _startAtLogin,
          onChanged: _setStartAtLogin,
          switchKey: const ValueKey('companion-toggle-login'),
        ),
        const SizedBox(height: 10),
        _ToggleRow(
          title: 'Restore previous windows on startup',
          subtitle: 'Reopen studio windows from your last session instead of starting in Chat only',
          value: _restorePreviousWindowsOnStartup,
          onChanged: (v) {
            setState(() => _restorePreviousWindowsOnStartup = v);
            widget.onRestorePreviousWindowsChanged?.call(v);
          },
          switchKey: const ValueKey('companion-toggle-restore-windows'),
        ),
        const SizedBox(height: 14),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
          decoration: BoxDecoration(
            color: c.surface,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Global Console Hotkey',
                      style: UiType.textStyle(
                        13.5,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      _recordingHotkey
                          ? 'Press a key combination (Esc to cancel)…'
                          : defaultTargetPlatform == TargetPlatform.macOS
                          ? 'Default: ⌘/+/ (double-tap / with ⌘). Click to record a new shortcut'
                          : 'Default: Ctrl+/+/ (double-tap / with Ctrl). Click to record a new shortcut',
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 12),
              Focus(
                focusNode: _hotkeyFocus,
                onKeyEvent: _handleHotkeyEvent,
                child: GestureDetector(
                  key: const ValueKey('companion-hotkey-recorder'),
                  onTap: () {
                    setState(() => _recordingHotkey = true);
                    _hotkeyFocus.requestFocus();
                  },
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: AnimatedContainer(
                      duration: duration,
                      padding: const EdgeInsets.symmetric(
                        horizontal: 12,
                        vertical: 7,
                      ),
                      decoration: BoxDecoration(
                        color: _recordingHotkey
                            ? c.selectedOverlay
                            : c.surfaceSunk,
                        borderRadius: BorderRadius.circular(tokens.button),
                        border: Border.all(
                          color: _recordingHotkey ? c.accent : c.borderHairline,
                        ),
                      ),
                      child: Text(
                        _recordingHotkey
                            ? 'Listening…'
                            : widget.controller.globalHotkey,
                        style: UiType.textStyle(
                          12.5,
                          weight: FontWeight.w600,
                          color: _recordingHotkey ? c.accent : c.textStrong,
                          tnum: true,
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class _MascotPickerCard extends StatelessWidget {
  const _MascotPickerCard({
    required this.persona,
    required this.selected,
    required this.matchFlavor,
    required this.duration,
    required this.onTap,
  });

  final MascotPersona persona;
  final bool selected;
  final bool matchFlavor;
  final Duration duration;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      key: ValueKey('mascot-card-${persona.id.name}'),
      onTap: onTap,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: AnimatedContainer(
          duration: duration,
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: selected ? c.selectedOverlay : c.surface,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(
              color: selected ? c.accent : c.borderHairline,
              width: selected ? 1.5 : 1,
            ),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              InoOrbV2(
                mascot: persona.id,
                matchPersonalityFlavor: matchFlavor,
                size: 56,
              ),
              const SizedBox(height: 10),
              Text(
                persona.displayName,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                persona.species,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                textAlign: TextAlign.center,
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ToggleRow extends StatelessWidget {
  const _ToggleRow({
    required this.title,
    required this.subtitle,
    required this.value,
    required this.onChanged,
    required this.switchKey,
  });

  final String title;
  final String subtitle;
  final bool value;
  final ValueChanged<bool> onChanged;
  final Key switchKey;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Text(subtitle, style: UiType.textStyle(12, color: c.textMuted)),
              ],
            ),
          ),
          const SizedBox(width: 12),
          Switch.adaptive(key: switchKey, value: value, onChanged: onChanged),
        ],
      ),
    );
  }
}

/// Wraps the Settings `ViewHost` with a crisp top tab bar exposing
/// `Companion & Shortcuts` (Ino / Sizzy / Yasya mascot picker, floating
/// companion toggle, Start at Login, Restore previous windows on startup, and
/// Global Console Hotkey recorder).
class SettingsWithCompanionSurface extends StatefulWidget {
  const SettingsWithCompanionSurface({
    super.key,
    required this.settingsSurface,
    this.initialTabIndex = 0,
    this.controller,
  });

  final Widget settingsSurface;
  final int initialTabIndex;
  final HostTrayAndOrbController? controller;

  @override
  State<SettingsWithCompanionSurface> createState() =>
      _SettingsWithCompanionSurfaceState();
}

class _SettingsWithCompanionSurfaceState
    extends State<SettingsWithCompanionSurface> {
  late int _tabIndex = widget.initialTabIndex;
  late final HostTrayAndOrbController _controller;
  late final bool _ownsController;
  bool _restoreWindows = false;

  @override
  void initState() {
    super.initState();
    _ownsController = widget.controller == null;
    _controller = widget.controller ?? HostTrayAndOrbController();
    unawaited(_loadRestorePref());
  }

  Future<void> _loadRestorePref() async {
    try {
      final raw = await preferences.readPreferences(kRestoreWindowsPrefKey);
      if (mounted && raw != null) {
        setState(() => _restoreWindows = raw.trim() == 'true');
      }
    } catch (_) {
      // Ignore storage errors in headless tests.
    }
  }

  Future<void> _saveRestorePref(bool enabled) async {
    setState(() => _restoreWindows = enabled);
    try {
      await preferences.writePreferences(
        kRestoreWindowsPrefKey,
        enabled ? 'true' : 'false',
      );
    } catch (_) {
      // Ignore storage errors in headless tests.
    }
  }

  @override
  void dispose() {
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 14),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              _SettingsTabChip(
                chipKey: const ValueKey('settings-tab-general'),
                label: 'General & OS Settings',
                selected: _tabIndex == 0,
                onTap: () => setState(() => _tabIndex = 0),
                radius: tokens.button,
              ),
              const SizedBox(width: 8),
              _SettingsTabChip(
                chipKey: const ValueKey('settings-tab-companion'),
                label: 'Companion & Shortcuts',
                selected: _tabIndex == 1,
                onTap: () => setState(() => _tabIndex = 1),
                radius: tokens.button,
              ),
            ],
          ),
        ),
        Expanded(
          child: _tabIndex == 0
              ? widget.settingsSurface
              : SingleChildScrollView(
                  key: const ValueKey('settings-companion-scroll'),
                  padding: const EdgeInsets.all(24),
                  child: Center(
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 680),
                      child: CompanionSettingsPanel(
                        controller: _controller,
                        initialRestorePreviousWindowsOnStartup: _restoreWindows,
                        onRestorePreviousWindowsChanged: (v) =>
                            unawaited(_saveRestorePref(v)),
                      ),
                    ),
                  ),
                ),
        ),
      ],
    );
  }
}

class _SettingsTabChip extends StatelessWidget {
  const _SettingsTabChip({
    required this.chipKey,
    required this.label,
    required this.selected,
    required this.onTap,
    required this.radius,
  });

  final Key chipKey;
  final String label;
  final bool selected;
  final VoidCallback onTap;
  final double radius;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return GestureDetector(
      key: chipKey,
      onTap: onTap,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
          decoration: BoxDecoration(
            color: selected ? c.selectedOverlay : Colors.transparent,
            borderRadius: BorderRadius.circular(radius),
            border: Border.all(color: selected ? c.accent : Colors.transparent),
          ),
          child: Text(
            label,
            style: UiType.textStyle(
              13,
              weight: selected ? FontWeight.w600 : FontWeight.w500,
              color: selected ? c.textStrong : c.textMuted,
            ),
          ),
        ),
      ),
    );
  }
}
