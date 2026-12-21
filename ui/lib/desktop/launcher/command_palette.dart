import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'command_palette_models.dart';
part 'command_palette_entries.dart';
part 'command_palette_view.dart';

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
  List<CommandPaletteEntry>? _cachedBaseEntries;
  List<CommandPaletteEntry>? _cachedQuickCommands;
  List<String>? _cachedBaseSearchKeys;
  List<String>? _cachedQuickSearchKeys;

  @override
  void initState() {
    super.initState();
    _text.addListener(_onQueryChanged);
    WidgetsBinding.instance.addPostFrameCallback((_) => _focus.requestFocus());
  }

  void _onQueryChanged() => setState(() => _selectedIndex = 0);

  @override
  void didUpdateWidget(covariant CommandPalette oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.apps != widget.apps ||
        oldWidget.activeDensity != widget.activeDensity ||
        oldWidget.onCycleBarLayout != widget.onCycleBarLayout ||
        oldWidget.onSelectDensity != widget.onSelectDensity) {
      _cachedBaseEntries = null;
      _cachedBaseSearchKeys = null;
    }
    if (oldWidget.focusNonce != widget.focusNonce) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) _focus.requestFocus();
      });
    }
  }

  @override
  void dispose() {
    _text.removeListener(_onQueryChanged);
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  static const _pinnedIds = ['notes', 'codebase', 'files', 'marketplace'];
  static const _studioIds = [
    'figcraft',
    'filmcraft',
    'photocraft',
    'artcraft',
    'gridcraft',
  ];

  static String _plainName(SmartAppTileSpec spec) =>
      switch (spec.id.trim().toLowerCase()) {
        'marketplace' => 'Marketplace',
        'vault' => 'Secret Vault',
        'creator' => 'Skill & Pack Builder',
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
        'gridcraft' => 'Spreadsheets, tables, and live data models',
        'marketplace' => 'Install apps, skills, and knowledge packs',
        'vault' => 'Hardware-locked API keys and credentials',
        'creator' => 'Author and package reusable skills and packs',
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

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildPalette(context);
}
