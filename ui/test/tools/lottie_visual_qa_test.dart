import 'dart:io';
import 'dart:typed_data';
import 'dart:ui' as ui;

// ignore: depend_on_referenced_packages
import 'package:archive/archive.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:lottie/lottie.dart';

const bool _exportQa = bool.fromEnvironment('EXPORT_LOTTIE_QA');
const String _outDir = 'test/.lottie_qa';

Future<LottieComposition> _loadDotLottie(String path) async {
  final raw = File(path).readAsBytesSync();
  final archive = ZipDecoder().decodeBytes(raw);
  final animFile = archive.files.firstWhere(
    (f) =>
        f.isFile &&
        f.name.endsWith('.json') &&
        f.name.startsWith('animations/'),
  );
  final bytes = IcLottie.normalizeLottieBytes(
    (animFile.content as List<int>).toUint8List(),
  );
  return LottieComposition.fromBytes(bytes);
}

extension _ToUint8List on List<int> {
  Uint8List toUint8List() => Uint8List.fromList(this);
}

void _drawLabel(
  ui.Canvas canvas,
  String text,
  double x,
  double y,
  Color color,
) {
  final pb =
      ui.ParagraphBuilder(
          ui.ParagraphStyle(fontSize: 12, fontWeight: ui.FontWeight.w600),
        )
        ..pushStyle(ui.TextStyle(color: color))
        ..addText(text);
  final p = pb.build()..layout(const ui.ParagraphConstraints(width: 220));
  canvas.drawParagraph(p, Offset(x, y));
}

Future<void> _saveImage(ui.Image img, String fileName) async {
  final dir = Directory(_outDir);
  if (!dir.existsSync()) dir.createSync(recursive: true);
  final data = await img.toByteData(format: ui.ImageByteFormat.png);
  if (data == null) throw StateError('Failed to encode PNG for $fileName');
  File('$_outDir/$fileName').writeAsBytesSync(data.buffer.asUint8List());
}

void main() {
  testWidgets(
    'Export ground-truth Flutter Lottie QA contact sheets (git-ignored)',
    (tester) async {
      if (!_exportQa) return;

      final lightTheme = IcThemeData.warmPaper();
      final darkTheme = IcThemeData.obsidianInk();
      final mossTheme = IcThemeController(
        initialMode: IcThemeMode.dark,
        initialPreset: 'forest-moss',
      ).resolve(Brightness.dark);
      final amethystTheme = IcThemeController(
        initialMode: IcThemeMode.dark,
        initialPreset: 'amethyst',
      ).resolve(Brightness.dark);

      // 1. welcome_intochat_sheet.png
      await tester.runAsync(() async {
        final comp = await _loadDotLottie(
          'assets/lottie/welcome_intochat.lottie',
        );
        final (iStart, iEnd) = IcLottie.resolveMarkerRange(comp, 'intro');
        final (bStart, bEnd) = IcLottie.resolveMarkerRange(
          comp,
          'cursor_blink',
        );
        final samples = <(String, double)>[
          ('intro 0%', iStart),
          ('intro 25%', iStart + (iEnd - iStart) * 0.25),
          ('intro 50%', iStart + (iEnd - iStart) * 0.50),
          ('intro 75%', iStart + (iEnd - iStart) * 0.75),
          ('intro 100%', iEnd),
          ('blink on', bStart + (bEnd - bStart) * 0.10),
          ('blink off', bStart + (bEnd - bStart) * 0.60),
          ('blink on2', bStart + (bEnd - bStart) * 0.92),
        ];

        const cellW = 240.0;
        const cellH = 84.0;
        final themes = <(String, IcThemeData)>[
          ('WarmPaperLight', lightTheme),
          ('WarmInkDark', darkTheme),
          ('ForestMossDark', mossTheme),
          ('AmethystDark', amethystTheme),
        ];
        final totalW = (cellW * samples.length).toInt();
        final totalH = (cellH * themes.length).toInt();
        final recorder = ui.PictureRecorder();
        final canvas = ui.Canvas(recorder);

        for (var r = 0; r < themes.length; r++) {
          final (themeName, theme) = themes[r];
          final y0 = r * cellH;
          canvas.drawRect(
            Rect.fromLTWH(0, y0, totalW.toDouble(), cellH),
            Paint()..color = theme.colors.canvas,
          );
          final delegates = IcLottie.buildThemeDelegates(
            theme,
            adaptThemeColors: true,
          );
          for (var c = 0; c < samples.length; c++) {
            final (label, progress) = samples[c];
            final x0 = c * cellW;
            _drawLabel(
              canvas,
              '$themeName · $label',
              x0 + 6,
              y0 + 4,
              theme.colors.inkMuted,
            );
            final drawable = LottieDrawable(comp, delegates: delegates)
              ..setProgress(progress.clamp(0.0, 1.0));
            drawable.draw(
              canvas,
              Rect.fromLTWH(x0 + 8, y0 + 22, cellW - 16, 48),
            );
          }
        }
        final img = await recorder.endRecording().toImage(totalW, totalH);
        await _saveImage(img, 'welcome_intochat_sheet.png');
        img.dispose();

        // 2. All 10 mascot contact sheets + transparent 256x256 hero icons
        const mascots = [
          'ino',
          'sizzy',
          'yasya',
          'ember',
          'mochi',
          'nyx',
          'pip',
          'bramble',
          'kumo',
          'vex',
        ];
        for (final id in mascots) {
          final mComp = await _loadDotLottie(
            'assets/lottie/mascots/$id/$id.lottie',
          );
          final markerNames = mComp.markers.map((m) => m.name).toList();
          final cells = <(String, double)>[];
          for (final name in markerNames) {
            final (s, e) = IcLottie.resolveMarkerRange(mComp, name);
            if (name == 'idle') {
              cells.add(('idle open', s + (e - s) * 0.15));
              cells.add(('idle blink', s + (e - s) * 0.50));
            } else {
              cells.add((name, s + (e - s) * 0.45));
            }
          }
          const mCell = 180.0;
          final w = (mCell * cells.length).toInt();
          final h = (mCell * 2).toInt();
          final mRec = ui.PictureRecorder();
          final mCanvas = ui.Canvas(mRec);
          for (var row = 0; row < 2; row++) {
            final theme = row == 0 ? lightTheme : darkTheme;
            final y0 = row * mCell;
            mCanvas.drawRect(
              Rect.fromLTWH(0, y0, w.toDouble(), mCell),
              Paint()..color = theme.colors.canvas,
            );
            final delegates = IcLottie.buildThemeDelegates(
              theme,
              adaptThemeColors: true,
            );
            for (var c = 0; c < cells.length; c++) {
              final (label, p) = cells[c];
              final x0 = c * mCell;
              _drawLabel(mCanvas, label, x0 + 6, y0 + 4, theme.colors.inkMuted);
              final d = LottieDrawable(mComp, delegates: delegates)
                ..setProgress(p.clamp(0.0, 1.0));
              d.draw(
                mCanvas,
                Rect.fromLTWH(x0 + 10, y0 + 22, mCell - 20, mCell - 26),
              );
            }
          }
          final mImg = await mRec.endRecording().toImage(w, h);
          await _saveImage(mImg, 'mascot_${id}_sheet.png');
          mImg.dispose();

          // Hero 256x256 transparent PNG
          final (idleS, idleE) = IcLottie.resolveMarkerRange(mComp, 'idle');
          final hRec = ui.PictureRecorder();
          final hCanvas = ui.Canvas(hRec);
          final hDraw = LottieDrawable(mComp)
            ..setProgress((idleS + (idleE - idleS) * 0.15).clamp(0.0, 1.0));
          hDraw.draw(hCanvas, const Rect.fromLTWH(0, 0, 256, 256));
          final hImg = await hRec.endRecording().toImage(256, 256);
          await _saveImage(hImg, 'hero_$id.png');
          hImg.dispose();
        }

        // 3. ino_themes_sheet.png (4 runtime palettes)
        final inoComp = await _loadDotLottie(
          'assets/lottie/mascots/ino/ino.lottie',
        );
        const inoStates = ['idle', 'happy', 'thinking', 'excited', 'error'];
        final inoThemes = <(String, IcThemeData)>[
          ('WarmPaper', lightTheme),
          ('WarmInk', darkTheme),
          ('ForestMoss', mossTheme),
          ('Amethyst', amethystTheme),
        ];
        const tCell = 180.0;
        final tw = (tCell * inoStates.length).toInt();
        final th = (tCell * inoThemes.length).toInt();
        final tRec = ui.PictureRecorder();
        final tCanvas = ui.Canvas(tRec);
        for (var r = 0; r < inoThemes.length; r++) {
          final (tName, theme) = inoThemes[r];
          final y0 = r * tCell;
          tCanvas.drawRect(
            Rect.fromLTWH(0, y0, tw.toDouble(), tCell),
            Paint()..color = theme.colors.canvas,
          );
          final delegates = IcLottie.buildThemeDelegates(
            theme,
            adaptThemeColors: true,
          );
          for (var c = 0; c < inoStates.length; c++) {
            final st = inoStates[c];
            final (s, e) = IcLottie.resolveMarkerRange(inoComp, st);
            final x0 = c * tCell;
            _drawLabel(
              tCanvas,
              '$tName · $st',
              x0 + 6,
              y0 + 4,
              theme.colors.inkMuted,
            );
            final d = LottieDrawable(inoComp, delegates: delegates)
              ..setProgress((s + (e - s) * 0.45).clamp(0.0, 1.0));
            d.draw(
              tCanvas,
              Rect.fromLTWH(x0 + 10, y0 + 22, tCell - 20, tCell - 26),
            );
          }
        }
        final tImg = await tRec.endRecording().toImage(tw, th);
        await _saveImage(tImg, 'ino_themes_sheet.png');
        tImg.dispose();

        // 3b. all_mascots_themes_sheet.png (all 10 mascots across 4 V8 themes)
        const aCell = 150.0;
        final aw = (aCell * mascots.length).toInt();
        final ah = (aCell * inoThemes.length).toInt();
        final aRec = ui.PictureRecorder();
        final aCanvas = ui.Canvas(aRec);
        for (var r = 0; r < inoThemes.length; r++) {
          final (_, theme) = inoThemes[r];
          final y0 = r * aCell;
          aCanvas.drawRect(
            Rect.fromLTWH(0, y0, aw.toDouble(), aCell),
            Paint()..color = theme.colors.canvas,
          );
          final del = IcLottie.buildThemeDelegates(
            theme,
            adaptThemeColors: true,
          );
          for (var c = 0; c < mascots.length; c++) {
            final id = mascots[c];
            final mComp = await _loadDotLottie(
              'assets/lottie/mascots/$id/$id.lottie',
            );
            final (s, e) = IcLottie.resolveMarkerRange(mComp, 'idle');
            final x0 = c * aCell;
            final d = LottieDrawable(mComp, delegates: del)
              ..setProgress((s + (e - s) * 0.15).clamp(0.0, 1.0));
            d.draw(
              aCanvas,
              Rect.fromLTWH(x0 + 6, y0 + 6, aCell - 12, aCell - 12),
            );
          }
        }
        final aImg = await aRec.endRecording().toImage(aw, ah);
        await _saveImage(aImg, 'all_mascots_themes_sheet.png');
        aImg.dispose();
      });

      // 4. Full Step 1 Onboarding screenshots (Light & Dark)
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      for (final isDark in [false, true]) {
        final key = GlobalKey();
        final ctrl = IcThemeController(
          initialMode: isDark ? IcThemeMode.dark : IcThemeMode.light,
          initialPreset: 'warm-paper',
        );
        final node = UiNode.parse({
          'kind': 'stepFlow',
          'key': 'stepflow:onboarding',
          'currentStep': 1,
          'totalSteps': 5,
          'stepLabel': 'Step 1 of 5',
          'footerNote': '100% private · local-first',
          'topAction': {
            'kind': 'button',
            'key': 'btn:skip',
            'label': 'Skip for now',
            'variant': 'Ghost',
          },
          'nextAction': {
            'kind': 'button',
            'key': 'btn:next',
            'label': 'Continue →',
            'variant': 'Primary',
          },
          'content': {
            'kind': 'column',
            'align': 'center',
            'gap': 18,
            'children': [
              {
                'kind': 'lottie',
                'key': 'lottie:welcome-hero',
                'source': 'assets/lottie/welcome_intochat.lottie',
                'stateMarker': 'intro',
                'loopMarker': 'cursor_blink',
                'adaptThemeColors': true,
                'width': 420,
                'height': 64,
                'loop': false,
              },
              {
                'kind': 'text',
                'value': 'Choose your living companion and give them a name.',
                'tone': 'muted',
              },
              {
                'kind': 'mascotStage',
                'key': 'mascot:ino',
                'activeMascotId': 'ino',
                'lottieAsset': 'assets/lottie/mascots/ino/ino.lottie',
                'prevLottieAsset': 'assets/lottie/mascots/vex/vex.lottie',
                'nextLottieAsset': 'assets/lottie/mascots/sizzy/sizzy.lottie',
                'caption': 'Ino · Orbital guide · expressive & focused',
                'totalItems': 10,
                'activeIndex': 0,
                'adaptThemeColors': true,
                'onPrev': {'target': '.', 'signal': 'onboarding.step-mascot'},
                'onNext': {'target': '.', 'signal': 'onboarding.step-mascot'},
              },
              {
                'kind': 'grid',
                'columns': 2,
                'gap': 12,
                'children': [
                  {
                    'kind': 'textBox',
                    'key': 'textbox:companion-name',
                    'label': 'Companion Name',
                    'value': 'Ino',
                    'autoFocus': true,
                  },
                  {
                    'kind': 'textBox',
                    'key': 'textbox:owner-name',
                    'label': 'Your Name',
                    'value': 'Owner',
                  },
                ],
              },
            ],
          },
        });

        await tester.pumpWidget(
          RepaintBoundary(
            key: key,
            child: IcRootApp(
              themeController: ctrl,
              home: SizedBox.expand(
                child: IcViewHost(node: node, onDispatch: (_) {}),
              ),
            ),
          ),
        );
        await tester.pump(const Duration(milliseconds: 50));
        await tester.pump(const Duration(milliseconds: 50));

        await tester.runAsync(() async {
          final boundary =
              key.currentContext!.findRenderObject()! as RenderRepaintBoundary;
          final img = await boundary.toImage(pixelRatio: 1.0);
          await _saveImage(
            img,
            isDark ? 'onboarding_step1_dark.png' : 'onboarding_step1_light.png',
          );
          img.dispose();
        });
      }
    },
  );
}
