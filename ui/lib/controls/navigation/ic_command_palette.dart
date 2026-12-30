import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_list_item.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

/// Universal keyboard-first Command Palette (`Command Center`, quick-jump, studio actions).
/// Supports instant post-frame autofocus, `ArrowUp`/`ArrowDown` roving selection,
/// `Enter` to execute the highlighted item immediately, and `Escape` to dismiss.
final class IcCommandPalette extends StatefulWidget {
  const IcCommandPalette({
    super.key,
    required this.title,
    required this.query,
    required this.items,
    required this.itemBuilder,
    required this.onDispatch,
    this.onIntent,
    this.placeholder = 'Search apps, settings, or ask Assistant...',
    this.shortcutHint,
    this.brandAsset,
    this.onQueryChanged,
    this.onExecute,
    this.autoFocus = true,
  });

  final String title;
  final String query;
  final List<UiNode> items;
  final Widget Function(UiNode node) itemBuilder;
  final void Function(UiCommand command) onDispatch;
  final void Function(UiIntent intent)? onIntent;
  final String placeholder;
  final String? shortcutHint;
  final String? brandAsset;
  final UiCommand? onQueryChanged;
  final UiCommand? onExecute;
  final bool autoFocus;

  @override
  State<IcCommandPalette> createState() => _IcCommandPaletteState();
}

final class _IcCommandPaletteState extends State<IcCommandPalette> {
  late final FocusNode _searchFocus = FocusNode(onKeyEvent: _handleKeyEvent);
  late final TextEditingController _controller;
  int _activeNavIndex = 0;

  List<ListItemUiNode> get _navItems => [
    for (final item in widget.items)
      if (item is ListItemUiNode) item,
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

  void _executeItem(ListItemUiNode item) {
    if (item.onSelect != null) {
      widget.onDispatch(item.onSelect!);
    } else if (item.intent != null) {
      widget.onIntent?.call(item.intent!);
    }
  }

  void _executeActive() {
    final nav = _navItems;
    if (nav.isNotEmpty) {
      final idx = _activeNavIndex.clamp(0, nav.length - 1);
      _executeItem(nav[idx]);
      return;
    }
    if (widget.onExecute != null) {
      widget.onDispatch(widget.onExecute!.withValue(_controller.text));
    }
  }

  void _dismiss() {
    widget.onIntent?.call(
      const UiIntent(kind: 'openWindow', arg: 'console:close'),
    );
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
      _dismiss();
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
            onChanged: widget.onQueryChanged != null
                ? (v) => widget.onDispatch(widget.onQueryChanged!.withValue(v))
                : null,
            onSubmitted: (_) => _executeActive(),
          ),
          for (final item in widget.items)
            if (item is ListItemUiNode)
              Builder(
                builder: (_) {
                  final idx = navCounter++;
                  final isSelected = idx == _activeNavIndex;
                  return IcListItem(
                    semanticsId: item.key,
                    title: item.title,
                    subtitle: item.subtitle,
                    icon: item.icon,
                    brandAsset: item.brandAsset,
                    trailingBadge: item.trailingBadge,
                    trailingTone: item.trailingTone,
                    selected: isSelected,
                    compact: item.compact,
                    caretIndicator: item.caretIndicator,
                    onPressed: () {
                      setState(() => _activeNavIndex = idx);
                      _executeItem(item);
                    },
                  );
                },
              )
            else
              widget.itemBuilder(item),
        ],
      ),
    );
  }
}
