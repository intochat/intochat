import 'package:flutter/material.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import 'living_mascot.dart';

/// Compact interactive showcase for previewing all 10 mascots across all 100
/// [MascotAssistantState] values at 120px and 88px.
final class MascotStateShowcase extends StatefulWidget {
  const MascotStateShowcase({
    super.key,
    this.initialMascot = MascotId.ino,
    this.initialState = MascotAssistantState.idle,
  });

  final MascotId initialMascot;
  final MascotAssistantState initialState;

  @override
  State<MascotStateShowcase> createState() => _MascotStateShowcaseState();
}

class _MascotStateShowcaseState extends State<MascotStateShowcase> {
  late MascotId _selectedMascot = widget.initialMascot;
  late MascotAssistantState _selectedState = widget.initialState;
  final TextEditingController _searchController = TextEditingController();
  String _query = '';

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  List<MascotAssistantState> get _filteredStates {
    final q = _query.trim().toLowerCase();
    if (q.isEmpty) return MascotAssistantState.values;
    return MascotAssistantState.values
        .where(
          (s) =>
              s.id.contains(q) ||
              s.label.toLowerCase().contains(q) ||
              s.baseExpression.name.contains(q),
        )
        .toList(growable: false);
  }

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final profile = MascotPersonas.of(_selectedMascot);
    final filtered = _filteredStates;

    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: colors.surface,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: colors.hairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          // Live preview stage: 120px + 88px
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
            decoration: BoxDecoration(
              color: colors.recessed,
              borderRadius: BorderRadius.circular(12),
              border: Border.all(color: colors.hairline),
            ),
            child: Column(
              children: [
                Row(
                  mainAxisAlignment: MainAxisAlignment.center,
                  crossAxisAlignment: CrossAxisAlignment.end,
                  children: [
                    Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        LivingMascot(
                          mascot: _selectedMascot,
                          assistantState: _selectedState,
                          size: 120,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          '120px',
                          style: UiType.textStyle(
                            11,
                            color: colors.muted,
                            weight: FontWeight.w500,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(width: 28),
                    Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        LivingMascot(
                          mascot: _selectedMascot,
                          assistantState: _selectedState,
                          size: 88,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          '88px',
                          style: UiType.textStyle(
                            11,
                            color: colors.muted,
                            weight: FontWeight.w500,
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                Text(
                  '${profile.displayName} · ${_selectedState.label}',
                  style: UiType.textStyle(
                    13,
                    color: colors.ink,
                    weight: FontWeight.w600,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  'id: ${_selectedState.id} · base: ${_selectedState.baseExpression.name}'
                  '${_selectedState.overlayMarker != null ? ' · overlay: ${_selectedState.overlayMarker}' : ''}',
                  style: UiType.textStyle(11, color: colors.muted),
                ),
              ],
            ),
          ),
          const SizedBox(height: 12),

          // Mascot picker (all 10 mascots)
          Wrap(
            spacing: 6,
            runSpacing: 6,
            children: [
              for (final mascot in MascotPersonas.all)
                ChoiceChip(
                  label: Text(mascot.displayName),
                  selected: mascot.id == _selectedMascot,
                  selectedColor: mascot.accentColor.withValues(alpha: 0.18),
                  side: BorderSide(
                    color: mascot.id == _selectedMascot
                        ? mascot.accentColor
                        : colors.hairline,
                  ),
                  labelStyle: UiType.textStyle(
                    12,
                    color: mascot.id == _selectedMascot
                        ? mascot.accentColor
                        : colors.ink,
                    weight: mascot.id == _selectedMascot
                        ? FontWeight.w600
                        : FontWeight.w500,
                  ),
                  onSelected: (_) =>
                      setState(() => _selectedMascot = mascot.id),
                ),
            ],
          ),
          const SizedBox(height: 12),

          // Search / filter bar for 100 states
          TextField(
            controller: _searchController,
            onChanged: (value) => setState(() => _query = value),
            style: UiType.textStyle(13, color: colors.ink),
            decoration: InputDecoration(
              isDense: true,
              hintText:
                  'Filter ${MascotAssistantState.values.length} states (id, label, expression)…',
              hintStyle: UiType.textStyle(12.5, color: colors.muted),
              prefixIcon: Icon(Icons.search, size: 18, color: colors.muted),
              suffixIcon: _query.isEmpty
                  ? null
                  : IconButton(
                      icon: Icon(Icons.close, size: 16, color: colors.muted),
                      onPressed: () {
                        _searchController.clear();
                        setState(() => _query = '');
                      },
                    ),
              filled: true,
              fillColor: colors.recessed,
              border: OutlineInputBorder(
                borderRadius: BorderRadius.circular(10),
                borderSide: BorderSide(color: colors.hairline),
              ),
              enabledBorder: OutlineInputBorder(
                borderRadius: BorderRadius.circular(10),
                borderSide: BorderSide(color: colors.hairline),
              ),
            ),
          ),
          const SizedBox(height: 10),

          // Filtered state chips
          ConstrainedBox(
            constraints: const BoxConstraints(maxHeight: 220),
            child: SingleChildScrollView(
              child: Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  for (final state in filtered)
                    ChoiceChip(
                      label: Text(state.label),
                      selected: state == _selectedState,
                      selectedColor: profile.accentColor.withValues(
                        alpha: 0.16,
                      ),
                      side: BorderSide(
                        color: state == _selectedState
                            ? profile.accentColor
                            : colors.hairline,
                      ),
                      labelStyle: UiType.textStyle(
                        11.5,
                        color: state == _selectedState
                            ? profile.accentColor
                            : colors.ink,
                        weight: state == _selectedState
                            ? FontWeight.w600
                            : FontWeight.w400,
                      ),
                      onSelected: (_) => setState(() => _selectedState = state),
                    ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
