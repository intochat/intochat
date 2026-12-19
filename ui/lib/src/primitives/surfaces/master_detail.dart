import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../core/transition_primitives.dart';
import '../inputs/text_field.dart';

/// Canonical WinUI 3 `ListDetailsView` master-detail window template
/// (`FigCraft` `Layout/MasterDetail`) with responsive `<720px` collapse,
/// overflow-safe header action slot, optional filter bar, and empty-detail
/// state support.
final class UiMasterDetail extends StatelessWidget {
  const UiMasterDetail({
    super.key,
    required this.title,
    required this.master,
    required this.detail,
    this.subtitle,
    this.headerActions,
    this.banner,
    this.masterWidth = 340,
    this.automationName,
    this.detailFills = false,
    this.detailKey,
    this.emptyDetail,
    this.hasSelection = true,
    this.searchController,
    this.onSearchChanged,
    this.searchPlaceholder = 'Filter…',
  });

  final String title;
  final Widget master;
  final Widget detail;
  final String? subtitle;
  final Widget? headerActions;
  final Widget? banner;
  final double masterWidth;
  final String? automationName;
  final bool detailFills;
  final Object? detailKey;
  final Widget? emptyDetail;
  final bool hasSelection;
  final TextEditingController? searchController;
  final ValueChanged<String>? onSearchChanged;
  final String searchPlaceholder;

  @override
  Widget build(BuildContext context) {
    final semantics = (automationName ?? '').trim().isNotEmpty
        ? automationName!.trim()
        : title;
    return Semantics(
      container: true,
      explicitChildNodes: true,
      label: semantics,
      child: LayoutBuilder(
        builder: (context, constraints) {
          final c = UiColors.of(context);
          final tokens = UiTokens.of(context);
          final boundedHeight =
              constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
          final compact =
              constraints.hasBoundedWidth && constraints.maxWidth < 720;

          final headerTitleBlock = Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                title,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.displayStyle(
                  20,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                ),
              ),
              if (subtitle != null && subtitle!.trim().isNotEmpty) ...[
                const SizedBox(height: 2),
                Text(
                  subtitle!.trim(),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12.5, color: c.textMuted, tnum: true),
                ),
              ],
            ],
          );

          final header = Padding(
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 12),
            child: compact && headerActions != null
                ? Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      headerTitleBlock,
                      const SizedBox(height: 10),
                      Align(
                        alignment: Alignment.centerLeft,
                        child: headerActions!,
                      ),
                    ],
                  )
                : Row(
                    children: [
                      Expanded(child: headerTitleBlock),
                      if (headerActions != null) ...[
                        const SizedBox(width: 12),
                        Flexible(child: headerActions!),
                      ],
                    ],
                  ),
          );

          final bannerWidget = banner == null
              ? null
              : Padding(
                  padding: const EdgeInsets.fromLTRB(20, 0, 20, 10),
                  child: banner,
                );

          final filterBar =
              (onSearchChanged != null || searchController != null)
              ? Padding(
                  padding: const EdgeInsets.fromLTRB(14, 12, 14, 4),
                  child: UiMixField(
                    label: '',
                    controller: searchController,
                    placeholder: searchPlaceholder,
                    clearable: true,
                    prefix: Icon(
                      LucideIcons.search,
                      size: 15,
                      color: c.textMuted,
                    ),
                    onChanged: onSearchChanged,
                  ),
                )
              : null;

          final masterContent = Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              ?filterBar,
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 12, 14, 16),
                child: master,
              ),
            ],
          );

          final effectiveDetail = !hasSelection && emptyDetail != null
              ? emptyDetail!
              : detail;

          final detailContent = detailFills
              ? Padding(
                  padding: const EdgeInsets.all(20),
                  child: effectiveDetail,
                )
              : SingleChildScrollView(
                  primary: false,
                  padding: const EdgeInsets.fromLTRB(24, 20, 24, 32),
                  child: Align(
                    alignment: Alignment.topLeft,
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 880),
                      child: effectiveDetail,
                    ),
                  ),
                );

          if (compact) {
            final stacked = Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: [
                header,
                ?bannerWidget,
                Container(height: 1, color: c.borderHairline),
                masterContent,
                Container(height: 1, color: c.borderHairline),
                Padding(
                  padding: const EdgeInsets.all(16),
                  child: effectiveDetail,
                ),
              ],
            );
            return boundedHeight
                ? SingleChildScrollView(primary: false, child: stacked)
                : stacked;
          }

          final clampedMasterWidth = masterWidth.clamp(260.0, 460.0);
          final bodyRow = Row(
            crossAxisAlignment: boundedHeight
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            children: [
              Container(
                width: clampedMasterWidth,
                decoration: BoxDecoration(
                  color: c.surfaceSunk.withValues(alpha: 0.55),
                  border: Border(
                    right: BorderSide(color: c.borderHairline, width: 1),
                  ),
                ),
                child: boundedHeight
                    ? SingleChildScrollView(
                        primary: false,
                        child: masterContent,
                      )
                    : masterContent,
              ),
              Expanded(
                child: UiFadeThroughTransition(
                  contentKey: detailKey ?? 'master-detail-stage',
                  duration: tokens.fast,
                  child: boundedHeight
                      ? detailContent
                      : Padding(
                          padding: const EdgeInsets.all(20),
                          child: effectiveDetail,
                        ),
                ),
              ),
            ],
          );

          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
            children: [
              header,
              ?bannerWidget,
              Container(height: 1, color: c.borderHairline),
              if (boundedHeight) Expanded(child: bodyRow) else bodyRow,
            ],
          );
        },
      ),
    );
  }
}
