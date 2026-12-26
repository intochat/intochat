import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/app_surface_factory.dart';
import 'package:intochat_os_flutter_shell/workspace/artcraft/artcraft_studio_surface.dart';
import 'package:intochat_os_flutter_shell/workspace/codebase/codebase_workspace_window.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_workspace_window.dart';
import 'package:intochat_os_flutter_shell/workspace/media/media_gallery_window.dart';
import 'package:intochat_os_flutter_shell/workspace/notes/notes_recorder_window.dart';
import 'package:intochat_os_flutter_shell/workspace/shell_activation_router.dart';

BrainSessionController _makeSession() =>
    BrainSessionController(brainId: 'brain-test');

ShellActivationRouter _makeRouter() => ShellActivationRouter(
  readState: () => const ShellRoutingState(currentBrain: 'brain-test'),
  sendAct: (_, _) async => null,
);

Widget _buildFactorySurface(
  BrainSessionController session,
  ShellActivationRouter router,
  String appId,
) {
  return AppSurfaceFactory.build(
    windowId: 'win-$appId',
    appId: appId,
    viewportUri: AppSurfaceFactory.defaultViewportUriFor(
      appId,
      brainId: session.brainId,
    ),
    session: session,
    router: router,
    onLaunchApp: (_, {openInput}) {},
    keyPrefix: 'test',
  );
}

void main() {
  group('AppSurfaceFactory.build Wave 4 routing', () {
    late BrainSessionController session;
    late ShellActivationRouter router;

    setUp(() {
      session = _makeSession();
      router = _makeRouter();
    });

    tearDown(() => session.dispose());

    test(
      'routes GridCraft, PhotoCraft, and Sculta to ArtCraftStudioSurface',
      () {
        expect(
          _buildFactorySurface(session, router, 'gridcraft'),
          isA<ArtCraftStudioSurface>(),
        );
        expect(
          _buildFactorySurface(session, router, 'artcraft:photocraft'),
          isA<ArtCraftStudioSurface>(),
        );
        expect(
          _buildFactorySurface(session, router, 'artcraft/sculta'),
          isA<ArtCraftStudioSurface>(),
        );
        expect(isArtCraftApp('sculta'), isTrue);
        expect(isArtCraftApp('artcraft/sculta'), isTrue);
        expect(artCraftDefaultWebPorts['sculta'], 18099);
      },
    );

    test(
      'routes Codebase, Files, MediaGallery, and Notes to native windows',
      () {
        expect(
          _buildFactorySurface(session, router, 'codebase'),
          isA<CodebaseWorkspaceWindow>(),
        );
        expect(
          _buildFactorySurface(session, router, 'files'),
          isA<FilesWorkspaceWindow>(),
        );
        expect(
          _buildFactorySurface(session, router, 'media-gallery'),
          isA<MediaGalleryWindow>(),
        );
        expect(
          _buildFactorySurface(session, router, 'notes'),
          isA<NotesRecorderWindow>(),
        );
      },
    );

    test('routes Data Studio to ViewHost', () {
      expect(
        _buildFactorySurface(session, router, 'data-studio'),
        isA<ViewHost>(),
      );
    });
  });

  group('ArtCraftStudioSurface live state rendering', () {
    testWidgets('renders GridCraft cells and formulas', (tester) async {
      final session = _makeSession();
      addTearDown(session.dispose);

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: ArtCraftStudioSurface(
              session: session,
              appId: 'gridcraft',
              documentPath: '/sheets/q4.grid',
              refreshInterval: null,
              stateLoader: (brainId, studioId) async => {
                'revision': 4,
                'cells': {
                  'A1': {'value': 'Revenue', 'formula': ''},
                  'B1': {'value': '4200', 'formula': '=SUM(B2:B5)'},
                },
              },
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('gridcraft'), findsOneWidget);
      expect(find.text('/sheets/q4.grid'), findsOneWidget);
      expect(find.text('rev 4'), findsOneWidget);
      expect(find.text('Revenue'), findsOneWidget);
      expect(find.text('=SUM(B2:B5)'), findsOneWidget);
    });

    testWidgets('renders PhotoCraft layer stack and Alpha Mask badge', (
      tester,
    ) async {
      final session = _makeSession();
      addTearDown(session.dispose);

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: ArtCraftStudioSurface(
              session: session,
              appId: 'artcraft:photocraft',
              refreshInterval: null,
              stateLoader: (brainId, studioId) async => {
                'revision': 7,
                'documentPath': '/designs/hero.photo',
                'layers': [
                  {
                    'name': 'Hero Subject',
                    'visible': true,
                    'alphaMask': true,
                    'blendMode': 'multiply',
                  },
                  {
                    'name': 'Background',
                    'visible': true,
                    'alphaMask': false,
                    'blendMode': 'normal',
                  },
                ],
              },
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('photocraft'), findsOneWidget);
      expect(find.text('rev 7'), findsOneWidget);
      expect(find.text('Hero Subject'), findsOneWidget);
      expect(find.text('Alpha Mask'), findsOneWidget);
      expect(find.text('multiply'), findsOneWidget);
      expect(find.text('Background'), findsOneWidget);
    });
  });
}
