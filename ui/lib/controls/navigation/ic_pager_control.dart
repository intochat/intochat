import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Compact page navigation control (UI Kit V8 Page 07a).
final class IcPagerControl extends StatelessWidget {
  const IcPagerControl({
    super.key,
    required this.currentPage,
    required this.totalPages,
    this.onPageChanged,
  });

  final int currentPage;
  final int totalPages;
  final ValueChanged<int>? onPageChanged;

  List<int?> _visiblePages() {
    if (totalPages <= 5) {
      return [for (var i = 1; i <= totalPages; i++) i];
    }
    final pages = <int?>[1];
    if (currentPage > 3) pages.add(null);
    final start = (currentPage - 1).clamp(2, totalPages - 2);
    final end = (currentPage + 1).clamp(3, totalPages - 1);
    for (var i = start; i <= end; i++) {
      pages.add(i);
    }
    if (currentPage < totalPages - 2) pages.add(null);
    pages.add(totalPages);
    return pages;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final canPrev = onPageChanged != null && currentPage > 1;
    final canNext = onPageChanged != null && currentPage < totalPages;

    Widget navBtn(String label, bool enabled, VoidCallback onTap) =>
        NakedButton(
          enabled: enabled,
          onPressed: enabled ? onTap : null,
          builder: (_, state, _) => Container(
            padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
            decoration: BoxDecoration(
              color: state.isHovered && enabled
                  ? t.colors.overlayHover
                  : const Color(0x00000000),
              borderRadius: BorderRadius.circular(t.radii.sm),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: Text(
              label,
              style: t.type.caption.copyWith(
                color: !enabled
                    ? t.colors.inkSubtle
                    : state.isHovered
                    ? t.colors.ink
                    : t.colors.inkMuted,
              ),
            ),
          ),
        );

    return Wrap(
      spacing: t.space.p6,
      runSpacing: t.space.p4,
      crossAxisAlignment: WrapCrossAlignment.center,
      alignment: WrapAlignment.center,
      children: [
        navBtn('‹ Prev', canPrev, () => onPageChanged!(currentPage - 1)),
        for (final p in _visiblePages())
          if (p == null)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 4),
              child: Text('…', style: t.type.caption),
            )
          else
            NakedButton(
              onPressed: onPageChanged != null ? () => onPageChanged!(p) : null,
              builder: (_, state, _) {
                final active = p == currentPage;
                return Container(
                  constraints: const BoxConstraints(
                    minWidth: 26,
                    minHeight: 24,
                  ),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 3,
                  ),
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: active
                        ? t.colors.accent
                        : state.isHovered
                        ? t.colors.overlayHover
                        : const Color(0x00000000),
                    borderRadius: BorderRadius.circular(t.radii.sm),
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                  child: Text(
                    '$p',
                    style: active
                        ? t.type.captionStrong.copyWith(
                            color: t.colors.contrastWell,
                          )
                        : t.type.caption.copyWith(color: t.colors.inkSecondary),
                  ),
                );
              },
            ),
        navBtn('Next ›', canNext, () => onPageChanged!(currentPage + 1)),
      ],
    );
  }
}
