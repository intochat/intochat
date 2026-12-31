final class ArtCraftEmbedController {
  Future<void> Function(String saveId, String? path, {bool cancelled})?
  _completeSaveTarget;
  Future<void> Function(String reqId, List<String> paths, {bool cancelled})?
  _completeFsOpen;
  Future<void> Function(String path)? _openDocumentPath;
  Future<void> Function(bool hidden)? _setPlatformViewHidden;

  void attach({
    required Future<void> Function(
      String saveId,
      String? path, {
      bool cancelled,
    })
    completeSaveTarget,
    required Future<void> Function(
      String reqId,
      List<String> paths, {
      bool cancelled,
    })
    completeFsOpen,
    required Future<void> Function(String path) openDocumentPath,
    Future<void> Function(bool hidden)? setPlatformViewHidden,
  }) {
    _completeSaveTarget = completeSaveTarget;
    _completeFsOpen = completeFsOpen;
    _openDocumentPath = openDocumentPath;
    _setPlatformViewHidden = setPlatformViewHidden;
  }

  void detach() {
    _completeSaveTarget = null;
    _completeFsOpen = null;
    _openDocumentPath = null;
    _setPlatformViewHidden = null;
  }

  Future<void> completeSaveTarget(
    String saveId,
    String? path, {
    bool cancelled = false,
  }) async {
    final fn = _completeSaveTarget;
    if (fn != null) {
      await fn(saveId, path, cancelled: cancelled);
    }
  }

  Future<void> completeFsOpen(
    String reqId,
    List<String> paths, {
    bool cancelled = false,
  }) async {
    final fn = _completeFsOpen;
    if (fn != null) {
      await fn(reqId, paths, cancelled: cancelled);
    }
  }

  Future<void> openDocumentPath(String path) async {
    final fn = _openDocumentPath;
    if (fn != null) {
      await fn(path);
    }
  }

  Future<void> setPlatformViewHidden(bool hidden) async {
    final fn = _setPlatformViewHidden;
    if (fn != null) {
      await fn(hidden);
    }
  }
}
