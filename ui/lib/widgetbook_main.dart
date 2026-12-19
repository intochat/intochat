import 'package:flutter/material.dart';
// ignore: depend_on_referenced_packages
import 'package:widgetbook/widgetbook.dart';

import 'src/theme/colors/ui_colors.dart';
import 'src/theme/mix/ui_theme.dart';
import 'src/theme/tokens/ui_tokens.dart';

void main() {
  runApp(const IntoChatWidgetbookApp());
}

class IntoChatWidgetbookApp extends StatelessWidget {
  const IntoChatWidgetbookApp({super.key});

  @override
  Widget build(BuildContext context) {
    return Widgetbook.material(
      addons: [
        MaterialThemeAddon(
          themes: [
            WidgetbookTheme(
              name: 'Warm Paper Dark',
              data: UiTheme.dark('warm-paper'),
            ),
            WidgetbookTheme(
              name: 'Warm Paper Light',
              data: UiTheme.light('warm-paper'),
            ),
            WidgetbookTheme(
              name: 'IntoChat Dark',
              data: UiTheme.dark('intochat'),
            ),
            WidgetbookTheme(
              name: 'IntoChat Light',
              data: UiTheme.light('intochat'),
            ),
            WidgetbookTheme(
              name: 'Linear Carbon',
              data: UiTheme.dark('linear-carbon'),
            ),
            WidgetbookTheme(
              name: 'Fluent Acrylic',
              data: UiTheme.dark('fluent-acrylic'),
            ),
            WidgetbookTheme(
              name: 'Spatial Glass',
              data: UiTheme.dark('spatial-glass'),
            ),
            WidgetbookTheme(
              name: 'Nordic Tactical',
              data: UiTheme.dark('nordic-tactical'),
            ),
          ],
        ),
        TextScaleAddon(min: 0.85, max: 1.5),
      ],
      directories: [
        WidgetbookFolder(
          name: '1. Tokens (UiColors & UiTokens)',
          children: [
            WidgetbookComponent(
              name: 'Semantic Colors',
              useCases: [
                WidgetbookUseCase(
                  name: 'All Roles',
                  builder: (_) => const _ColorTokensShowcase(),
                ),
              ],
            ),
            WidgetbookComponent(
              name: 'Typography & Radii',
              useCases: [
                WidgetbookUseCase(
                  name: 'Scale',
                  builder: (_) => const _TypographyAndRadiiShowcase(),
                ),
              ],
            ),
          ],
        ),
        WidgetbookFolder(
          name: '2. Core Components',
          children: [
            WidgetbookComponent(
              name: 'Buttons & Inputs',
              useCases: [
                WidgetbookUseCase(
                  name: 'Interactive Playground',
                  builder: (context) => _ControlsPlayground(
                    label: context.knobs.string(
                      label: 'Button Label',
                      initialValue: 'Launch Studio',
                    ),
                    disabled: context.knobs.boolean(
                      label: 'Disabled',
                      initialValue: false,
                    ),
                    hintText: context.knobs.string(
                      label: 'Input Placeholder',
                      initialValue: 'Search apps, = calculate, or ask Ino...',
                    ),
                  ),
                ),
              ],
            ),
            WidgetbookComponent(
              name: 'Cards & Status Pills',
              useCases: [
                WidgetbookUseCase(
                  name: 'Surface Hierarchy',
                  builder: (_) => const _SurfaceHierarchyShowcase(),
                ),
              ],
            ),
          ],
        ),
      ],
    );
  }
}

class _ColorTokensShowcase extends StatelessWidget {
  const _ColorTokensShowcase();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final swatches = <(String, Color)>[
      ('page', c.page),
      ('surface', c.surface),
      ('elevated', c.elevated),
      ('recessed', c.recessed),
      ('ink', c.ink),
      ('strong', c.strong),
      ('body', c.body),
      ('muted', c.muted),
      ('subtle', c.subtle),
      ('accent', c.accent),
      ('accentHover', c.accentHover),
      ('accentTint', c.accentTint),
      ('hairline', c.hairline),
      ('borderStrong', c.borderStrong),
      ('done', c.done),
      ('working', c.working),
      ('error', c.error),
    ];
    return Scaffold(
      backgroundColor: c.page,
      body: GridView.builder(
        padding: EdgeInsets.all(t.p24),
        gridDelegate: const SliverGridDelegateWithMaxCrossAxisExtent(
          maxCrossAxisExtent: 190,
          mainAxisSpacing: 12,
          crossAxisSpacing: 12,
          childAspectRatio: 1.5,
        ),
        itemCount: swatches.length,
        itemBuilder: (context, i) {
          final (name, color) = swatches[i];
          final hex =
              '#${color.toARGB32().toRadixString(16).padLeft(8, '0').toUpperCase()}';
          return Container(
            decoration: BoxDecoration(
              color: c.surface,
              borderRadius: BorderRadius.circular(t.card),
              border: Border.all(color: c.hairline),
            ),
            padding: EdgeInsets.all(t.p8),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: Container(
                    decoration: BoxDecoration(
                      color: color,
                      borderRadius: BorderRadius.circular(t.sm),
                      border: Border.all(color: c.hairline),
                    ),
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  name,
                  style: TextStyle(
                    color: c.strong,
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                Text(
                  hex,
                  style: TextStyle(color: c.muted, fontSize: 11),
                ),
              ],
            ),
          );
        },
      ),
    );
  }
}

class _TypographyAndRadiiShowcase extends StatelessWidget {
  const _TypographyAndRadiiShowcase();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final text = Theme.of(context).textTheme;
    return Scaffold(
      backgroundColor: c.page,
      body: ListView(
        padding: EdgeInsets.all(t.p24),
        children: [
          Text('Display Large', style: text.displayLarge),
          Text('Headline Medium', style: text.headlineMedium),
          Text('Title Large', style: text.titleLarge),
          Text('Body Large — Warm ink & paper minimalism.', style: text.bodyLarge),
          Text('Body Medium — Default reading text.', style: text.bodyMedium),
          Text('Label Small — Metadata & badges.', style: text.labelSmall),
          SizedBox(height: t.p24),
          Wrap(
            spacing: t.p16,
            runSpacing: t.p16,
            children: [
              _RadiusChip('sm (${t.sm.toInt()})', t.sm),
              _RadiusChip('button (${t.button.toInt()})', t.button),
              _RadiusChip('input (${t.input.toInt()})', t.input),
              _RadiusChip('card (${t.card.toInt()})', t.card),
              _RadiusChip('panel (${t.panel.toInt()})', t.panel),
              _RadiusChip('pill (${t.pill.toInt()})', t.pill),
            ],
          ),
        ],
      ),
    );
  }
}

class _RadiusChip extends StatelessWidget {
  const _RadiusChip(this.label, this.radius);

  final String label;
  final double radius;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(radius),
        border: Border.all(color: c.borderStrong),
      ),
      child: Text(label, style: TextStyle(color: c.strong, fontSize: 12)),
    );
  }
}

class _ControlsPlayground extends StatelessWidget {
  const _ControlsPlayground({
    required this.label,
    required this.disabled,
    required this.hintText,
  });

  final String label;
  final bool disabled;
  final String hintText;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Scaffold(
      backgroundColor: c.page,
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: Card(
            child: Padding(
              padding: EdgeInsets.all(t.p24),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  TextField(
                    enabled: !disabled,
                    decoration: InputDecoration(
                      hintText: hintText,
                      prefixIcon: const Icon(Icons.search),
                    ),
                  ),
                  SizedBox(height: t.p16),
                  Wrap(
                    spacing: t.p8,
                    runSpacing: t.p8,
                    children: [
                      FilledButton.icon(
                        onPressed: disabled ? null : () {},
                        icon: const Icon(Icons.bolt, size: 16),
                        label: Text(label),
                      ),
                      OutlinedButton(
                        onPressed: disabled ? null : () {},
                        child: Text(label),
                      ),
                      TextButton(
                        onPressed: disabled ? null : () {},
                        child: Text(label),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _SurfaceHierarchyShowcase extends StatelessWidget {
  const _SurfaceHierarchyShowcase();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Scaffold(
      backgroundColor: c.page,
      body: Center(
        child: Wrap(
          spacing: t.p16,
          runSpacing: t.p16,
          children: [
            _StatusCard('Done', 'Ready to ship', c.done),
            _StatusCard('Working', 'Building native window', c.working),
            _StatusCard('Error', 'Action required', c.error),
          ],
        ),
      ),
    );
  }
}

class _StatusCard extends StatelessWidget {
  const _StatusCard(this.title, this.subtitle, this.dotColor);

  final String title;
  final String subtitle;
  final Color dotColor;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Container(
      width: 220,
      padding: EdgeInsets.all(t.p16),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(t.card),
        border: Border.all(color: c.hairline),
      ),
      child: Row(
        children: [
          Container(
            width: 10,
            height: 10,
            decoration: BoxDecoration(color: dotColor, shape: BoxShape.circle),
          ),
          SizedBox(width: t.p8),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  title,
                  style: TextStyle(
                    color: c.strong,
                    fontWeight: FontWeight.w600,
                    fontSize: 13,
                  ),
                ),
                Text(subtitle, style: TextStyle(color: c.muted, fontSize: 12)),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
