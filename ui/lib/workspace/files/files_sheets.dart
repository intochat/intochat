import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_workspace_controller.dart';

part 'files_sheets_dialogs.dart';

Widget _dialogFrame(
  BuildContext context, {
  required String title,
  required Widget body,
  required List<Widget> actions,
  double width = 460,
}) {
  final c = UiColors.of(context);
  final tokens = UiTokens.of(context);
  return Center(
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Container(
        width: width,
        constraints: const BoxConstraints(maxWidth: 520, maxHeight: 560),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.panel),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.xl(c),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 18, 16, 12),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      title,
                      style: UiType.displayStyle(
                        20,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  UiMixIconButton(
                    icon: LucideIcons.x,
                    tooltip: 'Close',
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Flexible(
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(24, 16, 24, 20),
                child: body,
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 14, 24, 16),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  for (var i = 0; i < actions.length; i++) ...[
                    if (i > 0) const SizedBox(width: 8),
                    actions[i],
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    ),
  );
}

Color _sheetBarrier(BuildContext context) {
  final c = UiColors.of(context);
  return c.scrim;
}

Future<void> showNewFolderDialog(
  BuildContext context, {
  required Future<void> Function(String name) onCreate,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _sheetBarrier(context),
  builder: (_) => _SingleInputDialog(
    title: 'New Folder',
    fieldLabel: 'Folder name',
    placeholder: 'Untitled folder',
    emptyError: 'Enter a folder name.',
    submitLabel: 'Create',
    busyLabel: 'Creating…',
    fieldKey: const ValueKey('files-dialog-folder-name'),
    submitKey: const ValueKey('files-dialog-folder-create'),
    onSubmit: onCreate,
  ),
);

Future<void> showNewTextFileDialog(
  BuildContext context, {
  required Future<void> Function(String name, String content) onCreate,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _sheetBarrier(context),
  builder: (_) => _NewTextFileDialog(onCreate: onCreate),
);

Future<void> showRenameDialog(
  BuildContext context, {
  required String currentName,
  required Future<void> Function(String newName) onRename,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: _sheetBarrier(context),
  builder: (_) => _SingleInputDialog(
    title: 'Rename',
    fieldLabel: 'New name',
    initialValue: currentName,
    emptyError: 'Enter a new name.',
    submitLabel: 'Rename',
    busyLabel: 'Renaming…',
    fieldKey: const ValueKey('files-dialog-rename-input'),
    submitKey: const ValueKey('files-dialog-rename-submit'),
    onSubmit: onRename,
  ),
);

class _SingleInputDialog extends StatefulWidget {
  const _SingleInputDialog({
    required this.title,
    required this.fieldLabel,
    required this.emptyError,
    required this.submitLabel,
    required this.busyLabel,
    required this.fieldKey,
    required this.submitKey,
    required this.onSubmit,
    this.placeholder,
    this.initialValue = '',
  });

  final String title;
  final String fieldLabel;
  final String? placeholder;
  final String initialValue;
  final String emptyError;
  final String submitLabel;
  final String busyLabel;
  final Key fieldKey;
  final Key submitKey;
  final Future<void> Function(String value) onSubmit;

  @override
  State<_SingleInputDialog> createState() => _SingleInputDialogState();
}

class _SingleInputDialogState extends State<_SingleInputDialog> {
  late final TextEditingController _ctrl = TextEditingController(
    text: widget.initialValue,
  );
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final value = _ctrl.text.trim();
    if (value.isEmpty) {
      setState(() => _error = widget.emptyError);
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.onSubmit(value);
      if (mounted) Navigator.of(context).pop();
    } catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = '$e';
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return NakedDialog(
      semanticLabel: widget.title,
      child: _dialogFrame(
        context,
        title: widget.title,
        body: UiMixField(
          label: widget.fieldLabel,
          controller: _ctrl,
          placeholder: widget.placeholder,
          error: _error,
          autofocus: true,
          enabled: !_busy,
          fieldKey: widget.fieldKey,
          onSubmitted: (_) => _submit(),
        ),
        actions: [
          UiMixButton.preset(
            label: 'Cancel',
            style: UiMixButtonStyle.secondary,
            compact: true,
            enabled: !_busy,
            onPressed: () => Navigator.of(context).pop(),
          ),
          UiMixButton.preset(
            key: widget.submitKey,
            label: _busy ? widget.busyLabel : widget.submitLabel,
            style: UiMixButtonStyle.primary,
            compact: true,
            enabled: !_busy,
            onPressed: _submit,
          ),
        ],
      ),
    );
  }
}
