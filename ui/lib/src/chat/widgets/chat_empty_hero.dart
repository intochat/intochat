import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';

class ChatLoadingState extends StatelessWidget {
  const ChatLoadingState({super.key});

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Center(
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          WorkingSpinner(size: 14, color: c.accent),
          const SizedBox(width: 8),
          Text(
            'Loading conversation…',
            style: UiType.textStyle(13.5, color: c.textMuted),
          ),
        ],
      ),
    );
  }
}

class ChatPeerEmptyState extends StatelessWidget {
  const ChatPeerEmptyState({super.key, required this.title, this.avatarUrl});

  final String title;
  final String? avatarUrl;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiAvatar(name: title, imageUrl: avatarUrl, size: 48),
        const SizedBox(height: 14),
        Text(
          title,
          textAlign: TextAlign.center,
          style: UiType.displayStyle(
            20,
            weight: FontWeight.w700,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 6),
        Text(
          'Messages in this conversation are end-to-end encrypted.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(13.5, color: c.textMuted, height: 1.45),
        ),
      ],
    );
  }
}

class ChatInoEmptyHero extends StatelessWidget {
  const ChatInoEmptyHero({
    super.key,
    required this.singleColumn,
    required this.onPickPrompt,
  });

  final bool singleColumn;
  final ValueChanged<String> onPickPrompt;

  static const _suggestions = <(IconData, String)>[
    (
      LucideIcons.searchCheck,
      'Audit Settings API keys and report any missing provider credentials',
    ),
    (
      LucideIcons.layoutGrid,
      'Review Marketplace skill bundles and verify BDD test coverage',
    ),
    (
      LucideIcons.gitBranch,
      'Summarize recent codebase changes and highlight architecture risks',
    ),
    (
      LucideIcons.shieldCheck,
      'Inspect PIN-Vault custody posture and open connections',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const UiInoTile(size: 48),
            const SizedBox(width: 12),
            UiLottie(
              asset: 'assets/lottie/empty_brain.json',
              width: 48,
              height: 48,
              fallbackIcon: 'sparkles',
              fallbackColor: c.accent,
            ),
            const SizedBox(width: 8),
            SizedBox(
              width: 48,
              height: 48,
              child: SvgPicture.asset(
                'assets/illustrations/empty_ino_brain.svg',
              ),
            ),
          ],
        ),
        const SizedBox(height: 16),
        Text(
          'What do you need?',
          key: const ValueKey('ino-empty-hero-title'),
          textAlign: TextAlign.center,
          style: UiType.displayStyle(
            28,
            weight: FontWeight.w800,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 8),
        Text(
          'Ask a question, pick a model below, or start with a workflow.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(14, color: c.textMuted, height: 1.5),
        ),
        const SizedBox(height: 24),
        if (singleColumn)
          Column(
            children: [
              for (var i = 0; i < _suggestions.length; i++) ...[
                if (i > 0) const SizedBox(height: 10),
                _ChatSuggestionCard(
                  icon: _suggestions[i].$1,
                  prompt: _suggestions[i].$2,
                  onTap: () => onPickPrompt(_suggestions[i].$2),
                ),
              ],
            ],
          )
        else
          Column(
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: _ChatSuggestionCard(
                      icon: _suggestions[0].$1,
                      prompt: _suggestions[0].$2,
                      onTap: () => onPickPrompt(_suggestions[0].$2),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _ChatSuggestionCard(
                      icon: _suggestions[1].$1,
                      prompt: _suggestions[1].$2,
                      onTap: () => onPickPrompt(_suggestions[1].$2),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: _ChatSuggestionCard(
                      icon: _suggestions[2].$1,
                      prompt: _suggestions[2].$2,
                      onTap: () => onPickPrompt(_suggestions[2].$2),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _ChatSuggestionCard(
                      icon: _suggestions[3].$1,
                      prompt: _suggestions[3].$2,
                      onTap: () => onPickPrompt(_suggestions[3].$2),
                    ),
                  ),
                ],
              ),
            ],
          ),
      ],
    );
  }
}

class _ChatSuggestionCard extends StatefulWidget {
  const _ChatSuggestionCard({
    required this.icon,
    required this.prompt,
    required this.onTap,
  });

  final IconData icon;
  final String prompt;
  final VoidCallback onTap;

  @override
  State<_ChatSuggestionCard> createState() => _ChatSuggestionCardState();
}

class _ChatSuggestionCardState extends State<_ChatSuggestionCard> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final duration = UiMotion.effectiveDuration(context, t.fast);

    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: duration,
          curve: t.ease,
          transform: Matrix4.translationValues(0, _hover ? -1 : 0, 0),
          constraints: const BoxConstraints(minHeight: 68),
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(
              color: _hover ? c.borderInput : c.borderHairline,
            ),
            boxShadow: _hover ? UiShadows.sm(c) : null,
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Padding(
                padding: const EdgeInsets.only(top: 2),
                child: Icon(
                  widget.icon,
                  size: 17,
                  color: _hover ? c.accent : c.textMuted,
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  widget.prompt,
                  style: UiType.textStyle(14, color: c.textBody, height: 1.4),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
