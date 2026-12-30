import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcShortcutEntry {
  const IcShortcutEntry({
    required this.label,
    required this.description,
    required this.keys,
  });

  final String label;
  final String description;
  final List<String> keys;
}

/// Pure Sovereign keyboard shortcuts reference overlay.
final class IcShortcutsOverlay extends StatelessWidget {
  const IcShortcutsOverlay({
    super.key,
    this.onClose,
    this.onOpenDocs,
    this.onReportIssue,
    this.entries = defaultEntries,
  });

  static const List<IcShortcutEntry> defaultEntries = [
    IcShortcutEntry(
      label: 'Command Center',
      description: 'Search apps, settings, help, and ask Assistant.',
      keys: ['Ctrl', '/'],
    ),
    IcShortcutEntry(
      label: 'New Chat Session',
      description: 'Start a fresh conversation thread immediately.',
      keys: ['Ctrl', 'N'],
    ),
    IcShortcutEntry(
      label: 'Open Settings',
      description: 'Open workspace, AI provider, and system settings.',
      keys: ['Ctrl', ','],
    ),
    IcShortcutEntry(
      label: 'Keyboard Shortcuts',
      description: 'Toggle this quick shortcuts reference overlay (⌘?).',
      keys: ['Ctrl', 'Shift', '/'],
    ),
    IcShortcutEntry(
      label: 'Dismiss Overlay',
      description: 'Close active dialogs, command center, or this sheet.',
      keys: ['Esc'],
    ),
  ];

  final VoidCallback? onClose;
  final VoidCallback? onOpenDocs;
  final VoidCallback? onReportIssue;
  final List<IcShortcutEntry> entries;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p16,
            vertical: t.space.p12,
          ),
          decoration: BoxDecoration(
            color: t.colors.vellumSidebar,
            border: Border(bottom: BorderSide(color: t.colors.border)),
          ),
          child: Row(
            spacing: t.space.p8,
            children: [
              IcIcon(name: 'keyboard', size: 16, color: t.colors.accent),
              Expanded(
                child: Text('Keyboard Shortcuts', style: t.type.bodyStrong),
              ),
              if (onClose != null)
                IcIconButton(
                  icon: 'x',
                  tooltip: 'Close (Esc)',
                  size: 28,
                  onPressed: onClose,
                ),
            ],
          ),
        ),
        Expanded(
          child: SingleChildScrollView(
            padding: EdgeInsets.all(t.space.p16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p10,
              children: [
                for (final item in entries)
                  Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p12,
                      vertical: t.space.p10,
                    ),
                    decoration: BoxDecoration(
                      color: t.colors.surface,
                      borderRadius: BorderRadius.circular(t.radii.md),
                      border: Border.all(color: t.colors.border),
                    ),
                    child: Row(
                      spacing: t.space.p12,
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            spacing: 2,
                            children: [
                              Text(item.label, style: t.type.bodyStrong),
                              Text(
                                item.description,
                                style: t.type.caption.copyWith(
                                  color: t.colors.inkMuted,
                                ),
                              ),
                            ],
                          ),
                        ),
                        IcKeyCap(label: item.keys.join(' + '), keys: item.keys),
                      ],
                    ),
                  ),
              ],
            ),
          ),
        ),
        if (onOpenDocs != null || onReportIssue != null)
          Container(
            padding: EdgeInsets.symmetric(
              horizontal: t.space.p16,
              vertical: t.space.p10,
            ),
            decoration: BoxDecoration(
              color: t.colors.vellumSidebar,
              border: Border(top: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p8,
              children: [
                Expanded(
                  child: Text(
                    'Press Esc to close',
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                ),
                if (onOpenDocs != null)
                  IcButton(
                    label: 'Docs',
                    icon: 'book-open',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: onOpenDocs,
                  ),
                if (onReportIssue != null)
                  IcButton(
                    label: 'Report Issue',
                    icon: 'bug',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: onReportIssue,
                  ),
              ],
            ),
          ),
      ],
    );
  }
}
