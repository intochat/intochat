import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcPopover extends StatefulWidget {
  const IcPopover({
    super.key,
    required this.anchor,
    required this.content,
    this.title,
    this.open = false,
    this.onDismiss,
    this.placement = 'below',
    this.framed = true,
  });

  final Widget anchor;
  final Widget content;
  final String? title;
  final bool open;
  final VoidCallback? onDismiss;
  final String placement;
  final bool framed;

  @override
  State<IcPopover> createState() => _IcPopoverState();
}

final class _IcPopoverState extends State<IcPopover> {
  final _link = LayerLink();
  final _portal = OverlayPortalController();

  @override
  void initState() {
    super.initState();
    _syncPortal();
  }

  @override
  void didUpdateWidget(IcPopover old) {
    super.didUpdateWidget(old);
    if (old.open != widget.open) {
      _syncPortal();
    }
  }

  void _syncPortal() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      if (widget.open) {
        if (!_portal.isShowing) _portal.show();
      } else {
        if (_portal.isShowing) _portal.hide();
      }
    });
  }

  Widget _buildPopup(IcThemeData t) {
    if (!widget.framed) return widget.content;
    final surfaceBg = t.brightness == Brightness.dark
        ? t.colors.surfaceElevated
        : t.colors.surface;
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 420),
      child: Container(
        padding: EdgeInsets.all(t.space.p12),
        decoration: BoxDecoration(
          color: surfaceBg,
          borderRadius: BorderRadius.circular(t.radii.button),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.md,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: t.space.p8,
          children: [
            if ((widget.title != null && widget.title!.isNotEmpty) ||
                widget.onDismiss != null)
              Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p8,
                children: [
                  if (widget.title != null && widget.title!.isNotEmpty)
                    Flexible(
                      child: Text(
                        widget.title!,
                        style: t.type.bodyStrong.copyWith(fontSize: 12),
                      ),
                    ),
                  if (widget.onDismiss != null)
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Dismiss',
                      size: 22,
                      onPressed: widget.onDismiss,
                    ),
                ],
              ),
            widget.content,
          ],
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (Overlay.maybeOf(context) == null) {
      final above = widget.placement.toLowerCase().startsWith('above');
      return Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p6,
        children: [
          if (widget.open && above) _buildPopup(t),
          widget.anchor,
          if (widget.open && !above) _buildPopup(t),
        ],
      );
    }

    final lower = widget.placement.toLowerCase();
    final (targetAnchor, followerAnchor, offset) = switch (lower) {
      'above-center' => (
        Alignment.topCenter,
        Alignment.bottomCenter,
        Offset(0, -t.space.p6),
      ),
      'above' => (
        Alignment.topLeft,
        Alignment.bottomLeft,
        Offset(0, -t.space.p6),
      ),
      'below-end' => (
        Alignment.bottomRight,
        Alignment.topRight,
        Offset(0, t.space.p6),
      ),
      _ => (Alignment.bottomLeft, Alignment.topLeft, Offset(0, t.space.p6)),
    };

    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portal,
        overlayChildBuilder: (_) => IcTheme(
          data: t,
          child: CallbackShortcuts(
            bindings: {
              const SingleActivator(LogicalKeyboardKey.escape): () {
                widget.onDismiss?.call();
              },
            },
            child: Focus(
              autofocus: true,
              child: Stack(
                children: [
                  Positioned.fill(
                    child: GestureDetector(
                      behavior: HitTestBehavior.translucent,
                      onTap: widget.onDismiss,
                    ),
                  ),
                  CompositedTransformFollower(
                    link: _link,
                    showWhenUnlinked: false,
                    targetAnchor: targetAnchor,
                    followerAnchor: followerAnchor,
                    offset: offset,
                    child: Align(
                      alignment: followerAnchor,
                      widthFactor: 1,
                      heightFactor: 1,
                      child: _buildPopup(t),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
        child: widget.anchor,
      ),
    );
  }
}
