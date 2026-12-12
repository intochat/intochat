import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

class CommandPaletteEntry {
  const CommandPaletteEntry({
    required this.id,
    required this.label,
    required this.kind,
    required this.icon,
    required this.onRun,
    this.detail,
    this.shortcut,
    this.appId,
    this.accentHex,
  });

  final String id;
  final String label;
  final String kind;
  final String? detail;
  final String? shortcut;
  final IconData icon;
  final VoidCallback onRun;
  final String? appId;
  final String? accentHex;
}

/// Keyboard-first Raycast-style Command Palette (`⌘K` / `/`) across apps,
/// settings, UI identities, and Ino prompts.
class CommandPalette extends StatefulWidget {
  const CommandPalette({
    super.key,
    required this.onClose,
    this.apps = const [],
    this.onLaunchApp,
    this.onAskIno,
    this.onJoinCall,
    this.onCycleBarLayout,
    this.onSelectDensity,
    this.activeDensity,
  });

  final VoidCallback onClose;
  final List<SmartAppTileSpec> apps;
  final ValueChanged<String>? onLaunchApp;
  final ValueChanged<String>? onAskIno;
  final VoidCallback? onJoinCall;
  final VoidCallback? onCycleBarLayout;
  final ValueChanged<UiDensity>? onSelectDensity;
  final UiDensity? activeDensity;

  @override
  State<CommandPalette> createState() => _CommandPaletteState();
}

class _CommandPaletteState extends State<CommandPalette> {
  final _text = TextEditingController();
  final _focus = FocusNode();
  int _selectedIndex = 0;

  @override
  void initState() {
    super.initState();
    _text.addListener(() => setState(() => _selectedIndex = 0));
    WidgetsBinding.instance.addPostFrameCallback((_) => _focus.requestFocus());
  }

  @override
  void dispose() {
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  List<CommandPaletteEntry> _buildEntries() {
    final q = _text.text.trim().toLowerCase();
    final all = <CommandPaletteEntry>[
      for (final spec in widget.apps)
        CommandPaletteEntry(
          id: 'app:${spec.id}',
          label: 'Open ${spec.name}',
          kind: spec.category,
          detail: spec.neuronUri,
          icon: spec.icon,
          appId: spec.id,
          accentHex: spec.accentHex,
          shortcut: spec.id == 'settings' ? '⌘,' : null,
          onRun: () {
            widget.onClose();
            widget.onLaunchApp?.call(spec.id);
          },
        ),
      CommandPaletteEntry(
        id: 'call:join',
        label: 'Join a call',
        kind: 'Calls',
        detail: 'Paste a call link or an invite code',
        icon: LucideIcons.phoneCall,
        onRun: () {
          widget.onClose();
          widget.onJoinCall?.call();
        },
      ),
      CommandPaletteEntry(
        id: 'bar:cycle',
        label: 'Cycle OS Bar Layout',
        kind: 'Desktop & Dock',
        detail: 'Floating Glass / Split Top / Classic Bottom / Compact Pill',
        icon: LucideIcons.panelBottom,
        onRun: () {
          widget.onCycleBarLayout?.call();
          widget.onClose();
        },
      ),
      if (widget.onSelectDensity != null)
        for (final density in UiDensity.values)
          CommandPaletteEntry(
            id: 'density:${density.id}',
            label:
                'OS Density: ${density.label}'
                '${widget.activeDensity == density ? ' (Active)' : ''}',
            kind: 'Appearance',
            detail: switch (density) {
              UiDensity.compact => 'Row 28px · Control 32px · Card 14px',
              UiDensity.comfortable => 'Row 32px · Control 36px · Card 18px',
              UiDensity.spacious => 'Row 36px · Control 40px · Card 22px',
            },
            icon: LucideIcons.slidersHorizontal,
            onRun: () {
              widget.onSelectDensity!(density);
              widget.onClose();
            },
          ),
    ];

    final filtered = q.isEmpty
        ? all
        : all
              .where(
                (e) =>
                    e.label.toLowerCase().contains(q) ||
                    e.kind.toLowerCase().contains(q) ||
                    (e.detail?.toLowerCase().contains(q) ?? false),
              )
              .toList();

    if (q.isNotEmpty) {
      filtered.insert(
        0,
        CommandPaletteEntry(
          id: 'ask-ino',
          label: 'Ask Ino: "${_text.text.trim()}"',
          kind: 'Ino Assistant',
          detail: 'neuron://local/apps/ino',
          icon: LucideIcons.sparkles,
          appId: 'ino',
          onRun: () {
            final prompt = _text.text.trim();
            widget.onClose();
            widget.onAskIno?.call(prompt);
          },
        ),
      );
    }

    return filtered;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final entries = _buildEntries();
    final safeIndex = entries.isEmpty
        ? 0
        : _selectedIndex.clamp(0, entries.length - 1);

    return GestureDetector(
      behavior: HitTestBehavior.opaque,
      onTap: widget.onClose,
      child: Container(
        color: DesktopOverlayColors.paletteScrim,
        alignment: const Alignment(0, -0.35),
        padding: const EdgeInsets.symmetric(horizontal: 16),
        child: GestureDetector(
          onTap: () {},
          child: Focus(
            onKeyEvent: (node, event) {
              if (event is! KeyDownEvent) return KeyEventResult.ignored;
              if (event.logicalKey == LogicalKeyboardKey.escape) {
                widget.onClose();
                return KeyEventResult.handled;
              }
              if (event.logicalKey == LogicalKeyboardKey.arrowDown &&
                  entries.isNotEmpty) {
                setState(
                  () => _selectedIndex = (_selectedIndex + 1) % entries.length,
                );
                return KeyEventResult.handled;
              }
              if (event.logicalKey == LogicalKeyboardKey.arrowUp &&
                  entries.isNotEmpty) {
                setState(
                  () => _selectedIndex =
                      (_selectedIndex - 1 + entries.length) % entries.length,
                );
                return KeyEventResult.handled;
              }
              if (event.logicalKey == LogicalKeyboardKey.enter &&
                  entries.isNotEmpty) {
                entries[safeIndex].onRun();
                return KeyEventResult.handled;
              }
              return KeyEventResult.ignored;
            },
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 560, maxHeight: 420),
              child: UiAcrylicSurface(
                radius: UiTokens.of(context).panel,
                padding: EdgeInsets.zero,
                shadows: UiShadows.xl(c),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Padding(
                      padding: const EdgeInsets.fromLTRB(16, 12, 16, 10),
                      child: Row(
                        children: [
                          Icon(LucideIcons.search, size: 16, color: c.accent),
                          const SizedBox(width: 10),
                          Expanded(
                            child: TextField(
                              key: const ValueKey('command-palette-input'),
                              controller: _text,
                              focusNode: _focus,
                              style: UiType.textStyle(14, color: c.textStrong),
                              decoration: InputDecoration(
                                isDense: true,
                                border: InputBorder.none,
                                hintText: 'Search apps, switch UI identity, or ask Ino…',
                                hintStyle: UiType.textStyle(
                                  14,
                                  color: c.textMuted,
                                ),
                              ),
                              onSubmitted: (_) {
                                if (entries.isNotEmpty) {
                                  entries[safeIndex].onRun();
                                }
                              },
                            ),
                          ),
                          const UiKeyCap.flat('Esc'),
                        ],
                      ),
                    ),
                    Container(height: 1, color: c.borderHairline),
                    Flexible(
                      child: ListView.builder(
                        shrinkWrap: true,
                        padding: const EdgeInsets.all(8),
                        itemCount: entries.length,
                        itemBuilder: (context, index) {
                          final item = entries[index];
                          final selected = index == safeIndex;
                          return GestureDetector(
                            onTap: item.onRun,
                            child: MouseRegion(
                              cursor: SystemMouseCursors.click,
                              onEnter: (_) =>
                                  setState(() => _selectedIndex = index),
                              child: Container(
                                height: 38,
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 10,
                                ),
                                decoration: BoxDecoration(
                                  color: selected
                                      ? c.accentTint
                                      : UiColors.transparent,
                                  borderRadius: BorderRadius.circular(
                                    UiTokens.of(context).sm,
                                  ),
                                ),
                                child: Row(
                                  children: [
                                    if (item.appId != null)
                                      IcAppIcon(
                                        appId: item.appId!,
                                        icon: item.icon,
                                        accentHex: item.accentHex,
                                        size: 20,
                                      )
                                    else
                                      Icon(
                                        item.icon,
                                        size: 15,
                                        color: selected ? c.accent : c.textBody,
                                      ),
                                    const SizedBox(width: 10),
                                    Expanded(
                                      child: Text(
                                        item.label,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                        style: UiType.textStyle(
                                          13,
                                          weight: selected
                                              ? FontWeight.w600
                                              : FontWeight.w500,
                                          color: c.textStrong,
                                        ),
                                      ),
                                    ),
                                    if (item.detail != null) ...[
                                      const SizedBox(width: 8),
                                      Flexible(
                                        child: Text(
                                          item.detail!,
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.textStyle(
                                            11.5,
                                            color: c.textMuted,
                                            tnum: true,
                                          ),
                                        ),
                                      ),
                                    ],
                                    const SizedBox(width: 8),
                                    TagPill(
                                      label: item.kind,
                                      tone: selected
                                          ? TagTone.accent
                                          : TagTone.neutral,
                                    ),
                                    if (item.shortcut != null) ...[
                                      const SizedBox(width: 6),
                                      UiKeyCap.flat(item.shortcut!),
                                    ] else if (selected) ...[
                                      const SizedBox(width: 6),
                                      const UiKeyCap.flat('↵'),
                                    ],
                                  ],
                                ),
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                    Container(height: 1, color: c.borderHairline),
                    Padding(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 14,
                        vertical: 8,
                      ),
                      child: Row(
                        children: [
                          const UiKeyCap.flat('↑↓'),
                          const SizedBox(width: 5),
                          Text(
                            'Navigate',
                            style: UiType.textStyle(11.5, color: c.textMuted),
                          ),
                          const SizedBox(width: 12),
                          const UiKeyCap.flat('↵'),
                          const SizedBox(width: 5),
                          Text(
                            'Open',
                            style: UiType.textStyle(11.5, color: c.textMuted),
                          ),
                          const Spacer(),
                          const UiKeyCap.flat('⌘K'),
                          const SizedBox(width: 5),
                          Text(
                            'Toggle',
                            style: UiType.textStyle(11.5, color: c.textMuted),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
