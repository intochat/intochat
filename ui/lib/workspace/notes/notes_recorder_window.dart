import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

class NotesRecorderWindow extends StatefulWidget {
  const NotesRecorderWindow({
    super.key,
    this.onStartVoiceDictation,
    this.onAskIno,
  });

  final VoidCallback? onStartVoiceDictation;
  final ValueChanged<String>? onAskIno;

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

  late final TextEditingController _titleController;
  late final TextEditingController _bodyController;
  late final FocusNode _titleFocusNode;
  late final FocusNode _bodyFocusNode;

  _NoteEntry get _active => _notes[_selectedIndex];

  @override
  void initState() {
    super.initState();
    _titleController = TextEditingController(text: _active.title);
    _bodyController = TextEditingController(text: _active.body);
    _titleFocusNode = FocusNode();
    _bodyFocusNode = FocusNode();
  }

  @override
  void dispose() {
    _recordTimer?.cancel();
    _titleController.dispose();
    _bodyController.dispose();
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
      _recordTimer?.cancel();
      _recordTimer = null;
      final stamp = _formatDuration(_elapsed);
      final transcriptLine =
          '\n> [Voice note · $stamp] Captured meeting memo.\n';
      setState(() {
        _recording = false;
        _elapsed = Duration.zero;
        _active.body = '${_bodyController.text}$transcriptLine';
        _active.updatedAt = DateTime.now();
        _bodyController.text = _active.body;
      });
      return;
    }
    widget.onStartVoiceDictation?.call();
    setState(() {
      _recording = true;
      _elapsed = Duration.zero;
    });
    _recordTimer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (!mounted) return;
      setState(() => _elapsed += const Duration(seconds: 1));
    });
  }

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
          Container(
            width: 220,
            decoration: BoxDecoration(
              color: c.surfaceElevated,
              border: Border(right: BorderSide(color: c.borderHairline)),
            ),
            child: Column(
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(12, 12, 12, 8),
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
                ),
                Expanded(
                  child: ListView.builder(
                    itemCount: _notes.length,
                    itemBuilder: (context, index) {
                      final note = _notes[index];
                      final selected = index == _selectedIndex;
                      return GestureDetector(
                        onTap: () => _selectNote(index),
                        child: MouseRegion(
                          cursor: SystemMouseCursors.click,
                          child: Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 12,
                              vertical: 9,
                            ),
                            color: selected
                                ? c.accent.withValues(alpha: 0.12)
                                : UiColors.transparent,
                            child: Text(
                              note.title.isEmpty ? 'Untitled' : note.title,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(
                                13,
                                weight: selected
                                    ? FontWeight.w600
                                    : FontWeight.w400,
                                color: c.textStrong,
                              ),
                            ),
                          ),
                        ),
                      );
                    },
                  ),
                ),
              ],
            ),
          ),
          Expanded(
            child: Column(
              children: [
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 10,
                  ),
                  decoration: BoxDecoration(
                    border: Border(bottom: BorderSide(color: c.borderHairline)),
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: EditableText(
                          key: const ValueKey('notes-title-input'),
                          controller: _titleController,
                          focusNode: _titleFocusNode,
                          style: UiType.textStyle(
                            16,
                            weight: FontWeight.w600,
                            color: c.textStrong,
                          ),
                          cursorColor: c.accent,
                          backgroundCursorColor: c.surfaceSunk,
                          selectionColor: c.accent.withValues(alpha: 0.25),
                          onChanged: (v) {
                            setState(() {
                              _active.title = v;
                              _active.updatedAt = DateTime.now();
                            });
                          },
                        ),
                      ),
                      const SizedBox(width: 8),
                      UiMixButton(
                        key: const ValueKey('notes-record-button'),
                        preset: _recording
                            ? UiMixButtonStyle.dangerPrimary
                            : UiMixButtonStyle.primary,
                        compact: true,
                        onPressed: _toggleRecording,
                        iconData: _recording
                            ? LucideIcons.square
                            : LucideIcons.mic,
                        label: _recording
                            ? 'Stop (${_formatDuration(_elapsed)})'
                            : 'Dictate',
                      ),
                      if (widget.onAskIno != null) ...[
                        const SizedBox(width: 8),
                        UiMixButton(
                          key: const ValueKey('notes-ask-ino-button'),
                          preset: UiMixButtonStyle.secondary,
                          compact: true,
                          onPressed: () {
                            final text = _bodyController.text.trim();
                            if (text.isNotEmpty) widget.onAskIno!(text);
                          },
                          iconData: LucideIcons.sparkles,
                          label: 'Ask Ino',
                        ),
                      ],
                    ],
                  ),
                ),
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
            ),
          ),
        ],
      ),
    );
  }
}
