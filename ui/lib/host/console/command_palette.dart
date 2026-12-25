import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'command_palette_models.dart';
part 'command_palette_entries.dart';
part 'command_palette_actions.dart';
part 'command_palette_view.dart';

class CommandPalette extends StatefulWidget {
  const CommandPalette({
    super.key,
    required this.onClose,
    this.apps = const [],
    this.sessions = const [],
    this.files = const [],
    this.pinnedAppIds = const {},
    this.isDarkMode = false,
    this.reducedMotion = false,
    this.standalone = false,
    this.onLaunchApp,
    this.onOpenInNewWindow,
    this.onTogglePinApp,
    this.onOpenAppSettings,
    this.onOpenSession,
    this.onOpenFile,
    this.onAttachFileToChat,
    this.onAskIno,
    this.onJoinCall,
    this.onCycleBarLayout,
    this.onSelectDensity,
    this.activeDensity,
    this.onToggleDarkMode,
    this.onToggleReducedMotion,
    this.onStartVoiceRecord,
    this.onSwitchMascot,
    this.onToggleCompanion,
    this.onCheckForUpdates,
    this.onInstallPackage,
    this.focusNonce = 0,
  });

  final VoidCallback onClose;
  final List<SmartAppTileSpec> apps;
  final List<CommandPaletteSessionRef> sessions;
  final List<CommandPaletteFileRef> files;
  final Set<String> pinnedAppIds;
  final bool isDarkMode;
  final bool reducedMotion;
  final bool standalone;
  final ValueChanged<String>? onLaunchApp;
  final ValueChanged<String>? onOpenInNewWindow;
  final ValueChanged<String>? onTogglePinApp;
  final ValueChanged<String>? onOpenAppSettings;
  final ValueChanged<String>? onOpenSession;
  final ValueChanged<String>? onOpenFile;
  final ValueChanged<String>? onAttachFileToChat;
  final ValueChanged<String>? onAskIno;
  final VoidCallback? onJoinCall;
  final VoidCallback? onCycleBarLayout;
  final ValueChanged<UiDensity>? onSelectDensity;
  final UiDensity? activeDensity;
  final VoidCallback? onToggleDarkMode;
  final VoidCallback? onToggleReducedMotion;
  final VoidCallback? onStartVoiceRecord;
  final ValueChanged<String>? onSwitchMascot;
  final VoidCallback? onToggleCompanion;
  final VoidCallback? onCheckForUpdates;
  final ValueChanged<CommandPaletteInstallTarget>? onInstallPackage;
  final int focusNonce;

  @override
  State<CommandPalette> createState() => _CommandPaletteState();
}

class _CommandPaletteState extends State<CommandPalette> {
  final _text = TextEditingController();
  final _focus = FocusNode();
  int _selectedIndex = 0;
  bool _actionsOpen = false;
  int _actionSelectedIndex = 0;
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

  void _onQueryChanged() => setState(() {
    _selectedIndex = 0;
    _actionsOpen = false;
    _actionSelectedIndex = 0;
  });

  @override
  void didUpdateWidget(covariant CommandPalette oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.apps != widget.apps ||
        oldWidget.sessions != widget.sessions ||
        oldWidget.files != widget.files ||
        oldWidget.pinnedAppIds != widget.pinnedAppIds ||
        oldWidget.isDarkMode != widget.isDarkMode ||
        oldWidget.reducedMotion != widget.reducedMotion ||
        oldWidget.activeDensity != widget.activeDensity ||
        oldWidget.onCycleBarLayout != widget.onCycleBarLayout ||
        oldWidget.onSelectDensity != widget.onSelectDensity ||
        oldWidget.onToggleDarkMode != widget.onToggleDarkMode ||
        oldWidget.onToggleReducedMotion != widget.onToggleReducedMotion) {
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
    'photocraft',
    'filmcraft',
    'vectorcraft',
    'lightcraft',
    'effectcraft',
    'designcraft',
    'soundcraft',
    'deckcraft',
    'figcraft',
    'pdfcraft',
    'wordcraft',
    'cadcraft',
    'gridcraft',
    'texturecraft',
    'materialcraft',
    'solidcraft',
    'markdraw',
    'data',
    'blender',
  ];

  static String _plainName(SmartAppTileSpec spec) =>
      switch (spec.id.trim().toLowerCase()) {
        'marketplace' => 'Marketplace',
        'vault' => 'Secret Vault',
        'creator' => 'Skill & Pack Builder',
        'notes' || 'rec' => 'Notes & Recorder',
        _ => spec.name,
      };

  static String _plainDetail(SmartAppTileSpec spec) =>
      switch (spec.id.trim().toLowerCase()) {
        'notes' || 'rec' => 'Scratchpad & live voice meeting transcription',
        'codebase' => 'Edit code, run tests, and review diffs',
        'files' => 'Browse local and encrypted workspace files',
        'figcraft' => 'Design UI kits, mockups, and visual assets',
        'filmcraft' => 'Edit video timelines and trim clips',
        'photocraft' => 'Retouch and compose layered images',
        'vectorcraft' => 'Vector illustration and Bézier artboards',
        'lightcraft' => 'RAW photo development and color grading',
        'effectcraft' => 'Motion graphics and VFX compositing',
        'designcraft' => 'Page layout and editorial publishing',
        'soundcraft' => 'Multi-track audio editing and mastering',
        'deckcraft' => 'Presentations and executive slide decks',
        'pdfcraft' => 'PDF editing, organization, and redaction',
        'wordcraft' => 'Rich documents and word processing',
        'cadcraft' => 'Parametric 2D/3D CAD drafting',
        'gridcraft' => 'Spreadsheets, tables, and live data models',
        'texturecraft' => '3D PBR texture painting',
        'materialcraft' => 'Procedural PBR material graphs',
        'solidcraft' => '3D modeling, sculpting, and scenes',
        'markdraw' => 'Architecture diagrams and visual canvases',
        'data' => 'SQL analytics, tables, and charts',
        'marketplace' => 'Install apps, skills, and knowledge packs',
        'vault' => 'Hardware-locked API keys and credentials',
        'creator' => 'Author and package reusable skills and packs',
        'settings' => 'Models, Memory, Companion, and Secret Vault',
        'ino' || 'chat' => 'Chat with Ino and manage sessions',
        _ =>
          (spec.description ?? '').trim().isNotEmpty
              ? spec.description!.trim()
              : '${spec.category} tool',
      };

  static String _sectionForApp(SmartAppTileSpec spec) {
    final lower = spec.id.trim().toLowerCase();
    if (_pinnedIds.contains(lower)) return 'Pinned';
    final cat = spec.category.trim().toLowerCase();
    if (_studioIds.contains(lower) || cat == 'studio' || cat == 'studios') {
      return 'Studios';
    }
    return 'System';
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildPalette(context);
}
