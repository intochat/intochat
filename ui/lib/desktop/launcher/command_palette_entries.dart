part of 'command_palette.dart';

extension _CommandPaletteEntries on _CommandPaletteState {
  List<CommandPaletteEntry> _quickCommands() => [
    CommandPaletteEntry(
      id: 'cmd:record',
      label: 'Record Meeting',
      kind: 'Command',
      section: 'Commands',
      detail: 'Start live voice transcription',
      icon: LucideIcons.mic,
      onRun: () {
        widget.onClose();
        widget.onStartVoiceRecord?.call();
      },
    ),
    for (final m in const [
      ('sizzy', 'Sizzy'),
      ('yasya', 'Yasya'),
      ('ino', 'Ino'),
    ])
      CommandPaletteEntry(
        id: 'cmd:mascot:${m.$1}',
        label: 'Switch Mascot: ${m.$2}',
        kind: 'Companion',
        section: 'Commands',
        detail: 'Switch active desktop companion',
        icon: LucideIcons.sparkles,
        onRun: () {
          widget.onClose();
          widget.onSwitchMascot?.call(m.$1);
        },
      ),
    CommandPaletteEntry(
      id: 'cmd:toggle-companion',
      label: 'Toggle Floating Companion',
      kind: 'Companion',
      section: 'Commands',
      detail: 'Show or hide the floating mascot orb',
      icon: LucideIcons.eye,
      onRun: () {
        widget.onClose();
        widget.onToggleCompanion?.call();
      },
    ),
    CommandPaletteEntry(
      id: 'cmd:updates',
      label: 'Check for Updates',
      kind: 'System',
      section: 'Commands',
      detail: 'Check for newer IntoChat OS releases',
      icon: LucideIcons.refreshCw,
      onRun: () {
        widget.onClose();
        widget.onCheckForUpdates?.call();
      },
    ),
    CommandPaletteEntry(
      id: 'cmd:settings',
      label: 'Settings',
      kind: 'System',
      section: 'Commands',
      detail: 'Open IntoChat OS Settings',
      shortcut: '⌘,',
      icon: LucideIcons.settings,
      appId: 'settings',
      onRun: () {
        widget.onClose();
        widget.onLaunchApp?.call('settings');
      },
    ),
  ];

  List<CommandPaletteEntry> _buildEntries() {
    final raw = _text.text.trim();
    if (raw.startsWith('=')) {
      final expr = raw.substring(1).trim();
      final result = evaluateConsoleExpression(expr);
      if (result != null) {
        final formatted = formatConsoleNumber(result);
        return [
          CommandPaletteEntry(
            id: 'calc:result',
            label: '= $formatted',
            kind: 'Calculator',
            section: 'Calculator',
            detail: 'Press Enter to copy $formatted',
            shortcut: '↵',
            icon: LucideIcons.calculator,
            onRun: () {
              Clipboard.setData(ClipboardData(text: formatted)).ignore();
              widget.onClose();
            },
          ),
        ];
      }
      return [
        CommandPaletteEntry(
          id: 'calc:hint',
          label: expr.isEmpty
              ? 'Type an expression, e.g. = 125 * 4.5'
              : 'Invalid expression',
          kind: 'Calculator',
          section: 'Calculator',
          detail: 'Supports +, -, *, /, %, and ( )',
          icon: LucideIcons.calculator,
          onRun: () {},
        ),
      ];
    }

    if (raw.startsWith('>')) {
      final q = raw.substring(1).trim().toLowerCase();
      final cmds = _quickCommands();
      if (q.isEmpty) return cmds;
      return cmds
          .where(
            (e) =>
                e.label.toLowerCase().contains(q) ||
                (e.detail?.toLowerCase().contains(q) ?? false),
          )
          .toList();
    }

    final q = raw.toLowerCase();
    final apps = List<SmartAppTileSpec>.of(widget.apps);
    const sectionOrder = {
      'Pinned': 0,
      'Commands': 1,
      'Studios': 2,
      'System': 3,
    };
    apps.sort((a, b) {
      final sa = sectionOrder[_CommandPaletteState._sectionForApp(a.id)] ?? 9;
      final sb = sectionOrder[_CommandPaletteState._sectionForApp(b.id)] ?? 9;
      if (sa != sb) return sa.compareTo(sb);
      final pa = _CommandPaletteState._pinnedIds.indexOf(a.id.toLowerCase());
      final pb = _CommandPaletteState._pinnedIds.indexOf(b.id.toLowerCase());
      if (pa != -1 && pb != -1) return pa.compareTo(pb);
      return 0;
    });

    final all = <CommandPaletteEntry>[
      for (final spec in apps)
        CommandPaletteEntry(
          id: 'app:${spec.id}',
          label: _CommandPaletteState._plainName(spec),
          kind: _CommandPaletteState._sectionForApp(spec.id),
          section: _CommandPaletteState._sectionForApp(spec.id),
          detail: _CommandPaletteState._plainDetail(spec),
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
        section: 'Commands',
        detail: 'Paste a call link or an invite code',
        icon: LucideIcons.phoneCall,
        onRun: () {
          widget.onClose();
          widget.onJoinCall?.call();
        },
      ),
      if (widget.onCycleBarLayout != null)
        CommandPaletteEntry(
          id: 'bar:cycle',
          label: 'Cycle OS Bar Layout',
          kind: 'Desktop & Dock',
          section: 'System',
          detail: 'Floating Glass / Split Top / Classic Bottom / Compact Pill',
          icon: LucideIcons.panelBottom,
          onRun: () {
            widget.onCycleBarLayout?.call();
            widget.onClose();
          },
        ),
      if (widget.onSelectDensity != null)
        for (final d in UiDensity.values)
          CommandPaletteEntry(
            id: 'density:${d.id}',
            label:
                'OS Density: ${d.label}${widget.activeDensity == d ? ' (Active)' : ''}',
            kind: 'Appearance',
            section: 'System',
            icon: LucideIcons.slidersHorizontal,
            onRun: () {
              widget.onSelectDensity!(d);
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
                    (e.detail?.toLowerCase().contains(q) ?? false) ||
                    (e.appId?.toLowerCase().contains(q) ?? false),
              )
              .toList();

    if (q.isNotEmpty) {
      filtered.insert(
        0,
        CommandPaletteEntry(
          id: 'ask-ino',
          label: 'Ask Ino: "$raw"',
          kind: 'Ino Assistant',
          section: 'Commands',
          detail: 'Send directly to your active Chat session',
          icon: LucideIcons.sparkles,
          appId: 'ino',
          onRun: () {
            widget.onClose();
            widget.onAskIno?.call(raw);
          },
        ),
      );
    }
    return filtered;
  }
}
