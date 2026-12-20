import 'package:flutter/material.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import 'mesh_models.dart';

typedef KnowledgePackMountToggle = void Function(
  KnowledgePackSummary pack,
  bool mount,
);

final class KnowledgePackBrowser extends StatelessWidget {
  const KnowledgePackBrowser({
    super.key,
    required this.packs,
    required this.onToggleMount,
    this.onInspectPack,
  });

  final List<KnowledgePackSummary> packs;
  final KnowledgePackMountToggle onToggleMount;
  final ValueChanged<KnowledgePackSummary>? onInspectPack;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: EdgeInsets.all(tokens.cardPad),
      decoration: BoxDecoration(
        color: colors.surface,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: colors.hairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          _buildHeader(colors, tokens),
          SizedBox(height: tokens.p12),
          if (packs.isEmpty)
            Text(
              'No knowledge packs discovered.',
              style: TextStyle(color: colors.muted),
            )
          else
            for (final pack in packs) _buildPackTile(pack, colors, tokens),
        ],
      ),
    );
  }

  Widget _buildHeader(UiColors colors, UiTokens tokens) => Row(
    children: [
      Icon(
        Icons.library_books_outlined,
        color: colors.accent,
        size: tokens.p20,
      ),
      SizedBox(width: tokens.p8),
      Text(
        'Knowledge Pack Browser',
        style: TextStyle(color: colors.strong, fontWeight: FontWeight.w600),
      ),
    ],
  );

  Widget _buildPackTile(
    KnowledgePackSummary pack,
    UiColors colors,
    UiTokens tokens,
  ) => Container(
    margin: EdgeInsets.only(bottom: tokens.p8),
    padding: EdgeInsets.all(tokens.p10),
    decoration: BoxDecoration(
      color: colors.recessed,
      borderRadius: BorderRadius.circular(tokens.sm),
      border: Border.all(
        color: pack.isMounted ? colors.accentBorder : colors.hairline,
      ),
    ),
    child: InkWell(
      onTap: onInspectPack == null ? null : () => onInspectPack!(pack),
      child: Row(
        children: [
          Expanded(child: _buildPackMetadata(pack, colors, tokens)),
          SizedBox(width: tokens.p8),
          _buildTrustBadge(pack.eigenTrustScore, colors, tokens),
          SizedBox(width: tokens.p8),
          Switch(
            value: pack.isMounted,
            onChanged: (mounted) => onToggleMount(pack, mounted),
          ),
        ],
      ),
    ),
  );

  Widget _buildPackMetadata(
    KnowledgePackSummary pack,
    UiColors colors,
    UiTokens tokens,
  ) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(
        pack.name,
        style: TextStyle(color: colors.strong, fontWeight: FontWeight.w600),
      ),
      SizedBox(height: tokens.p2),
      Text(
        'CID ${pack.cid.shortCid}',
        style: TextStyle(color: colors.muted, fontSize: tokens.p12),
      ),
    ],
  );

  Widget _buildTrustBadge(
    double eigenTrustScore,
    UiColors colors,
    UiTokens tokens,
  ) {
    final clamped = eigenTrustScore.clamp(0.0, 1.0);
    final trusted = clamped >= 0.7;
    return Container(
      padding: EdgeInsets.symmetric(horizontal: tokens.p8, vertical: tokens.p4),
      decoration: BoxDecoration(
        color: trusted ? colors.doneBg : colors.workingBg,
        borderRadius: BorderRadius.circular(tokens.pill),
      ),
      child: Text(
        'Trust ${clamped.toStringAsFixed(2)}',
        style: TextStyle(
          color: trusted ? colors.done : colors.working,
          fontSize: tokens.p12,
          fontWeight: FontWeight.w600,
        ),
      ),
    );
  }
}
