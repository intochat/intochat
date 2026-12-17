import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_workspace_controller.dart';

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
      child: Material(
        color: UiColors.transparent,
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
    ),
  );
}

Color _sheetBarrier(BuildContext context) {
  final c = UiColors.of(context);
  final isDark = Theme.of(context).brightness == Brightness.dark;
  return c.surfaceInk.withValues(alpha: isDark ? 0.5 : 0.28);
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

class _NewTextFileDialog extends StatefulWidget {
  const _NewTextFileDialog({required this.onCreate});

  final Future<void> Function(String name, String content) onCreate;

  @override
  State<_NewTextFileDialog> createState() => _NewTextFileDialogState();
}

class _NewTextFileDialogState extends State<_NewTextFileDialog> {
  final _nameCtrl = TextEditingController();
  final _contentCtrl = TextEditingController();
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _nameCtrl.dispose();
    _contentCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final name = _nameCtrl.text.trim();
    if (name.isEmpty) {
      setState(() => _error = 'Enter a file name.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.onCreate(name, _contentCtrl.text);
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
      semanticLabel: 'New Text File',
      child: _dialogFrame(
        context,
        title: 'New Text File',
        width: 480,
        body: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            UiMixField(
              label: 'File name',
              controller: _nameCtrl,
              placeholder: 'notes.md',
              error: _error,
              autofocus: true,
              enabled: !_busy,
              fieldKey: const ValueKey('files-dialog-text-name'),
            ),
            const SizedBox(height: 12),
            UiMixField(
              label: 'Content',
              controller: _contentCtrl,
              placeholder: 'Write text content…',
              multiline: true,
              enabled: !_busy,
              fieldKey: const ValueKey('files-dialog-text-content'),
            ),
          ],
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
            key: const ValueKey('files-dialog-text-create'),
            label: _busy ? 'Saving…' : 'Create File',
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

Future<void> showTrashConfirmDialog(
  BuildContext context, {
  required int count,
  required String primaryName,
  required Future<void> Function() onConfirm,
}) async {
  var busy = false;
  final c = UiColors.of(context);
  final prompt = count == 1
      ? 'Move "$primaryName" to Trash?'
      : 'Move $count selected items to Trash?';
  await showNakedDialog<void>(
    context: context,
    barrierColor: _sheetBarrier(context),
    builder: (dialogContext) => StatefulBuilder(
      builder: (context, setState) => NakedDialog(
        semanticLabel: 'Move to Trash',
        child: _dialogFrame(
          context,
          title: 'Move to Trash',
          body: Text(prompt, style: UiType.textStyle(14, color: c.textBody)),
          actions: [
            UiMixButton.preset(
              label: 'Cancel',
              style: UiMixButtonStyle.secondary,
              compact: true,
              enabled: !busy,
              onPressed: () => Navigator.of(dialogContext).pop(),
            ),
            UiMixButton.preset(
              key: const ValueKey('files-dialog-trash-confirm'),
              label: busy ? 'Moving…' : 'Move to Trash',
              style: UiMixButtonStyle.danger,
              compact: true,
              enabled: !busy,
              onPressed: () async {
                setState(() => busy = true);
                try {
                  await onConfirm();
                  if (dialogContext.mounted) Navigator.of(dialogContext).pop();
                } catch (_) {
                  if (dialogContext.mounted) setState(() => busy = false);
                }
              },
            ),
          ],
        ),
      ),
    ),
  );
}

Future<void> showOperationsDialog(
  BuildContext context, {
  required FilesWorkspaceController controller,
}) async {
  await showNakedDialog<void>(
    context: context,
    barrierColor: _sheetBarrier(context),
    builder: (dialogContext) => ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final c = UiColors.of(context);
        final ops = controller.operations;
        return NakedDialog(
          semanticLabel: 'File Operations',
          child: _dialogFrame(
            context,
            title: 'File Operations',
            width: 440,
            body: ops.isEmpty
                ? Text(
                    'No active or recent operations.',
                    style: UiType.textStyle(13.5, color: c.textMuted),
                  )
                : Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (final op in ops)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 10),
                          child: Row(
                            children: [
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(
                                      op.label,
                                      style: UiType.textStyle(
                                        13,
                                        weight: FontWeight.w500,
                                        color: c.textStrong,
                                      ),
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                    const SizedBox(height: 4),
                                    LinearProgressIndicator(
                                      value: op.done ? 1.0 : op.fraction,
                                      minHeight: 4,
                                      backgroundColor: c.surfaceSunk,
                                      valueColor: AlwaysStoppedAnimation(
                                        op.failed ? c.error : c.accent,
                                      ),
                                    ),
                                    if (op.status.isNotEmpty) ...[
                                      const SizedBox(height: 2),
                                      Text(
                                        op.status,
                                        style: UiType.textStyle(
                                          11.5,
                                          color: c.textMuted,
                                        ),
                                      ),
                                    ],
                                  ],
                                ),
                              ),
                              if (op.isActive) ...[
                                const SizedBox(width: 8),
                                UiMixIconButton(
                                  icon: LucideIcons.x,
                                  tooltip: 'Cancel operation',
                                  onPressed: () =>
                                      controller.cancelOperation(op.id),
                                ),
                              ],
                            ],
                          ),
                        ),
                    ],
                  ),
            actions: [
              UiMixButton.preset(
                label: 'Close',
                style: UiMixButtonStyle.secondary,
                compact: true,
                onPressed: () => Navigator.of(dialogContext).pop(),
              ),
            ],
          ),
        );
      },
    ),
  );
}
