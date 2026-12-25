part of 'notes_recorder_window.dart';

extension _NotesRecorderMemoryPart on _NotesRecorderWindowState {
  BrainSessionController? get _effectiveSession =>
      widget.session ?? (mounted ? BrainSessionScope.maybeOf(context) : null);

  Future<void> _persistToMemory(
    String title,
    String transcript,
    Duration duration,
  ) async {
    try {
      if (widget.onSaveToMemory case final save?) {
        await save(title, transcript, duration);
        return;
      }
      final session = _effectiveSession;
      if (session == null) return;
      if (duration < widget.memoryAutoSaveThreshold) return;
      final summary = '[source:recorder] $title: $transcript';
      await session.callNeuron(
        'ai.brain-memory',
        'main',
        'RememberFactOrRule',
        [summary],
      );
    } catch (_) {
      if (!mounted) return;
      _rebuild(() => _statusMessage = 'Saved locally (Memory offline)');
    }
  }

  void _onMemoryQueryChanged(String value) {
    final trimmed = value.trim();
    _rebuild(() {
      _searchQuery = trimmed;
      if (trimmed.isEmpty) {
        _memoryHits = const [];
        _searchingMemory = false;
      }
    });
    _searchDebounce?.cancel();
    if (trimmed.isEmpty) return;
    _searchDebounce = Timer(
      const Duration(milliseconds: 180),
      () => unawaited(_executeMemorySearch(trimmed)),
    );
  }

  Future<void> _executeMemorySearch(String query) async {
    if (!mounted) return;
    _rebuild(() => _searchingMemory = true);
    try {
      final hits = await _fetchMemoryHits(query);
      if (!mounted || _searchQuery != query) return;
      _rebuild(() {
        _memoryHits = hits;
        _searchingMemory = false;
      });
    } catch (_) {
      if (!mounted || _searchQuery != query) return;
      _rebuild(() {
        _memoryHits = const [];
        _searchingMemory = false;
      });
    }
  }

  static MemorySearchHitItem _hitFromWire(Map<String, dynamic> raw) =>
      MemorySearchHitItem(
        refId: '${raw['ref'] ?? raw['id'] ?? ''}',
        scope: '${raw['scope'] ?? 'owner'}',
        kind: '${raw['kind'] ?? 'memory'}',
        snippet: '${raw['snippet'] ?? raw['text'] ?? ''}',
        score: raw['score'] is num ? (raw['score'] as num).toDouble() : 0.0,
      );

  Future<List<MemorySearchHitItem>> _fetchMemoryHits(String query) async {
    if (widget.onSearchMemory case final search?) {
      return search(query);
    }
    final session = _effectiveSession;
    if (session == null) return const [];
    final reply = await session.callNeuron(
      'ai.brain-memory',
      'main',
      'SearchMemory',
      [query, 8],
    );
    final rawList = reply?['value'] ?? reply?['items'] ?? reply?['hits'];
    if (rawList is! List) return const [];
    return [
      for (final item in rawList.whereType<Map<Object?, Object?>>())
        _hitFromWire(Map<String, dynamic>.from(item)),
    ];
  }

  void _insertMemorySnippet(MemorySearchHitItem hit) {
    final addition = '\n> [${hit.kind} · ${hit.scope}] ${hit.snippet}\n';
    _rebuild(() {
      _active.body = '${_bodyController.text}$addition';
      _active.updatedAt = DateTime.now();
      _bodyController.text = _active.body;
    });
  }

  Widget _buildMemorySearchField(UiColors c) => Padding(
    padding: const EdgeInsets.fromLTRB(10, 0, 10, 8),
    child: UiMixField(
      key: const ValueKey('notes-memory-search-input'),
      label: '',
      controller: _memorySearchController,
      leadingIcon: 'search',
      placeholder: 'Search notes & Memory',
      clearable: true,
      onChanged: _onMemoryQueryChanged,
    ),
  );

  Widget _buildSidebarList(UiColors c) {
    final q = _searchQuery.toLowerCase();
    final matchingNotes = [
      for (var i = 0; i < _notes.length; i++)
        if (q.isEmpty ||
            _notes[i].title.toLowerCase().contains(q) ||
            _notes[i].body.toLowerCase().contains(q))
          i,
    ];
    return ListView(
      children: [
        for (final idx in matchingNotes) _buildNoteRow(c, idx, _notes[idx]),
        if (_searchQuery.isNotEmpty) _buildMemoryResultsSection(c),
      ],
    );
  }

  Widget _buildNoteRow(UiColors c, int index, _NoteEntry note) {
    final selected = index == _selectedIndex;
    return GestureDetector(
      onTap: () => _selectNote(index),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
          color: selected
              ? c.accent.withValues(alpha: 0.12)
              : UiColors.transparent,
          child: Text(
            note.title.isEmpty ? 'Untitled' : note.title,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(
              13,
              weight: selected ? FontWeight.w600 : FontWeight.w400,
              color: c.textStrong,
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildMemoryResultsSection(UiColors c) => Container(
    key: const ValueKey('notes-memory-results'),
    padding: const EdgeInsets.fromLTRB(12, 10, 12, 8),
    decoration: BoxDecoration(
      border: Border(top: BorderSide(color: c.borderHairline)),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          'MEMORY',
          style: UiType.textStyle(
            11,
            weight: FontWeight.w700,
            color: c.textMuted,
          ),
        ),
        const SizedBox(height: 6),
        if (_searchingMemory)
          Text(
            'Searching Memory…',
            style: UiType.textStyle(12, color: c.textMuted),
          )
        else if (_memoryHits.isEmpty)
          Text(
            'No matching memories.',
            style: UiType.textStyle(12, color: c.textMuted),
          )
        else
          for (final hit in _memoryHits) _buildMemoryHitTile(c, hit),
      ],
    ),
  );

  Widget _buildMemoryHitTile(UiColors c, MemorySearchHitItem hit) =>
      GestureDetector(
        key: ValueKey('notes-memory-hit:${hit.refId}'),
        onTap: () => _insertMemorySnippet(hit),
        child: MouseRegion(
          cursor: SystemMouseCursors.click,
          child: Container(
            margin: const EdgeInsets.only(bottom: 6),
            padding: const EdgeInsets.all(8),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(8),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  '${hit.kind} · ${hit.scope}',
                  style: UiType.textStyle(
                    11,
                    weight: FontWeight.w600,
                    color: c.accent,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  hit.snippet,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12, color: c.textStrong),
                ),
              ],
            ),
          ),
        ),
      );

  Widget _buildStatusBanner(UiColors c) => Container(
    key: const ValueKey('notes-recording-status'),
    padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
    decoration: BoxDecoration(
      color: _lastClipSavedToMemory ? c.doneBg : c.surfaceSunk,
      border: Border(bottom: BorderSide(color: c.borderHairline)),
    ),
    child: Row(
      children: [
        Icon(
          _lastClipSavedToMemory ? LucideIcons.check : LucideIcons.mic,
          size: 13,
          color: _lastClipSavedToMemory ? c.done : c.textMuted,
        ),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            _statusMessage!,
            style: UiType.textStyle(
              12,
              weight: FontWeight.w500,
              color: c.textBody,
            ),
          ),
        ),
        if (!_lastClipSavedToMemory && _lastOneOffTranscript != null)
          GestureDetector(
            key: const ValueKey('notes-promote-memory-button'),
            onTap: () {
              final text = _lastOneOffTranscript!;
              _rebuild(() {
                _lastClipSavedToMemory = true;
                _lastOneOffTranscript = null;
                _statusMessage = 'Saved to Memory';
              });
              unawaited(
                _persistToMemory(
                  _active.title,
                  text,
                  widget.memoryAutoSaveThreshold,
                ),
              );
            },
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: Text(
                'Save to Memory',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.accent,
                ),
              ),
            ),
          ),
      ],
    ),
  );
}
