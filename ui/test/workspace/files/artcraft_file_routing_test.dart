import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/files/artcraft_file_routing.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_browser_client.dart';

void main() {
  group('ArtCraftFileRouting.documentPathOf', () {
    test(
      'uses canonical displayPath preserving subfolders and mount prefix',
      () {
        const item = FileItemDto(
          id: 'w:opaque-id',
          name: 'a.fig',
          kind: 'file',
          connection: 'alice/local-cloud/main',
          displayPath: '/work/sub/nested/a.fig',
        );

        expect(
          ArtCraftFileRouting.documentPathOf(item),
          '/work/sub/nested/a.fig',
        );
      },
    );

    test('preserves /local and /drive mount prefixes from displayPath', () {
      const localItem = FileItemDto(
        id: 'ld:opaque-id',
        name: 'hero.svg',
        kind: 'file',
        connection: 'alice/local-disk/main',
        displayPath: '/local/Documents/designs/hero.svg',
      );
      const driveItem = FileItemDto(
        id: 'gd:opaque-id',
        name: 'deck.fig',
        kind: 'file',
        connection: 'alice/google-drive/main',
        displayPath: '/drive/shared/deck.fig',
      );

      expect(
        ArtCraftFileRouting.documentPathOf(localItem),
        '/local/Documents/designs/hero.svg',
      );
      expect(
        ArtCraftFileRouting.documentPathOf(driveItem),
        '/drive/shared/deck.fig',
      );
    });

    test('normalizes displayPath without leading slash', () {
      const item = FileItemDto(
        id: 'w:opaque-id',
        name: 'a.fig',
        kind: 'file',
        connection: 'alice/local-cloud/main',
        displayPath: 'work/sub/a.fig',
      );

      expect(ArtCraftFileRouting.documentPathOf(item), '/work/sub/a.fig');
    });

    test('infers mount prefix from connection when displayPath is absent', () {
      const localItem = FileItemDto(
        id: 'ld:opaque-id',
        name: 'photo.png',
        kind: 'file',
        connection: 'alice/local-disk/main',
      );
      const driveItem = FileItemDto(
        id: 'gd:opaque-id',
        name: 'spec.fig',
        kind: 'file',
        connection: 'alice/google-drive/main',
      );
      const workItem = FileItemDto(
        id: 'w:opaque-id',
        name: 'draft.fig',
        kind: 'file',
        connection: 'alice/local-cloud/main',
      );

      expect(ArtCraftFileRouting.documentPathOf(localItem), '/local/photo.png');
      expect(ArtCraftFileRouting.documentPathOf(driveItem), '/drive/spec.fig');
      expect(ArtCraftFileRouting.documentPathOf(workItem), '/work/draft.fig');
    });
  });
}
