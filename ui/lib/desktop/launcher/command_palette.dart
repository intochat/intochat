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
    this.section = 'Pinned',
    this.detail,
    this.shortcut,
    this.appId,
    this.accentHex,
  });

  final String id;
  final String label;
  final String kind;
  final String section;
  final String? detail;
  final String? shortcut;
  final IconData icon;
  final VoidCallback onRun;
  final String? appId;
  final String? accentHex;
}

/// Deterministic recursive-descent arithmetic evaluator for `=` Console mode.
double? evaluateConsoleExpression(String raw) {
  final src = raw.trim();
  if (src.isEmpty) return null;
  final parser = _CalcParser(src);
  final value = parser.parseExpression();
  if (value == null || !parser.isAtEnd || !value.isFinite) return null;
  return value;
}

String formatConsoleNumber(double value) {
  if (value == value.roundToDouble()) return value.toInt().toString();
  final fixed = value.toStringAsFixed(6);
  return fixed.replaceFirst(RegExp(r'\.?0+$'), '');
}

class _CalcParser {
  _CalcParser(this.s);
  final String s;
  int i = 0;

  bool get isAtEnd {
    _skipWs();
    return i >= s.length;
  }

  void _skipWs() {
    while (i < s.length && (s[i] == ' ' || s[i] == '\t')) {
      i++;
    }
  }

  double? parseExpression() {
    final first = _parseTerm();
    if (first == null) return null;
    var left = first;
    while (true) {
      _skipWs();
      if (i >= s.length) break;
      final op = s[i];
      if (op != '+' && op != '-') break;
      i++;
      final right = _parseTerm();
      if (right == null) return null;
      left = op == '+' ? left + right : left - right;
    }
    return left;
  }

  double? _parseTerm() {
    final first = _parseUnary();
    if (first == null) return null;
    var left = first;
    while (true) {
      _skipWs();
      if (i >= s.length) break;
      final op = s[i];
      if (op != '*' && op != '/' && op != '%') break;
      i++;
      final right = _parseUnary();
      if (right == null) return null;
      if ((op == '/' || op == '%') && right == 0) return null;
      left = op == '*'
          ? left * right
          : op == '/'
          ? left / right
          : left % right;
    }
    return left;
  }

  double? _parseUnary() {
    _skipWs();
    if (i < s.length && (s[i] == '+' || s[i] == '-')) {
      final neg = s[i++] == '-';
      final val = _parseUnary();
      return val == null ? null : (neg ? -val : val);
    }
    return _parsePrimary();
  }

  double? _parsePrimary() {
    _skipWs();
    if (i >= s.length) return null;
    if (s[i] == '(') {
      i++;
      final val = parseExpression();
      _skipWs();
      if (val == null || i >= s.length || s[i] != ')') return null;
      i++;
      return val;
    }
    final start = i;
    var hasDot = false;
    while (i < s.length) {
      final code = s.codeUnitAt(i);
      if (code >= 48 && code <= 57) {
        i++;
      } else if (s[i] == '.' && !hasDot) {
        hasDot = true;
        i++;
      } else {
        break;
      }
    }
    if (i == start) return null;
    return double.tryParse(s.substring(start, i));
  }
}

/// PowerToys-style floating spotlight Console (`Alt+Space` / `⌘K`) with `=`
/// inline calculator, `>` quick commands, grouped results, and standalone mode.
class CommandPalette extends StatefulWidget {
  const CommandPalette({
    super.key,
    required this.onClose,
    this.apps = const [],
    this.standalone = false,
    this.onLaunchApp,
    this.onAskIno,
    this.onJoinCall,
    this.onCycleBarLayout,
    this.onSelectDensity,
    this.activeDensity,
    this.onStartVoiceRecord,
    this.onSwitchMascot,
    this.onToggleCompanion,
    this.onCheckForUpdates,
    this.focusNonce = 0,
  });

  final VoidCallback onClose;
  final List<SmartAppTileSpec> apps;
  final bool standalone;
  final ValueChanged<String>? onLaunchApp;
  final ValueChanged<String>? onAskIno;
  final VoidCallback? onJoinCall;
  final VoidCallback? onCycleBarLayout;
  final ValueChanged<UiDensity>? onSelectDensity;
  final UiDensity? activeDensity;
  final VoidCallback? onStartVoiceRecord;
  final ValueChanged<String>? onSwitchMascot;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onCheckForUpdates;
  final int focusNonce;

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
  void didUpdateWidget(covariant CommandPalette oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.focusNonce != widget.focusNonce) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) _focus.requestFocus();
      });
    }
  }

  @override
  void dispose() {
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  static const _pinnedIds = ['notes', 'codebase', 'files', 'marketplace'];
  static const _studioIds = ['figcraft', 'filmcraft', 'photocraft', 'artcraft'];

  static String _plainName(SmartAppTileSpec spec) =>
      switch (spec.id.trim().toLowerCase()) {
        'marketplace' => 'Knowledge Packs',
        'vault' => 'Secret Vault',
        'creator' => 'Skill Builder',
        'notes' || 'rec' => 'Notes & Recorder',
        'figcraft' => 'FigCraft & Creative Studios',
        _ => spec.name,
      };

  static String _plainDetail(SmartAppTileSpec spec) =>
      switch (spec.id.trim().toLowerCase()) {
        'notes' || 'rec' => 'Scratchpad & live voice meeting transcription',
        'codebase' => 'Edit code, run tests, and review diffs',
        'files' => 'Browse local and encrypted workspace files',
        'figcraft' => 'Design UI kits, mockups, and visual assets',
        'filmcraft' => 'Edit video timelines and trim clips',
        'photocraft' => 'Retouch and compose images',
        'artcraft' => 'Paint and illustrate on an infinite canvas',
        'marketplace' => 'Install and manage Knowledge Packs',
        'vault' => 'Hardware-locked API keys and credentials',
        'creator' => 'Save or share a reusable Knowledge Pack',
        'settings' => 'Models, Memory, Companion, and Secret Vault',
        'ino' || 'chat' => 'Chat with Ino and manage sessions',
        _ => '${spec.category} tool',
      };

  static String _sectionForApp(String id) {
    final lower = id.trim().toLowerCase();
    if (_pinnedIds.contains(lower)) return 'Pinned';
    if (_studioIds.contains(lower)) return 'Studios';
    return 'System';
  }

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
      final sa = sectionOrder[_sectionForApp(a.id)] ?? 9;
      final sb = sectionOrder[_sectionForApp(b.id)] ?? 9;
      if (sa != sb) return sa.compareTo(sb);
      final pa = _pinnedIds.indexOf(a.id.toLowerCase());
      final pb = _pinnedIds.indexOf(b.id.toLowerCase());
      if (pa != -1 && pb != -1) return pa.compareTo(pb);
      return 0;
    });

    final all = <CommandPaletteEntry>[
      for (final spec in apps)
        CommandPaletteEntry(
          id: 'app:${spec.id}',
          label: _plainName(spec),
          kind: _sectionForApp(spec.id),
          section: _sectionForApp(spec.id),
          detail: _plainDetail(spec),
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

  Widget _buildSurface(
    BuildContext context,
    List<CommandPaletteEntry> entries,
    int safeIndex,
  ) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return UiAcrylicSurface(
      radius: widget.standalone ? 14 : tokens.panel,
      color: c.chrome,
      borderColor: c.chromeBorder,
      padding: EdgeInsets.zero,
      shadows: widget.standalone ? const [] : UiShadows.xl(c),
      child: Column(
        mainAxisSize: widget.standalone ? MainAxisSize.max : MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(18, 14, 18, 12),
            child: Row(
              children: [
                Icon(LucideIcons.search, size: 18, color: c.textMuted),
                const SizedBox(width: 12),
                Expanded(
                  child: TextField(
                    key: const ValueKey('command-palette-input'),
                    controller: _text,
                    focusNode: _focus,
                    style: UiType.textStyle(15, color: c.textStrong),
                    decoration: InputDecoration(
                      isDense: true,
                      border: InputBorder.none,
                      hintText:
                          'Search apps, = calculate, > commands, or ask Ino…',
                      hintStyle: UiType.textStyle(15, color: c.textMuted),
                    ),
                    onSubmitted: (_) {
                      if (entries.isNotEmpty) entries[safeIndex].onRun();
                    },
                  ),
                ),
                const UiKeyCap.flat('Esc'),
              ],
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Flexible(
            fit: widget.standalone ? FlexFit.tight : FlexFit.loose,
            child: ListView.builder(
              shrinkWrap: !widget.standalone,
              padding: const EdgeInsets.all(8),
              itemCount: entries.length,
              itemBuilder: (context, index) {
                final item = entries[index];
                final showHeader =
                    index == 0 || entries[index - 1].section != item.section;
                final selected = index == safeIndex;
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (showHeader)
                      Padding(
                        padding: EdgeInsets.fromLTRB(
                          12,
                          index == 0 ? 2 : 8,
                          12,
                          4,
                        ),
                        child: Text(
                          item.section.toUpperCase(),
                          style: UiType.textStyle(
                            11,
                            weight: FontWeight.w600,
                            color: c.textMuted,
                          ),
                        ),
                      ),
                    GestureDetector(
                      onTap: item.onRun,
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        onEnter: (_) => setState(() => _selectedIndex = index),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 12,
                            vertical: 8,
                          ),
                          decoration: BoxDecoration(
                            color: selected
                                ? c.selectedOverlay
                                : UiColors.transparent,
                            borderRadius: BorderRadius.circular(tokens.button),
                          ),
                          child: Row(
                            children: [
                              if (item.appId != null)
                                IcAppIcon(
                                  appId: item.appId!,
                                  icon: item.icon,
                                  accentHex: item.accentHex,
                                  size: 24,
                                )
                              else
                                Container(
                                  width: 24,
                                  height: 24,
                                  alignment: Alignment.center,
                                  decoration: BoxDecoration(
                                    color: c.surfaceSunk,
                                    borderRadius: BorderRadius.circular(
                                      tokens.xs,
                                    ),
                                  ),
                                  child: Icon(
                                    item.icon,
                                    size: 15,
                                    color: selected ? c.accent : c.textBody,
                                  ),
                                ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  item.label,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    14,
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
                                      12.5,
                                      color: c.textMuted,
                                      tnum: true,
                                    ),
                                  ),
                                ),
                              ],
                              if (item.shortcut != null) ...[
                                const SizedBox(width: 8),
                                UiKeyCap.flat(item.shortcut!),
                              ] else if (selected) ...[
                                const SizedBox(width: 8),
                                const UiKeyCap.flat('↵'),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ],
                );
              },
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
            child: Row(
              children: [
                GestureDetector(
                  onTap: () {
                    widget.onClose();
                    widget.onLaunchApp?.call('settings');
                  },
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          LucideIcons.settings,
                          size: 13,
                          color: c.textMuted,
                        ),
                        const SizedBox(width: 5),
                        Text(
                          'Settings',
                          style: UiType.textStyle(12, color: c.textBody),
                        ),
                      ],
                    ),
                  ),
                ),
                const Spacer(),
                Text('Open ↵', style: UiType.textStyle(12, color: c.textBody)),
                const SizedBox(width: 10),
                Text(
                  'Ask Ino ⌘↵',
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
                const SizedBox(width: 10),
                Text('Esc', style: UiType.textStyle(12, color: c.textMuted)),
              ],
            ),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final entries = _buildEntries();
    final safeIndex = entries.isEmpty
        ? 0
        : _selectedIndex.clamp(0, entries.length - 1);

    final focused = Focus(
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
        if (event.logicalKey == LogicalKeyboardKey.enter) {
          final isMetaOrCtrl =
              HardwareKeyboard.instance.isMetaPressed ||
              HardwareKeyboard.instance.isControlPressed;
          if (isMetaOrCtrl && _text.text.trim().isNotEmpty) {
            final prompt = _text.text.trim();
            widget.onClose();
            widget.onAskIno?.call(prompt);
            return KeyEventResult.handled;
          }
          if (entries.isNotEmpty) {
            entries[safeIndex].onRun();
            return KeyEventResult.handled;
          }
        }
        return KeyEventResult.ignored;
      },
      child: _buildSurface(context, entries, safeIndex),
    );

    if (widget.standalone) return focused;

    final screen = MediaQuery.sizeOf(context);
    final paletteWidth = (screen.width - 48).clamp(320.0, 720.0);
    final topOffset = (screen.height * 0.14).clamp(24.0, 140.0);
    return GestureDetector(
      behavior: HitTestBehavior.opaque,
      onTap: widget.onClose,
      child: Container(
        color: c.scrim,
        alignment: Alignment.topCenter,
        padding: EdgeInsets.fromLTRB(24, topOffset, 24, 24),
        child: GestureDetector(
          onTap: () {},
          child: UiFadeThroughTransition(
            contentKey: 'command-palette',
            child: ConstrainedBox(
              constraints: BoxConstraints(
                maxWidth: paletteWidth,
                maxHeight: 460,
              ),
              child: focused,
            ),
          ),
        ),
      ),
    );
  }
}
