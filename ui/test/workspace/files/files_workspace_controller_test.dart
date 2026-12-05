import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_browser_client.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_workspace_controller.dart';

class FakeFilesBrowserClient implements FilesBrowserClient {
  final changesController = StreamController<Map<String, dynamic>>.broadcast();

  List<StorageSummaryDto> storages = const [
    StorageSummaryDto(
      connection: 'local',
      label: 'Workspace',
      kind: 'workspace',
      usedBytes: 512 * 1024 * 1024,
      totalBytes: 2 * 1024 * 1024 * 1024,
    ),
    StorageSummaryDto(
      connection: 'gdrive',
      label: 'Google Drive',
      kind: 'drive',
      usedBytes: 1024 * 1024 * 1024,
      totalBytes: 15 * 1024 * 1024 * 1024,
    ),
  ];

  final Map<String, DirectoryPageDto> pages = {
    'local::root': DirectoryPageDto(
      connection: 'local',
      items: [
        FileItemDto(
          id: 'f-docs',
          name: 'Documents',
          kind: 'folder',
          connection: 'local',
          modifiedAt: DateTime.utc(2026, 4, 1),
        ),
        FileItemDto(
          id: 'readme',
          name: 'README.md',
          kind: 'file',
          connection: 'local',
          sizeBytes: 2048,
          modifiedAt: DateTime.utc(2026, 4, 10),
          contentUrl: '/brains/b1/storage/local/items/readme',
        ),
        FileItemDto(
          id: 'notes',
          name: 'notes.txt',
          kind: 'file',
          connection: 'local',
          sizeBytes: 512,
          modifiedAt: DateTime.utc(2026, 4, 5),
        ),
      ],
      uploadTicketBaseUrl: '/brains/b1/storage/local/items/root/upload-ticket',
    ),
    'local::f-docs': const DirectoryPageDto(
      connection: 'local',
      folderId: 'f-docs',
      breadcrumbs: [BreadcrumbDto(id: 'f-docs', name: 'Documents')],
      items: [
        FileItemDto(
          id: 'spec',
          name: 'spec.md',
          kind: 'file',
          connection: 'local',
          sizeBytes: 4096,
        ),
      ],
    ),
  };

  final List<String> calls = [];
  List<OperationStatusDto> operations = const [];

  @override
  Future<List<StorageSummaryDto>> listStorages() async {
    calls.add('ListStorages');
    return storages;
  }

  @override
  Future<DirectoryPageDto> browse({
    required String connection,
    String? folderId,
    String? cursor,
    int pageSize = 100,
  }) async {
    calls.add('Browse:$connection:${folderId ?? 'root'}');
    return pages['$connection::${folderId ?? 'root'}'] ??
        DirectoryPageDto(connection: connection, folderId: folderId);
  }

  @override
  Future<SearchResultsDto> search({
    required String query,
    String? connection,
    String? withinFolderId,
    bool everywhere = false,
  }) async {
    calls.add('Search:$query:$everywhere');
    return SearchResultsDto(
      query: query,
      groups: const [
        SearchGroupDto(
          connection: 'local',
          label: 'Workspace',
          items: [
            FileItemDto(
              id: 'readme',
              name: 'README.md',
              kind: 'file',
              connection: 'local',
              sizeBytes: 2048,
            ),
          ],
        ),
      ],
    );
  }

  @override
  Future<FilePreviewDto> preview({
    required String connection,
    required String itemId,
  }) async {
    calls.add('Preview:$connection:$itemId');
    return FilePreviewDto(
      connection: connection,
      itemId: itemId,
      name: 'README.md',
      kind: 'text',
      textContent: '# Hello IntoChat',
      editable: true,
    );
  }

  @override
  Future<List<OperationStatusDto>> listOperations() async => operations;

  @override
  Future<void> createFolder({
    required String connection,
    String? parentFolderId,
    required String name,
  }) async {
    calls.add('CreateFolder:$connection:$name');
  }

  @override
  Future<void> writeText({
    required String connection,
    String? parentFolderId,
    required String name,
    required String content,
    String conflict = 'fail',
  }) async {
    calls.add('WriteText:$connection:$name:$conflict');
  }

  @override
  Future<void> rename({
    required String connection,
    required String itemId,
    required String newName,
  }) async {
    calls.add('Rename:$itemId:$newName');
  }

  @override
  Future<void> transfer({
    required String sourceConnection,
    required String sourceItemId,
    required String destConnection,
    String? destFolderId,
    required bool isMove,
    String conflict = 'fail',
  }) async {
    calls.add(
      'Transfer:$sourceItemId->$destConnection:${isMove ? 'move' : 'copy'}',
    );
  }

  @override
  Future<void> trash({
    required String connection,
    required String itemId,
  }) async {
    calls.add('Trash:$itemId');
  }

  @override
  Future<void> cancelOperation(String operationId) async {
    calls.add('CancelOp:$operationId');
  }

  @override
  Future<Uint8List?> downloadBytes(String contentUrl) async =>
      Uint8List.fromList([1, 2, 3]);

  @override
  Future<void> uploadBytes({
    required String uploadTicketBaseUrl,
    required String name,
    required Uint8List bytes,
    String? mimeType,
  }) async {
    calls.add('Upload:$name:${bytes.length}');
  }

  @override
  Stream<Map<String, dynamic>> watchChanges() => changesController.stream;
}

void main() {
  test('loads storages, navigates history, sorts, and multi-selects', () async {
    final client = FakeFilesBrowserClient();
    final ctrl = FilesWorkspaceController(client: client);
    addTearDown(() {
      ctrl.dispose();
      client.changesController.close();
    });

    await ctrl.initialize();
    expect(ctrl.storages.length, 2);
    expect(ctrl.activeConnection, 'local');
    expect(ctrl.sortedItems.first.isFolder, isTrue);
    expect(ctrl.sortedItems.map((e) => e.id).toList(), [
      'f-docs',
      'notes',
      'readme',
    ]);

    // Sort by size descending (folders still first)
    ctrl.setSort(FilesSortField.size);
    ctrl.setSort(FilesSortField.size);
    expect(ctrl.sortedItems.map((e) => e.id).toList(), [
      'f-docs',
      'readme',
      'notes',
    ]);

    // Multi-selection & range
    ctrl.selectSingle('f-docs');
    ctrl.selectRange('notes');
    expect(ctrl.selectedIds, {'f-docs', 'readme', 'notes'});
    ctrl.clearSelection();
    expect(ctrl.selectedIds, isEmpty);

    // Navigate into folder, then back and forward
    await ctrl.browse('local', folderId: 'f-docs');
    expect(ctrl.activeFolderId, 'f-docs');
    expect(ctrl.canGoBack, isTrue);
    expect(ctrl.canGoUp, isTrue);

    await ctrl.goBack();
    expect(ctrl.activeFolderId, isNull);
    expect(ctrl.canGoForward, isTrue);

    await ctrl.goForward();
    expect(ctrl.activeFolderId, 'f-docs');
  });

  test('mutations, clipboard paste, quickview, and live change refresh', () async {
    final client = FakeFilesBrowserClient();
    final ctrl = FilesWorkspaceController(client: client);
    addTearDown(() {
      ctrl.dispose();
      client.changesController.close();
    });

    await ctrl.initialize();
    // At synthetic storage root (activeFolderId == null), creation is guarded.
    expect(ctrl.canCreateInCurrentFolder, isFalse);
    await ctrl.createFolder('BlockedAtRoot');
    expect(client.calls, isNot(contains('CreateFolder:local:BlockedAtRoot')));

    // Inside a real folder, creation succeeds.
    await ctrl.browse('local', folderId: 'f-docs');
    expect(ctrl.canCreateInCurrentFolder, isTrue);
    await ctrl.createFolder('NewDir');
    await ctrl.createTextFile('hello.txt', 'hi');

    await ctrl.browse('local');
    ctrl.selectSingle('readme');
    await ctrl.openQuickView(ctrl.primarySelectedItem!);
    expect(ctrl.quickViewOpen, isTrue);
    expect(ctrl.preview?.textContent, '# Hello IntoChat');

    await ctrl.savePreviewText('# Updated');
    ctrl.selectSingle('readme');
    ctrl.copySelected(isMove: false);
    await ctrl.paste();
    ctrl.selectSingle('readme');
    await ctrl.trashSelected();

    expect(client.calls, contains('CreateFolder:local:NewDir'));
    expect(client.calls, contains('WriteText:local:hello.txt:fail'));
    expect(client.calls, contains('WriteText:local:README.md:overwrite'));
    expect(client.calls, contains('Transfer:readme->local:copy'));
    expect(client.calls, contains('Trash:readme'));

    // Live signal refreshes active listing
    final before = client.calls.length;
    client.changesController.add({'kind': 'changed'});
    await Future<void>.delayed(const Duration(milliseconds: 20));
    expect(client.calls.length, greaterThan(before));
  });
}
