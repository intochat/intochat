import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_list_item.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Pure presentation entry rendered inside [IcCommandPalette].
final class IcCommandPaletteEntry {
  const IcCommandPaletteEntry.item({
    required this.semanticsId,
    required this.title,
    this.subtitle,
    this.icon,
    this.brandAsset,
    this.trailingBadge,
    this.trailingTone = IcStatusTone.neutral,
    this.compact = false,
    this.caretIndicator = false,
    this.onExecute,
  }) : customWidget = null;

  const IcCommandPaletteEntry.custom(Widget widget)
    : customWidget = widget,
      semanticsId = '',
      title = '',
      subtitle = null,
      icon = null,
      brandAsset = null,
      trailingBadge = null,
      trailingTone = IcStatusTone.neutral,
      compact = false,
      caretIndicator = false,
      onExecute = null;

  final Widget? customWidget;
  final String semanticsId;
  final String title;
  final String? subtitle;
  final String? icon;
  final String? brandAsset;
  final String? trailingBadge;
  final IcStatusTone trailingTone;
  final bool compact;
  final bool caretIndicator;
  final VoidCallback? onExecute;

  bool get isSelectable => customWidget == null;
}

/// Universal keyboard-first Command Palette (`Command Center`, quick-jump, studio actions).
/// Supports instant post-frame autofocus, `ArrowUp`/`ArrowDown` roving selection,
/// `Enter` to execute the highlighted item immediately, and `Escape` to dismiss.
final class IcCommandPalette extends StatefulWidget {
  const IcCommandPalette({
    super.key,
    required this.title,
    required this.query,
    required this.entries,
    this.placeholder = 'Search apps, settings, or ask Assistant...',
    this.shortcutHint,
    this.brandAsset,
    this.onQueryChanged,
    this.onExecuteQuery,
    this.onDismiss,
    this.autoFocus = true,
  });

  final String title;
  final String query;
  final List<IcCommandPaletteEntry> entries;
  final String placeholder;
  final String? shortcutHint;
  final String? brandAsset;
  final ValueChanged<String>? onQueryChanged;
  final ValueChanged<String>? onExecuteQuery;
  final VoidCallback? onDismiss;
  final bool autoFocus;

  @override
  State<IcCommandPalette> createState() => _IcCommandPaletteState();
}

final class _IcCommandPaletteState extends State<IcCommandPalette> {
  late final FocusNode _searchFocus = FocusNode(onKeyEvent: _handleKeyEvent);
  late final TextEditingController _controller;
  int _activeNavIndex = 0;

  List<IcCommandPaletteEntry> get _navItems => [
    for (final entry in widget.entries)
      if (entry.isSelectable) entry,
  ];

  @override
  void initState() {
    super.initState();
    _controller = TextEditingController(text: widget.query);
    if (widget.autoFocus) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && !_searchFocus.hasFocus) {
          _searchFocus.requestFocus();
        }
      });
    }
  }

  @override
  void didUpdateWidget(IcCommandPalette old) {
    super.didUpdateWidget(old);
    if (!_searchFocus.hasFocus &&
        widget.query != old.query &&
        _controller.text != widget.query) {
      _controller.text = widget.query;
    }
    final navCount = _navItems.length;
    if (navCount == 0) {
      _activeNavIndex = 0;
    } else if (widget.query != old.query || _activeNavIndex >= navCount) {
      _activeNavIndex = 0;
    }
  }

  @override
  void dispose() {
    _searchFocus.dispose();
    _controller.dispose();
    super.dispose();
  }

  void _moveSelection(int delta) {
    final nav = _navItems;
    if (nav.isEmpty) return;
    setState(() {
      _activeNavIndex = (_activeNavIndex + delta) % nav.length;
      if (_activeNavIndex < 0) _activeNavIndex += nav.length;
    });
  }

  void _executeActive() {
    final nav = _navItems;
    if (nav.isNotEmpty) {
      final idx = _activeNavIndex.clamp(0, nav.length - 1);
      nav[idx].onExecute?.call();
      return;
    }
    widget.onExecuteQuery?.call(_controller.text);
  }

  KeyEventResult _handleKeyEvent(FocusNode _, KeyEvent event) {
    if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
      return KeyEventResult.ignored;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowDown) {
      _moveSelection(1);
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowUp) {
      _moveSelection(-1);
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.enter ||
        event.logicalKey == LogicalKeyboardKey.numpadEnter) {
      _executeActive();
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      widget.onDismiss?.call();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    var navCounter = 0;

    return Focus(
      onKeyEvent: _handleKeyEvent,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            crossAxisAlignment: CrossAxisAlignment.center,
            children: [
              if (widget.brandAsset != null && widget.brandAsset!.isNotEmpty)
                IcBrandIcon(
                  assetId: widget.brandAsset!,
                  size: 22,
                  isAppTile: true,
                ),
              Text(widget.title, style: t.type.h3),
              if (widget.shortcutHint != null &&
                  widget.shortcutHint!.isNotEmpty)
                IcKeyCap(label: widget.shortcutHint!),
            ],
          ),
          IcTextBox(
            semanticsId: 'textbox:command-palette-query',
            controller: _controller,
            focusNode: _searchFocus,
            kind: IcTextBoxKind.search,
            placeholder: widget.placeholder,
            autofocus: widget.autoFocus,
            onChanged: widget.onQueryChanged,
            onSubmitted: (_) => _executeActive(),
          ),
          for (final entry in widget.entries)
            if (entry.isSelectable)
              Builder(
                builder: (_) {
                  final idx = navCounter++;
                  final isSelected = idx == _activeNavIndex;
                  return IcListItem(
                    semanticsId: entry.semanticsId,
                    title: entry.title,
                    subtitle: entry.subtitle,
                    icon: entry.icon,
                    brandAsset: entry.brandAsset,
                    trailingBadge: entry.trailingBadge,
                    trailingTone: entry.trailingTone,
                    selected: isSelected,
                    compact: entry.compact,
                    caretIndicator: entry.caretIndicator,
                    onPressed: () {
                      setState(() => _activeNavIndex = idx);
                      entry.onExecute?.call();
                    },
                  );
                },
              )
            else
              entry.customWidget!,
        ],
      ),
    );
  }
}
