import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'chat_workspace_client.dart';

/// Renders `RichEmbedKind.skillBundle` (`.intochatskill` crystallized thread
/// cards) and companion rich Space embeds (`poll`, `ciRun`, `codePatch`) with
/// a 1-click install CTA.
class SkillBundleCard extends StatelessWidget {
  const SkillBundleCard({
    super.key,
    required this.embed,
    this.installed = false,
    this.onInstall,
  });

  final RichEmbedDto embed;
  final bool installed;
  final ValueChanged<RichEmbedDto>? onInstall;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isSkill = embed.kind == RichEmbedKind.skillBundle;
    final icon = switch (embed.kind) {
      RichEmbedKind.skillBundle => LucideIcons.sparkles,
      RichEmbedKind.ciRun => LucideIcons.cpu,
      RichEmbedKind.poll => LucideIcons.chartBar,
      RichEmbedKind.codePatch => LucideIcons.gitPullRequest,
      RichEmbedKind.casFile => LucideIcons.fileArchive,
      RichEmbedKind.pinnedScreen => LucideIcons.pin,
    };
    final badge = switch (embed.kind) {
      RichEmbedKind.skillBundle => '.intochatskill',
      RichEmbedKind.ciRun => 'CI Run',
      RichEmbedKind.poll => 'Poll',
      RichEmbedKind.codePatch => 'Code Patch',
      RichEmbedKind.casFile => 'CAS Asset',
      RichEmbedKind.pinnedScreen => 'Pinned App',
    };

    return Container(
      key: ValueKey('rich-embed-card:${embed.targetId ?? embed.title}'),
      margin: EdgeInsets.only(top: tokens.p8),
      padding: EdgeInsets.all(tokens.p12),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Container(
                width: 32,
                height: 32,
                decoration: BoxDecoration(
                  color: c.accentTint,
                  borderRadius: BorderRadius.circular(tokens.sm),
                ),
                child: Icon(icon, size: 16, color: c.accent),
              ),
              SizedBox(width: tokens.p10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      embed.title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        13.5,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    if (embed.subtitle != null && embed.subtitle!.isNotEmpty)
                      Text(
                        embed.subtitle!,
                        maxLines: 2,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(12, color: c.textMuted),
                      ),
                  ],
                ),
              ),
              Container(
                padding: EdgeInsets.symmetric(
                  horizontal: tokens.p8,
                  vertical: tokens.p2,
                ),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  badge,
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
              ),
            ],
          ),
          if (embed.casSha256 != null || isSkill) ...[
            SizedBox(height: tokens.p10),
            Row(
              children: [
                if (embed.casSha256 != null)
                  Expanded(
                    child: Text(
                      'SHA-256 · ${_shortSha(embed.casSha256!)}',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(11.5, color: c.textSubtle),
                    ),
                  )
                else
                  const Spacer(),
                if (isSkill)
                  UiMixButton.preset(
                    key: ValueKey(
                      'install-skill-cta:${embed.targetId ?? embed.title}',
                    ),
                    label: installed ? 'Installed' : 'Install Skill',
                    style: installed
                        ? UiMixButtonStyle.secondary
                        : UiMixButtonStyle.primary,
                    onPressed: installed || onInstall == null
                        ? null
                        : () => onInstall!(embed),
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  static String _shortSha(String sha) =>
      sha.length <= 12 ? sha : '${sha.substring(0, 12)}…';
}
