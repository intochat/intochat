import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'notes_recorder_memory_part.dart';

class MemorySearchHitItem {
  const MemorySearchHitItem({
    required this.refId,
    required this.scope,
    required this.kind,
    required this.snippet,
    this.score = 0.0,
  });

  final String refId;
  final String scope;
  final String kind;
  final String snippet;
  final double score;
}

class NotesRecorderWindow extends StatefulWidget {
  const NotesRecorderWindow({
    super.key,
    this.onStartVoiceDictation,
    this.onAskIno,
    this.onSaveToMemory,
    this.onDictationDrop,
    this.onSearchMemory,
    this.session,
    this.memoryAutoSaveThreshold = const Duration(seconds: 20),
  });

  final VoidCallback? onStartVoiceDictation;
  final ValueChanged<String>? onAskIno;
  final Future<void> Function(
    String title,
    String transcript,
    Duration duration,
  )?
  onSaveToMemory;
  final ValueChanged<String>? onDictationDrop;
  final Future<List<MemorySearchHitItem>> Function(String query)?
  onSearchMemory;
  final BrainSessionController? session;
  final Duration memoryAutoSaveThreshold;

  @override
  State<NotesRecorderWindow> createState() => _NotesRecorderWindowState();
}

class _NoteEntry {
  _NoteEntry({
    required this.id,
    required this.title,
    required this.body,
    required this.updatedAt,
  });

  final String id;
  String title;
  String body;
  DateTime updatedAt;
}

class _NotesRecorderWindowState extends State<NotesRecorderWindow> {
  final List<_NoteEntry> _notes = <_NoteEntry>[
    _NoteEntry(
      id: 'welcome',
      title: 'Quick Scratchpad',
      body: '# Scratchpad\n\nCapture ideas, meeting notes, or voice memos here.\n',
      updatedAt: DateTime.now(),
    ),
  ];

  int _selectedIndex = 0;
  bool _recording = false;
  Duration _elapsed = Duration.zero;
  Timer? _recordTimer;
  Timer? _searchDebounce;
  String _searchQuery = '';
  bool _searchingMemory = false;
  List<MemorySearchHitItem> _memoryHits = const [];
  String? _statusMessage;
  bool _lastClipSavedToMemory = false;
  String? _lastOneOffTranscript;

  late final TextEditingController _titleController;
  late final TextEditingController _bodyController;
  late final TextEditingController _memorySearchController;
  late final FocusNode _titleFocusNode;
  late final FocusNode _bodyFocusNode;

  _NoteEntry get _active => _notes[_selectedIndex];

  @override
  void initState() {
    super.initState();
    _titleController = TextEditingController(text: _active.title);
    _bodyController = TextEditingController(text: _active.body);
    _memorySearchController = TextEditingController();
    _titleFocusNode = FocusNode();
    _bodyFocusNode = FocusNode();
  }

  @override
  void dispose() {
    _recordTimer?.cancel();
    _searchDebounce?.cancel();
    _titleController.dispose();
    _bodyController.dispose();
    _memorySearchController.dispose();
    _titleFocusNode.dispose();
    _bodyFocusNode.dispose();
    super.dispose();
  }

  void _selectNote(int index) {
    if (index == _selectedIndex || index < 0 || index >= _notes.length) return;
    setState(() {
      _selectedIndex = index;
      _titleController.text = _active.title;
      _bodyController.text = _active.body;
    });
  }

  void _createNote() {
    final now = DateTime.now();
    final entry = _NoteEntry(
      id: 'note-${now.microsecondsSinceEpoch}',
      title: 'Untitled Note ${_notes.length + 1}',
      body: '',
      updatedAt: now,
    );
    setState(() {
      _notes.insert(0, entry);
      _selectedIndex = 0;
      _titleController.text = entry.title;
      _bodyController.text = entry.body;
    });
  }

  void _toggleRecording() {
    if (_recording) {
      _stopAndRouteRecording();
      return;
    }
    widget.onStartVoiceDictation?.call();
    setState(() {
      _recording = true;
      _elapsed = Duration.zero;
      _statusMessage = null;
      _lastClipSavedToMemory = false;
      _lastOneOffTranscript = null;
    });
    _recordTimer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (!mounted) return;
      setState(() => _elapsed += const Duration(seconds: 1));
    });
  }

  void _stopAndRouteRecording() {
    _recordTimer?.cancel();
    _recordTimer = null;
    final recorded = _elapsed;
    final stamp = _formatDuration(recorded);
    final shouldSaveToMemory = recorded > widget.memoryAutoSaveThreshold;
    final transcript = shouldSaveToMemory
        ? 'Captured meeting memo ($stamp).'
        : 'One-off dictation ($stamp).';
    final line = '\n> [Voice note · $stamp] $transcript\n';
    setState(() {
      _recording = false;
      _elapsed = Duration.zero;
      _active.body = '${_bodyController.text}$line';
      _active.updatedAt = DateTime.now();
      _bodyController.text = _active.body;
      _lastClipSavedToMemory = shouldSaveToMemory;
      _lastOneOffTranscript = shouldSaveToMemory ? null : transcript;
      _statusMessage = shouldSaveToMemory
          ? 'Saved to Memory ($stamp)'
          : 'One-off dictation · not saved to Memory';
    });
    if (shouldSaveToMemory) {
      unawaited(_persistToMemory(_active.title, transcript, recorded));
    } else {
      widget.onDictationDrop?.call(transcript);
    }
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  static String _formatDuration(Duration d) {
    final mm = d.inMinutes.remainder(60).toString().padLeft(2, '0');
    final ss = d.inSeconds.remainder(60).toString().padLeft(2, '0');
    return '$mm:$ss';
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: const ValueKey('notes-recorder-window'),
      color: c.surface,
      child: Row(
        children: [
          _buildSidebar(c),
          Expanded(child: _buildEditorColumn(c)),
        ],
      ),
    );
  }

  Widget _buildSidebar(UiColors c) => Container(
    width: 236,
    decoration: BoxDecoration(
      color: c.surfaceElevated,
      border: Border(right: BorderSide(color: c.borderHairline)),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _buildSidebarHeader(c),
        _buildMemorySearchField(c),
        Expanded(child: _buildSidebarList(c)),
      ],
    ),
  );

  Widget _buildSidebarHeader(UiColors c) => Padding(
    padding: const EdgeInsets.fromLTRB(12, 12, 12, 6),
    child: Row(
      children: [
        Expanded(
          child: Text(
            'Notes & Recorder',
            style: UiType.textStyle(
              14,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
        ),
        UiMixIconButton(
          key: const ValueKey('notes-new-button'),
          tooltip: 'New Note',
          icon: LucideIcons.plus,
          iconSize: 16,
          iconColor: c.textStrong,
          onPressed: _createNote,
        ),
      ],
    ),
  );

  Widget _buildEditorColumn(UiColors c) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      _buildEditorToolbar(c),
      if (_statusMessage != null) _buildStatusBanner(c),
      Expanded(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: EditableText(
            key: const ValueKey('notes-body-input'),
            controller: _bodyController,
            focusNode: _bodyFocusNode,
            maxLines: null,
            expands: true,
            style: UiType.textStyle(14, color: c.textStrong),
            cursorColor: c.accent,
            backgroundCursorColor: c.surfaceSunk,
            selectionColor: c.accent.withValues(alpha: 0.25),
            onChanged: (v) {
              _active.body = v;
              _active.updatedAt = DateTime.now();
            },
          ),
        ),
      ),
    ],
  );

  Widget _buildEditorToolbar(UiColors c) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
    decoration: BoxDecoration(
      border: Border(bottom: BorderSide(color: c.borderHairline)),
    ),
    child: Row(
      children: [
        Expanded(child: _buildTitleField(c)),
        const SizedBox(width: 8),
        _buildRecordButton(),
        if (widget.onAskIno != null) ...[
          const SizedBox(width: 8),
          _buildAskInoButton(),
        ],
      ],
    ),
  );

  Widget _buildTitleField(UiColors c) => EditableText(
    key: const ValueKey('notes-title-input'),
    controller: _titleController,
    focusNode: _titleFocusNode,
    style: UiType.textStyle(16, weight: FontWeight.w600, color: c.textStrong),
    cursorColor: c.accent,
    backgroundCursorColor: c.surfaceSunk,
    selectionColor: c.accent.withValues(alpha: 0.25),
    onChanged: (v) {
      setState(() {
        _active.title = v;
        _active.updatedAt = DateTime.now();
      });
    },
  );

  Widget _buildRecordButton() => UiMixButton(
    key: const ValueKey('notes-record-button'),
    preset: _recording
        ? UiMixButtonStyle.dangerPrimary
        : UiMixButtonStyle.primary,
    compact: true,
    onPressed: _toggleRecording,
    iconData: _recording ? LucideIcons.square : LucideIcons.mic,
    label: _recording ? 'Stop (${_formatDuration(_elapsed)})' : 'Dictate',
  );

  Widget _buildAskInoButton() => UiMixButton(
    key: const ValueKey('notes-ask-ino-button'),
    preset: UiMixButtonStyle.secondary,
    compact: true,
    onPressed: () {
      final text = _bodyController.text.trim();
      if (text.isNotEmpty) widget.onAskIno!(text);
    },
    iconData: LucideIcons.sparkles,
    label: 'Ask Ino',
  );
}
