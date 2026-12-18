import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lottie/lottie.dart';
// ignore: depend_on_referenced_packages
import 'package:widgetbook/widgetbook.dart';

import 'src/theme/mix/ui_theme.dart';
import 'src/ui_kit/ui_kit.dart';

/// Standalone IntoChat OS UI Kit & Asset Playground.
///
/// Run with:
/// `flutter run -t lib/widgetbook_main.dart -d windows`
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
          name: '1. Tokens (IcTheme)',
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
        WidgetbookFolder(
          name: '3. Living Mascots',
          children: [
            WidgetbookComponent(
              name: 'Mascot Playground',
              useCases: [
                WidgetbookUseCase(
                  name: 'Single Mascot & State',
                  builder: (context) {
                    final mascot = context.knobs.object.dropdown(
                      label: 'Persona',
                      options: IcAssets.mascotIds,
                    );
                    final state = context.knobs.object.dropdown(
                      label: 'State',
                      options: IcAssets.mascotStates,
                    );
                    final size = context.knobs.double.slider(
                      label: 'Size (px)',
                      initialValue: 160,
                      min: 64,
                      max: 320,
                    );
                    return _SingleMascotStage(
                      mascotId: mascot,
                      state: state,
                      size: size,
                    );
                  },
                ),
                WidgetbookUseCase(
                  name: 'All 3 Personas x 8 States Grid',
                  builder: (_) => const _AllMascotsGrid(),
                ),
              ],
            ),
          ],
        ),
        WidgetbookFolder(
          name: '4. Asset Gallery (105 Assets)',
          children: [
            WidgetbookComponent(
              name: 'Studio Logos (17)',
              useCases: [
                WidgetbookUseCase(
                  name: 'Grid',
                  builder: (_) => const _AssetGrid(
                    title: 'Creative Studios',
                    entries: IcAssets.studioLogos,
                  ),
                ),
              ],
            ),
            WidgetbookComponent(
              name: 'AI Providers & Ecosystem (20)',
              useCases: [
                WidgetbookUseCase(
                  name: 'Providers',
                  builder: (_) => const _AssetGrid(
                    title: 'AI Providers',
                    entries: IcAssets.providerLogos,
                  ),
                ),
                WidgetbookUseCase(
                  name: 'Ecosystem Brands',
                  builder: (_) => const _AssetGrid(
                    title: 'Ecosystem Brands',
                    entries: IcAssets.ecosystemBrands,
                  ),
                ),
              ],
            ),
            WidgetbookComponent(
              name: 'System Icons & Illustrations (19)',
              useCases: [
                WidgetbookUseCase(
                  name: 'System Icons',
                  builder: (_) => const _AssetGrid(
                    title: 'System Icons',
                    entries: IcAssets.systemIcons,
                  ),
                ),
                WidgetbookUseCase(
                  name: 'Illustrations',
                  builder: (_) => const _AssetGrid(
                    title: 'Empty & Onboarding Illustrations',
                    entries: IcAssets.illustrations,
                    tileExtent: 220,
                  ),
                ),
              ],
            ),
            WidgetbookComponent(
              name: 'System Lotties (6)',
              useCases: [
                WidgetbookUseCase(
                  name: 'Animations',
                  builder: (_) => const _AssetGrid(
                    title: 'System Lottie Animations',
                    entries: IcAssets.systemLotties,
                    tileExtent: 180,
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

class _ColorTokensShowcase extends StatelessWidget {
  const _ColorTokensShowcase();

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final swatches = <(String, Color)>[
      ('page', t.page),
      ('surface', t.surface),
      ('elevated', t.elevated),
      ('recessed', t.recessed),
      ('ink', t.ink),
      ('strong', t.strong),
      ('body', t.body),
      ('muted', t.muted),
      ('subtle', t.subtle),
      ('accent', t.accent),
      ('accentHover', t.accentHover),
      ('accentTint', t.accentTint),
      ('hairline', t.hairline),
      ('borderStrong', t.borderStrong),
      ('done', t.done),
      ('working', t.working),
      ('error', t.error),
    ];
    return Scaffold(
      backgroundColor: t.page,
      body: GridView.builder(
        padding: EdgeInsets.all(t.spaceLg),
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
              color: t.surface,
              borderRadius: BorderRadius.circular(t.radiusCard),
              border: Border.all(color: t.hairline),
            ),
            padding: EdgeInsets.all(t.spaceSm),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: Container(
                    decoration: BoxDecoration(
                      color: color,
                      borderRadius: BorderRadius.circular(t.radiusSm),
                      border: Border.all(color: t.hairline),
                    ),
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  name,
                  style: TextStyle(
                    color: t.strong,
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                Text(
                  hex,
                  style: TextStyle(color: t.muted, fontSize: 11),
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
    final t = IcTheme.of(context);
    final text = Theme.of(context).textTheme;
    return Scaffold(
      backgroundColor: t.page,
      body: ListView(
        padding: EdgeInsets.all(t.spaceLg),
        children: [
          Text('Display Large', style: text.displayLarge),
          Text('Headline Medium', style: text.headlineMedium),
          Text('Title Large', style: text.titleLarge),
          Text('Body Large — Warm ink & paper minimalism.', style: text.bodyLarge),
          Text('Body Medium — Default reading text.', style: text.bodyMedium),
          Text('Label Small — Metadata & badges.', style: text.labelSmall),
          SizedBox(height: t.spaceLg),
          Wrap(
            spacing: t.spaceMd,
            runSpacing: t.spaceMd,
            children: [
              _RadiusChip('radiusSm (${t.radiusSm.toInt()})', t.radiusSm),
              _RadiusChip('radiusControl (${t.radiusControl.toInt()})', t.radiusControl),
              _RadiusChip('radiusInput (${t.radiusInput.toInt()})', t.radiusInput),
              _RadiusChip('radiusCard (${t.radiusCard.toInt()})', t.radiusCard),
              _RadiusChip('radiusPanel (${t.radiusPanel.toInt()})', t.radiusPanel),
              _RadiusChip('radiusPill (${t.radiusPill.toInt()})', t.radiusPill),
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
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
      decoration: BoxDecoration(
        color: t.surface,
        borderRadius: BorderRadius.circular(radius),
        border: Border.all(color: t.borderStrong),
      ),
      child: Text(label, style: TextStyle(color: t.strong, fontSize: 12)),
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
    final t = IcTheme.of(context);
    return Scaffold(
      backgroundColor: t.page,
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: IcCard(
            padding: EdgeInsets.all(t.spaceLg),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                IcInput(
                  enabled: !disabled,
                  hintText: hintText,
                  prefixIcon: Icons.search,
                ),
                SizedBox(height: t.spaceMd),
                Wrap(
                  spacing: t.spaceSm,
                  runSpacing: t.spaceSm,
                  children: [
                    IcButton(
                      label: label,
                      icon: Icons.bolt,
                      tone: IcButtonTone.primary,
                      onPressed: disabled ? null : () {},
                    ),
                    IcButton(
                      label: label,
                      tone: IcButtonTone.secondary,
                      onPressed: disabled ? null : () {},
                    ),
                    IcButton(
                      label: label,
                      tone: IcButtonTone.ghost,
                      onPressed: disabled ? null : () {},
                    ),
                    IcButton(
                      label: 'Delete',
                      tone: IcButtonTone.danger,
                      onPressed: disabled ? null : () {},
                    ),
                  ],
                ),
                SizedBox(height: t.spaceMd),
                const Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    IcBadge(label: 'Neutral', tone: IcBadgeTone.neutral),
                    IcBadge(label: 'Accent', tone: IcBadgeTone.accent, showDot: true),
                    IcBadge(label: 'Done', tone: IcBadgeTone.done, showDot: true),
                    IcBadge(label: 'Working', tone: IcBadgeTone.working, showDot: true),
                    IcBadge(label: 'Error', tone: IcBadgeTone.error, showDot: true),
                  ],
                ),
              ],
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
    final t = IcTheme.of(context);
    return Scaffold(
      backgroundColor: t.page,
      body: Center(
        child: Wrap(
          spacing: t.spaceMd,
          runSpacing: t.spaceMd,
          children: [
            _StatusCard('Done', 'Ready to ship', t.done),
            _StatusCard('Working', 'Building native window', t.working),
            _StatusCard('Error', 'Action required', t.error),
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
    final t = IcTheme.of(context);
    return Container(
      width: 220,
      padding: EdgeInsets.all(t.spaceMd),
      decoration: BoxDecoration(
        color: t.surface,
        borderRadius: BorderRadius.circular(t.radiusCard),
        border: Border.all(color: t.hairline),
      ),
      child: Row(
        children: [
          Container(
            width: 10,
            height: 10,
            decoration: BoxDecoration(color: dotColor, shape: BoxShape.circle),
          ),
          SizedBox(width: t.spaceSm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  title,
                  style: TextStyle(
                    color: t.strong,
                    fontWeight: FontWeight.w600,
                    fontSize: 13,
                  ),
                ),
                Text(subtitle, style: TextStyle(color: t.muted, fontSize: 12)),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _SingleMascotStage extends StatelessWidget {
  const _SingleMascotStage({
    required this.mascotId,
    required this.state,
    required this.size,
  });

  final String mascotId;
  final String state;
  final double size;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final path = IcAssets.mascotLottie(mascotId, state);
    return Scaffold(
      backgroundColor: t.page,
      body: Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: size,
              height: size,
              decoration: BoxDecoration(
                color: t.surface,
                shape: BoxShape.circle,
                border: Border.all(color: t.hairline),
              ),
              padding: const EdgeInsets.all(12),
              child: Lottie.asset(path, fit: BoxFit.contain),
            ),
            SizedBox(height: t.spaceMd),
            Text(
              '${mascotId.toUpperCase()} · $state',
              style: TextStyle(
                color: t.strong,
                fontSize: 14,
                fontWeight: FontWeight.w600,
              ),
            ),
            Text(path, style: TextStyle(color: t.muted, fontSize: 11)),
          ],
        ),
      ),
    );
  }
}

class _AllMascotsGrid extends StatelessWidget {
  const _AllMascotsGrid();

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Scaffold(
      backgroundColor: t.page,
      body: ListView(
        padding: EdgeInsets.all(t.spaceLg),
        children: [
          for (final mascot in IcAssets.mascotIds) ...[
            Text(
              mascot.toUpperCase(),
              style: TextStyle(
                color: t.strong,
                fontSize: 15,
                fontWeight: FontWeight.w700,
              ),
            ),
            SizedBox(height: t.spaceSm),
            Wrap(
              spacing: t.spaceSm,
              runSpacing: t.spaceSm,
              children: [
                for (final state in IcAssets.mascotStates)
                  Container(
                    width: 112,
                    padding: EdgeInsets.all(t.spaceSm),
                    decoration: BoxDecoration(
                      color: t.surface,
                      borderRadius: BorderRadius.circular(t.radiusCard),
                      border: Border.all(color: t.hairline),
                    ),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        SizedBox(
                          width: 68,
                          height: 68,
                          child: Lottie.asset(
                            IcAssets.mascotLottie(mascot, state),
                            fit: BoxFit.contain,
                          ),
                        ),
                        const SizedBox(height: 4),
                        Text(
                          state,
                          style: TextStyle(color: t.muted, fontSize: 11),
                        ),
                      ],
                    ),
                  ),
              ],
            ),
            SizedBox(height: t.spaceLg),
          ],
        ],
      ),
    );
  }
}

class _AssetGrid extends StatelessWidget {
  const _AssetGrid({
    required this.title,
    required this.entries,
    this.tileExtent = 160,
  });

  final String title;
  final List<IcAssetEntry> entries;
  final double tileExtent;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Scaffold(
      backgroundColor: t.page,
      body: GridView.builder(
        padding: EdgeInsets.all(t.spaceLg),
        gridDelegate: SliverGridDelegateWithMaxCrossAxisExtent(
          maxCrossAxisExtent: tileExtent,
          mainAxisSpacing: 12,
          crossAxisSpacing: 12,
          childAspectRatio: 0.95,
        ),
        itemCount: entries.length,
        itemBuilder: (context, i) {
          final entry = entries[i];
          return Container(
            padding: EdgeInsets.all(t.spaceSm),
            decoration: BoxDecoration(
              color: t.surface,
              borderRadius: BorderRadius.circular(t.radiusCard),
              border: Border.all(color: t.hairline),
            ),
            child: Column(
              children: [
                Expanded(
                  child: Center(
                    child: entry.isSvg
                        ? SvgPicture.asset(
                            entry.path,
                            width: 64,
                            height: 64,
                            fit: BoxFit.contain,
                          )
                        : entry.isPng
                        ? Image.asset(
                            entry.path,
                            width: 64,
                            height: 64,
                            fit: BoxFit.contain,
                          )
                        : Lottie.asset(
                            entry.path,
                            width: 84,
                            height: 84,
                            fit: BoxFit.contain,
                          ),
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  entry.name,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    color: t.strong,
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                Text(
                  entry.path.split('/').last,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(color: t.muted, fontSize: 10),
                ),
              ],
            ),
          );
        },
      ),
    );
  }
}
