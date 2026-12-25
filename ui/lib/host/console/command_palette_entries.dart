part of 'command_palette.dart';

extension _CommandPaletteEntries on _CommandPaletteState {
  static const _mascotSpecs = [
    ('sizzy', 'Sizzy'),
    ('yasya', 'Yasya'),
    ('ino', 'Ino'),
  ];

  static const _sectionOrder = {
    'Install': 0,
    'Pinned': 1,
    'Sessions': 2,
    'Files': 3,
    'Commands': 4,
    'Studios': 5,
    'System': 6,
  };

  List<CommandPaletteEntry> _quickCommands() {
    if (_cachedQuickCommands case final cached?) return cached;
    final built = <CommandPaletteEntry>[
      _quickEntry(
        id: 'cmd:record',
        label: 'Record Meeting',
        kind: 'Command',
        detail: 'Start live voice transcription',
        icon: LucideIcons.mic,
        action: () => widget.onStartVoiceRecord?.call(),
      ),
      ..._mascotQuickCommands(),
      ..._systemQuickCommands(),
    ];
    _cachedQuickCommands = built;
    _cachedQuickSearchKeys = [for (final e in built) _entrySearchKey(e)];
    return built;
  }

  List<CommandPaletteEntry> _mascotQuickCommands() => [
    for (final m in _mascotSpecs)
      _quickEntry(
        id: 'cmd:mascot:${m.$1}',
        label: 'Switch Mascot: ${m.$2}',
        kind: 'Companion',
        detail: 'Switch active desktop companion',
        icon: LucideIcons.sparkles,
        action: () => widget.onSwitchMascot?.call(m.$1),
      ),
    _quickEntry(
      id: 'cmd:toggle-companion',
      label: 'Toggle Floating Companion',
      kind: 'Companion',
      detail: 'Show or hide the floating mascot orb',
      icon: LucideIcons.eye,
      action: () => widget.onToggleCompanion?.call(),
    ),
  ];

  List<CommandPaletteEntry> _systemQuickCommands() => [
    _quickEntry(
      id: 'cmd:updates',
      label: 'Check for Updates',
      kind: 'System',
      detail: 'Check for newer IntoChat OS releases',
      icon: LucideIcons.refreshCw,
      action: () => widget.onCheckForUpdates?.call(),
    ),
    _quickEntry(
      id: 'cmd:settings',
      label: 'Settings',
      kind: 'System',
      detail: 'Open IntoChat OS Settings',
      shortcut: '⌘,',
      icon: LucideIcons.settings,
      appId: 'settings',
      action: () => widget.onLaunchApp?.call('settings'),
    ),
  ];

  CommandPaletteEntry _quickEntry({
    required String id,
    required String label,
    required String kind,
    required String detail,
    required IconData icon,
    required VoidCallback action,
    String? shortcut,
    String? appId,
  }) => CommandPaletteEntry(
    id: id,
    label: label,
    kind: kind,
    section: 'Commands',
    detail: detail,
    shortcut: shortcut,
    icon: icon,
    appId: appId,
    onRun: () {
      widget.onClose();
      action();
    },
  );

  static String _entrySearchKey(CommandPaletteEntry e) =>
      '${e.label}\n${e.kind}\n${e.detail ?? ''}\n${e.appId ?? ''}'
          .toLowerCase();

  List<CommandPaletteEntry> _baseEntries() {
    if (_cachedBaseEntries case final cached?) return cached;
    final apps = List<SmartAppTileSpec>.of(widget.apps)..sort(_compareApps);
    final built = <CommandPaletteEntry>[
      for (final spec in apps) _entryForApp(spec),
      for (final session in widget.sessions) _entryForSession(session),
      for (final file in widget.files) _entryForFile(file),
      _quickEntry(
        id: 'call:join',
        label: 'Join a call',
        kind: 'Calls',
        detail: 'Paste a call link or an invite code',
        icon: LucideIcons.phoneCall,
        action: () => widget.onJoinCall?.call(),
      ),
      if (widget.onToggleDarkMode != null) _themeToggleEntry(),
      if (widget.onToggleReducedMotion != null) _motionToggleEntry(),
      if (widget.onCycleBarLayout != null) _barLayoutEntry(),
      if (widget.onSelectDensity != null)
        for (final d in UiDensity.values) _densityEntry(d),
    ];
    _cachedBaseEntries = built;
    _cachedBaseSearchKeys = [for (final e in built) _entrySearchKey(e)];
    return built;
  }

  CommandPaletteEntry _entryForSession(CommandPaletteSessionRef session) =>
      CommandPaletteEntry(
        id: 'session:${session.id}',
        label: session.title,
        kind: 'Session',
        section: 'Sessions',
        detail: session.preview ?? session.updatedAtLabel,
        icon: LucideIcons.messageSquare,
        onRun: () {
          widget.onClose();
          widget.onOpenSession?.call(session.id);
        },
      );

  CommandPaletteEntry _entryForFile(CommandPaletteFileRef file) =>
      CommandPaletteEntry(
        id: 'file:${file.path}',
        label: file.name,
        kind: 'File',
        section: 'Files',
        detail: file.sizeLabel ?? file.path,
        icon: LucideIcons.fileText,
        onRun: () {
          widget.onClose();
          widget.onOpenFile?.call(file.path);
        },
        onShiftEnter: widget.onAttachFileToChat == null
            ? null
            : () {
                widget.onClose();
                widget.onAttachFileToChat!(file.path);
              },
      );

  CommandPaletteEntry _themeToggleEntry() => CommandPaletteEntry(
    id: 'setting:theme',
    label: widget.isDarkMode ? 'Switch to Light Mode' : 'Switch to Dark Mode',
    kind: 'Appearance',
    section: 'System',
    detail: 'Toggle dark / light theme',
    icon: widget.isDarkMode ? LucideIcons.sun : LucideIcons.moon,
    onRun: () { widget.onToggleDarkMode?.call(); widget.onClose(); },
  );

  CommandPaletteEntry _motionToggleEntry() => CommandPaletteEntry(
    id: 'setting:motion',
    label: widget.reducedMotion ? 'Disable Reduced Motion' : 'Enable Reduced Motion',
    kind: 'Appearance',
    section: 'System',
    detail: 'Toggle motion and animations',
    icon: LucideIcons.sparkles,
    onRun: () { widget.onToggleReducedMotion?.call(); widget.onClose(); },
  );

  static int _compareApps(SmartAppTileSpec a, SmartAppTileSpec b) {
    final sa = _sectionOrder[_CommandPaletteState._sectionForApp(a)] ?? 9;
    final sb = _sectionOrder[_CommandPaletteState._sectionForApp(b)] ?? 9;
    if (sa != sb) return sa.compareTo(sb);
    final pa = _CommandPaletteState._pinnedIds.indexOf(a.id.toLowerCase());
    final pb = _CommandPaletteState._pinnedIds.indexOf(b.id.toLowerCase());
    if (pa != -1 && pb != -1) return pa.compareTo(pb);
    return 0;
  }

  CommandPaletteEntry _entryForApp(SmartAppTileSpec spec) {
    final section = _CommandPaletteState._sectionForApp(spec);
    return CommandPaletteEntry(
      id: 'app:${spec.id}',
      label: _CommandPaletteState._plainName(spec),
      kind: section,
      section: section,
      detail: _CommandPaletteState._plainDetail(spec),
      icon: spec.icon,
      appId: spec.id,
      accentHex: spec.accentHex,
      shortcut: spec.id == 'settings' ? '⌘,' : null,
      onRun: () {
        widget.onClose();
        widget.onLaunchApp?.call(spec.id);
      },
    );
  }

  CommandPaletteEntry _barLayoutEntry() => CommandPaletteEntry(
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
  );

  CommandPaletteEntry _densityEntry(UiDensity d) {
    final activeSuffix = widget.activeDensity == d ? ' (Active)' : '';
    return CommandPaletteEntry(
      id: 'density:${d.id}',
      label: 'OS Density: ${d.label}$activeSuffix',
      kind: 'Appearance',
      section: 'System',
      icon: LucideIcons.slidersHorizontal,
      onRun: () {
        widget.onSelectDensity!(d);
        widget.onClose();
      },
    );
  }

  List<CommandPaletteEntry> _buildEntries() {
    final raw = _text.text.trim();
    if (raw.startsWith('=')) return _buildCalcEntries(raw.substring(1).trim());
    if (raw.startsWith('>')) {
      return _filterEntries(
        _quickCommands(),
        _cachedQuickSearchKeys,
        raw.substring(1).trim().toLowerCase(),
      );
    }
    final base = _baseEntries();
    final q = raw.toLowerCase();
    if (q.isEmpty) return base;
    final filtered = _filterEntries(base, _cachedBaseSearchKeys, q);
    final installTarget = parsePaletteInstallTarget(raw);
    if (installTarget != null) {
      filtered.insert(0, _installEntry(installTarget));
    } else {
      filtered.insert(0, _askInoEntry(raw));
    }
    return filtered;
  }

  CommandPaletteEntry _installEntry(CommandPaletteInstallTarget target) =>
      CommandPaletteEntry(
        id: 'install:${target.slug}',
        label: 'Install ${target.slug}',
        kind: 'Install',
        section: 'Install',
        detail: target.source,
        shortcut: '↵',
        icon: LucideIcons.download,
        onRun: () {
          widget.onClose();
          widget.onInstallPackage?.call(target);
        },
      );

  List<CommandPaletteEntry> _filterEntries(
    List<CommandPaletteEntry> entries,
    List<String>? searchKeys,
    String query,
  ) {
    if (query.isEmpty) return entries;
    final keys = searchKeys;
    final out = <CommandPaletteEntry>[];
    for (var i = 0; i < entries.length; i++) {
      final key = keys != null && i < keys.length
          ? keys[i]
          : _entrySearchKey(entries[i]);
      if (key.contains(query)) out.add(entries[i]);
    }
    return out;
  }

  List<CommandPaletteEntry> _buildCalcEntries(String expr) {
    final result = evaluateConsoleExpression(expr);
    if (result == null) return [_calcHintEntry(expr)];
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

  CommandPaletteEntry _calcHintEntry(String expr) => CommandPaletteEntry(
    id: 'calc:hint',
    label: expr.isEmpty
        ? 'Type an expression, e.g. = 125 * 4.5'
        : 'Invalid expression',
    kind: 'Calculator',
    section: 'Calculator',
    detail: 'Supports +, -, *, /, %, and ( )',
    icon: LucideIcons.calculator,
    onRun: () {},
  );

  CommandPaletteEntry _askInoEntry(String raw) => CommandPaletteEntry(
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
  );
}
