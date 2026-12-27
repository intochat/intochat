import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_system_tray_flyout.dart';
import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcCommandAction {
  const IcCommandAction({
    required this.id,
    required this.label,
    this.shortcut,
    this.selected = false,
  });

  final String id;
  final String label;
  final String? shortcut;
  final bool selected;
}

/// Command Center (Ctrl + /) with AutoFocus search, 12 OS App Tiles & actions (UI Kit V8 Page 07b).
final class IcCommandCenter extends StatelessWidget {
  const IcCommandCenter({
    super.key,
    required this.apps,
    required this.actions,
    this.query = '',
    this.searchPlaceholder = 'Type a command or search apps...',
    this.shortcutHint = 'Ctrl + /',
    this.autofocus = false,
    this.onQueryChanged,
    this.onSubmitQuery,
    this.onLaunchApp,
    this.onSelectAction,
    this.maxWidth = 620,
  });

  final List<IcQuickLaunchTile> apps;
  final List<IcCommandAction> actions;
  final String query;
  final String searchPlaceholder;
  final String shortcutHint;
  final bool autofocus;
  final ValueChanged<String>? onQueryChanged;
  final ValueChanged<String>? onSubmitQuery;
  final ValueChanged<String>? onLaunchApp;
  final ValueChanged<String>? onSelectAction;
  final double maxWidth;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasExplicitSelection = actions.any((a) => a.selected);

    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: maxWidth),
      child: Container(
        padding: EdgeInsets.all(t.space.p14),
        decoration: BoxDecoration(
          color: t.colors.surfaceElevated,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.xl,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p12,
          children: [
            IcTextBox(
              kind: IcTextBoxKind.search,
              autofocus: autofocus,
              value: query,
              placeholder: searchPlaceholder,
              shortcutHint: shortcutHint,
              onChanged: onQueryChanged,
              onSubmitted: onSubmitQuery,
            ),
            if (apps.isNotEmpty)
              Wrap(
                spacing: t.space.p8,
                runSpacing: t.space.p8,
                children: [
                  for (final app in apps)
                    SizedBox(
                      width: 84,
                      child: NakedButton(
                        onPressed: onLaunchApp != null
                            ? () => onLaunchApp!(app.id)
                            : null,
                        builder: (_, state, _) => Container(
                          padding: const EdgeInsets.symmetric(vertical: 4),
                          decoration: BoxDecoration(
                            color: state.isHovered
                                ? t.colors.overlayHover
                                : const Color(0x00000000),
                            borderRadius: BorderRadius.circular(t.radii.md),
                            boxShadow: state.isFocused ? t.focusRing : const [],
                          ),
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            spacing: 4,
                            children: [
                              if (app.isIntoChat)
                                const IcBrandAvatar(size: 34)
                              else
                                IcAppTile(
                                  brandAsset: app.brandAsset,
                                  icon: app.icon,
                                  size: 34,
                                ),
                              Text(
                                app.label,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                textAlign: TextAlign.center,
                                style: t.type.caption.copyWith(fontSize: 11),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                ],
              ),
            if (actions.isNotEmpty)
              Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: t.space.p6,
                children: [
                  for (var i = 0; i < actions.length; i++)
                    Builder(
                      builder: (_) {
                        final act = actions[i];
                        final active =
                            act.selected || (!hasExplicitSelection && i == 0);
                        return NakedButton(
                          onPressed: onSelectAction != null
                              ? () => onSelectAction!(act.id)
                              : null,
                          builder: (_, state, _) => Container(
                            padding: EdgeInsets.symmetric(
                              horizontal: t.space.p12,
                              vertical: t.space.p8,
                            ),
                            decoration: BoxDecoration(
                              color: active
                                  ? t.colors.accentSoft
                                  : state.isHovered
                                  ? t.colors.overlayHover
                                  : t.colors.recessed,
                              borderRadius: BorderRadius.circular(t.radii.md),
                              boxShadow: state.isFocused
                                  ? t.focusRing
                                  : const [],
                            ),
                            child: Row(
                              spacing: t.space.p8,
                              children: [
                                Text(
                                  '→',
                                  style: t.type.caption.copyWith(
                                    color: active
                                        ? t.colors.accent
                                        : t.colors.inkMuted,
                                  ),
                                ),
                                Expanded(
                                  child: Text(
                                    act.label,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: t.type.controlLabel.copyWith(
                                      color: active
                                          ? t.colors.accent
                                          : t.colors.ink,
                                    ),
                                  ),
                                ),
                                if (act.shortcut != null &&
                                    act.shortcut!.isNotEmpty)
                                  Text(
                                    act.shortcut!,
                                    style: t.type.keyCap.copyWith(
                                      color: t.colors.inkMuted,
                                    ),
                                  ),
                              ],
                            ),
                          ),
                        );
                      },
                    ),
                ],
              ),
          ],
        ),
      ),
    );
  }
}
