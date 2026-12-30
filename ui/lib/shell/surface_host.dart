import 'dart:math' as math;

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class DockedSurface {
  const DockedSurface({
    required this.appId,
    required this.title,
    required this.spec,
    this.uri = '',
    this.initialPane,
  });

  final String appId;
  final String title;
  final WindowSpec spec;
  final String uri;
  final String? initialPane;
}

final class SurfaceHost extends StatelessWidget {
  const SurfaceHost({
    super.key,
    required this.primary,
    required this.buildSurface,
    this.docked,
    this.sheet,
    this.consoleOpen = false,
    this.consoleBuilder,
    this.shortcutsOpen = false,
    this.shortcutsBuilder,
    this.onCloseDocked,
    this.onPopOutDocked,
    this.onCloseSheet,
    this.onCloseConsole,
    this.onCloseShortcuts,
  });

  final Widget primary;
  final Widget Function(DockedSurface surface, {VoidCallback? onClose})
  buildSurface;
  final DockedSurface? docked;
  final DockedSurface? sheet;
  final bool consoleOpen;
  final WidgetBuilder? consoleBuilder;
  final bool shortcutsOpen;
  final WidgetBuilder? shortcutsBuilder;
  final VoidCallback? onCloseDocked;
  final ValueChanged<DockedSurface>? onPopOutDocked;
  final VoidCallback? onCloseSheet;
  final VoidCallback? onCloseConsole;
  final VoidCallback? onCloseShortcuts;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (ctx, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 1280.0;
        final maxH = constraints.maxHeight.isFinite
            ? constraints.maxHeight
            : 800.0;
        final isWide = maxW >= 960;

        Widget base;
        if (docked == null) {
          base = primary;
        } else if (isWide) {
          final dockedPane = _DockedSurfaceFrame(
            surface: docked!,
            showBack: false,
            onPopOut: (!kIsWeb && onPopOutDocked != null)
                ? () => onPopOutDocked!(docked!)
                : null,
            onClose: onCloseDocked,
            child: buildSurface(docked!, onClose: onCloseDocked),
          );
          base = Container(
            color: t.colors.vellum,
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Expanded(flex: 5, child: primary),
                Container(width: 1, color: t.colors.borderSpecular),
                Expanded(flex: 6, child: dockedPane),
              ],
            ),
          );
        } else {
          base = _DockedSurfaceFrame(
            surface: docked!,
            showBack: true,
            onPopOut: (!kIsWeb && onPopOutDocked != null)
                ? () => onPopOutDocked!(docked!)
                : null,
            onClose: onCloseDocked,
            child: buildSurface(docked!, onClose: onCloseDocked),
          );
        }

        return Stack(
          children: [
            base,
            if (sheet != null)
              _ModalSurfaceLayer(
                maxW: maxW,
                maxH: maxH,
                preferredW: sheet!.spec.width.toDouble(),
                preferredH: sheet!.spec.height.toDouble(),
                title: sheet!.title,
                appId: sheet!.appId,
                onDismiss: onCloseSheet,
                child: buildSurface(sheet!, onClose: onCloseSheet),
              ),
            if (consoleOpen && consoleBuilder != null)
              _ModalSurfaceLayer(
                maxW: maxW,
                maxH: maxH,
                preferredW: 640,
                preferredH: 420,
                onDismiss: onCloseConsole,
                child: consoleBuilder!(ctx),
              ),
            if (shortcutsOpen && shortcutsBuilder != null)
              _ModalSurfaceLayer(
                maxW: maxW,
                maxH: maxH,
                preferredW: 520,
                preferredH: 480,
                onDismiss: onCloseShortcuts,
                child: shortcutsBuilder!(ctx),
              ),
          ],
        );
      },
    );
  }
}

final class _DockedSurfaceFrame extends StatelessWidget {
  const _DockedSurfaceFrame({
    required this.surface,
    required this.showBack,
    required this.child,
    this.onPopOut,
    this.onClose,
  });

  final DockedSurface surface;
  final bool showBack;
  final Widget child;
  final VoidCallback? onPopOut;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: EdgeInsets.symmetric(horizontal: t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.vellumSidebar,
            border: Border(bottom: BorderSide(color: t.colors.borderSpecular)),
          ),
          child: Row(
            spacing: t.space.p8,
            children: [
              if (showBack && onClose != null)
                IcIconButton(
                  icon: 'arrow-left',
                  tooltip: 'Back to Chat',
                  size: 28,
                  onPressed: onClose,
                ),
              IcIcon(
                name: ScreenWindowCatalog.normalizeAppId(surface.appId),
                size: 15,
                color: t.colors.accent,
              ),
              Expanded(
                child: Text(
                  surface.title,
                  style: t.type.bodyStrong,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
              ),
              if (onPopOut != null)
                IcButton(
                  label: 'Pop Out',
                  icon: 'external-link',
                  size: IcControlSize.sm,
                  tone: IcButtonTone.ghost,
                  onPressed: onPopOut,
                ),
              if (onClose != null)
                IcIconButton(
                  icon: 'x',
                  tooltip: 'Close',
                  size: 28,
                  onPressed: onClose,
                ),
            ],
          ),
        ),
        Expanded(child: child),
      ],
    );
  }
}

final class _ModalSurfaceLayer extends StatefulWidget {
  const _ModalSurfaceLayer({
    required this.maxW,
    required this.maxH,
    required this.preferredW,
    required this.preferredH,
    required this.child,
    this.title,
    this.appId,
    this.onDismiss,
  });

  final double maxW;
  final double maxH;
  final double preferredW;
  final double preferredH;
  final Widget child;
  final String? title;
  final String? appId;
  final VoidCallback? onDismiss;

  Widget _buildSheetHeader(IcThemeData t) => Container(
    height: 46,
    padding: EdgeInsets.symmetric(horizontal: t.space.p16),
    decoration: BoxDecoration(
      color: t.colors.vellumSidebar,
      border: Border(bottom: BorderSide(color: t.colors.borderSpecular)),
    ),
    child: Row(
      spacing: t.space.p8,
      children: [
        if (appId != null && appId!.isNotEmpty)
          IcIcon(
            name: ScreenWindowCatalog.normalizeAppId(appId!),
            size: 16,
            color: t.colors.accent,
          ),
        Expanded(
          child: Text(
            title!,
            style: t.type.bodyStrong,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
          ),
        ),
        if (onDismiss != null)
          IcIconButton(
            key: const ValueKey('modal-surface:close'),
            icon: 'x',
            tooltip: 'Close',
            size: 28,
            onPressed: onDismiss,
          ),
      ],
    ),
  );

  @override
  State<_ModalSurfaceLayer> createState() => _ModalSurfaceLayerState();
}

final class _ModalSurfaceLayerState extends State<_ModalSurfaceLayer> {
  final FocusNode _focusNode = FocusNode(debugLabel: 'ModalSurfaceLayer');

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && !_focusNode.hasFocus) {
        _focusNode.requestFocus();
      }
    });
  }

  @override
  void dispose() {
    _focusNode.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final w = math.min(widget.preferredW, math.max(300.0, widget.maxW - 32));
    final h = math.min(widget.preferredH, math.max(280.0, widget.maxH - 32));
    final hasHeader = widget.title != null && widget.title!.isNotEmpty;
    return CallbackShortcuts(
      bindings: <ShortcutActivator, VoidCallback>{
        const SingleActivator(LogicalKeyboardKey.escape): ?widget.onDismiss,
      },
      child: Focus(
        focusNode: _focusNode,
        autofocus: true,
        child: Stack(
          fit: StackFit.expand,
          children: [
            GestureDetector(
              key: const ValueKey('modal-surface:backdrop'),
              behavior: HitTestBehavior.opaque,
              onTap: widget.onDismiss,
              child: ColoredBox(color: t.colors.scrim),
            ),
            Center(
              child: ClipRRect(
                borderRadius: BorderRadius.circular(t.radii.card),
                child: Container(
                  width: w,
                  height: h,
                  decoration: BoxDecoration(
                    color: t.colors.canvas,
                    borderRadius: BorderRadius.circular(t.radii.card),
                    border: Border.all(color: t.colors.border),
                    boxShadow: t.elevation.xl,
                  ),
                  child: hasHeader
                      ? Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            widget._buildSheetHeader(t),
                            Expanded(child: widget.child),
                          ],
                        )
                      : widget.child,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
