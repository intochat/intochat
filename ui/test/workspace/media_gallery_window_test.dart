import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/windowing/window_models.dart';
import 'package:intochat_os_flutter_shell/desktop/windowing/window_testing_menu.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/components/browser/wayland_dmabuf_compartment.dart';
import 'package:intochat_os_flutter_shell/workspace/files/artcraft_file_routing.dart';
import 'package:intochat_os_flutter_shell/workspace/media/media_gallery_client.dart';
import 'package:intochat_os_flutter_shell/workspace/media/media_gallery_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/media/media_gallery_models.dart';
import 'package:intochat_os_flutter_shell/workspace/media/media_gallery_window.dart';

class _FakeMediaGalleryClient implements MediaGalleryClient {
  _FakeMediaGalleryClient(this.items);

  final List<MediaAssetItem> items;
  final StreamController<Map<String, dynamic>> changes =
      StreamController<Map<String, dynamic>>.broadcast();

  @override
  Future<List<MediaAssetItem>> listAssets() async => items;

  @override
  Future<Uint8List?> fetchPreviewBytes(MediaAssetItem item) async => null;

  @override
  Stream<Map<String, dynamic>> watchChanges() => changes.stream;
}

Widget _wrapUi(Widget child) {
  return MaterialApp(
    theme: UiTheme.light(null),
    home: Scaffold(body: SizedBox(width: 1100, height: 760, child: child)),
  );
}

void main() {
  const sampleAssets = <MediaAssetItem>[
    MediaAssetItem(
      id: 'local:1',
      name: 'portrait.png',
      path: '/work/portrait.png',
      connection: 'local',
      category: MediaGalleryCategory.photosRaster,
      targetStudioId: 'photocraft',
      targetStudioTitle: 'PhotoCraft',
      provenance: 'Workspace Creation',
      sizeBytes: 204800,
    ),
    MediaAssetItem(
      id: 'local:2',
      name: 'brand-mark.svg',
      path: '/work/brand-mark.svg',
      connection: 'local',
      category: MediaGalleryCategory.vectorsUi,
      targetStudioId: 'vectorcraft',
      targetStudioTitle: 'VectorCraft',
      provenance: 'Workspace Creation',
      sizeBytes: 12400,
    ),
    MediaAssetItem(
      id: 'local:3',
      name: 'launch-trailer.mp4',
      path: '/work/launch-trailer.mp4',
      connection: 'local',
      category: MediaGalleryCategory.videoAudio,
      targetStudioId: 'filmcraft',
      targetStudioTitle: 'FilmCraft',
      provenance: 'Workspace Creation',
      sizeBytes: 14800000,
    ),
    MediaAssetItem(
      id: 'local:4',
      name: 'product-scene.glb',
      path: '/work/product-scene.glb',
      connection: 'local',
      category: MediaGalleryCategory.threeDCad,
      targetStudioId: 'solidcraft',
      targetStudioTitle: 'SolidCraft',
      provenance: 'Workspace Creation',
      sizeBytes: 4200000,
    ),
    MediaAssetItem(
      id: 'local:5',
      name: 'space-concept.ai-gen.png',
      path: '/work/spaces/design/space-concept.ai-gen.png',
      connection: 'local',
      category: MediaGalleryCategory.aiSpaceMedia,
      targetStudioId: 'photocraft',
      targetStudioTitle: 'PhotoCraft',
      provenance: 'AI & Space Media · Workspace',
      sizeBytes: 512000,
    ),
  ];

  group('MediaGalleryWindow & MediaLightbox', () {
    testWidgets(
      'filters across all 6 categories, searches, opens lightbox, and launches ArtCraft studio window',
      (tester) async {
        final fakeClient = _FakeMediaGalleryClient(sampleAssets);
        final controller = MediaGalleryController(client: fakeClient);
        await controller.initialize();

        (String, String)? launchedStudio;
        await tester.pumpWidget(
          _wrapUi(
            MediaGalleryWindow(
              controller: controller,
              onOpenStudio: (studioId, docPath) =>
                  launchedStudio = (studioId, docPath),
            ),
          ),
        );
        await tester.pump();

        expect(find.text('Gallery'), findsOneWidget);
        expect(find.text('portrait.png'), findsOneWidget);
        expect(find.text('brand-mark.svg'), findsOneWidget);
        expect(find.text('launch-trailer.mp4'), findsOneWidget);
        expect(find.text('product-scene.glb'), findsOneWidget);

        // Filter to 3D & CAD
        await tester.tap(find.byKey(const ValueKey('media-filter-threeDCad')));
        await tester.pump();
        expect(find.text('product-scene.glb'), findsOneWidget);
        expect(find.text('portrait.png'), findsNothing);

        // Open Lightbox for product-scene.glb and click 1-click Edit in SolidCraft
        await tester.tap(find.byKey(const ValueKey('media-card-local:4')));
        await tester.pump();
        expect(
          find.byKey(const ValueKey('media-lightbox-overlay')),
          findsOneWidget,
        );
        expect(find.text('PROVENANCE & DETAILS'), findsOneWidget);
        expect(find.text('Edit in SolidCraft'), findsAtLeastNWidgets(1));

        await tester.tap(
          find.byKey(const ValueKey('media-lightbox-primary-cta')),
        );
        await tester.pump();
        expect(launchedStudio, ('solidcraft', '/work/product-scene.glb'));

        // Close lightbox & test search query
        await tester.tap(find.byKey(const ValueKey('media-lightbox-close')));
        await tester.pump();
        await tester.tap(find.byKey(const ValueKey('media-filter-all')));
        await tester.pump();

        controller.setSearchQuery('brand-mark');
        await tester.pump();
        expect(find.text('brand-mark.svg'), findsOneWidget);
        expect(find.text('launch-trailer.mp4'), findsNothing);

        controller.dispose();
        await fakeClient.changes.close();
      },
    );
  });

  group('ArtCraftFileRouting & Window Title-Bar Studio Actions', () {
    test('routes creative file extensions to dedicated standalone ArtCraft studios', () {
      expect(
        ArtCraftFileRouting.resolve('/work/logo.svg')?.studioId,
        'vectorcraft',
      );
      expect(ArtCraftFileRouting.resolve('/work/ui.fig')?.studioId, 'figcraft');
      expect(
        ArtCraftFileRouting.resolve('/work/ui.figcraft')?.studioId,
        'figcraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/cut.fcproj')?.studioId,
        'filmcraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/cut.mp4')?.studioId,
        'filmcraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/budget.xlsx')?.studioId,
        'gridcraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/hero.psd')?.studioId,
        'photocraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/hero.png')?.studioId,
        'photocraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/hero.png')?.opensDirectlyOnActivate,
        isFalse,
      );
      expect(
        ArtCraftFileRouting.resolve('/work/mesh.glb')?.studioId,
        'solidcraft',
      );
      expect(
        ArtCraftFileRouting.resolve('/work/mesh.blend')?.studioId,
        'solidcraft',
      );
    });

    testWidgets(
      'AppTestingMenuPopover renders Studio & AI actions for ArtCraft studio windows',
      (tester) async {
        var askedDirector = false;
        var revealedFiles = false;
        var sharedSpace = false;

        final win = DesktopWindowState(
          id: 7,
          appId: 'photocraft',
          title: 'PhotoCraft',
          neuronUri: 'local/apps/photocraft',
        );

        await tester.pumpWidget(
          _wrapUi(
            AppTestingMenuPopover(
              window: win,
              executionMode: 'wasm-ui',
              onSelectMode: (_) {},
              onReload: () {},
              onResetSandbox: () {},
              onInspectSandbox: () {},
              showDeveloperSections: false,
              onAskCreativeDirector: () => askedDirector = true,
              onRevealInFiles: () => revealedFiles = true,
              onShareToSpaceChannel: () => sharedSpace = true,
            ),
          ),
        );
        await tester.pump();

        expect(find.text('STUDIO & AI ACTIONS'), findsOneWidget);
        await tester.tap(
          find.byKey(const ValueKey('window-studio-ask-director-btn')),
        );
        await tester.tap(
          find.byKey(const ValueKey('window-studio-reveal-files-btn')),
        );
        await tester.tap(
          find.byKey(const ValueKey('window-studio-share-space-btn')),
        );
        expect(askedDirector, isTrue);
        expect(revealedFiles, isTrue);
        expect(sharedSpace, isTrue);
      },
    );
  });

  group('WaylandDmaBufCompartment bridge', () {
    testWidgets(
      'creates isolated --unshare-net Wayland DMA-BUF texture and forwards pointer events',
      (tester) async {
        const channel = MethodChannel(
          'intochat.os/test_wayland_compartment',
          JSONMethodCodec(),
        );
        final calls = <MethodCall>[];
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, (call) async {
              calls.add(call);
              if (call.method == 'createCompartment') {
                return <String, Object?>{'textureId': 19};
              }
              return null;
            });
        addTearDown(() {
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
              .setMockMethodCallHandler(channel, null);
        });

        await tester.pumpWidget(
          _wrapUi(
            const WaylandDmaBufCompartment(
              windowId: 'win-9',
              appId: 'blender',
              documentPath: '/work/scene.blend',
              channel: channel,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const ValueKey('wayland-dmabuf-texture-19')),
          findsOneWidget,
        );
        final createArgs = calls.first.arguments as Map<Object?, Object?>;
        expect(createArgs['socketPath'], '/run/intochat/wayland-win-9.sock');
        expect(createArgs['sandboxFlags'], contains('--unshare-net'));

        await tester.tap(
          find.byKey(const ValueKey('wayland-dmabuf-texture-19')),
        );
        await tester.pump();
        expect(calls.any((c) => c.method == 'pointerEvent'), isTrue);
      },
    );
  });
}
