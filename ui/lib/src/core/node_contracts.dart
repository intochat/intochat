final class NodeContract {
  const NodeContract(this.contract, this.changed);

  const NodeContract.source(this.contract, this.changed);
  final String contract, changed;
}

abstract final class NodeContracts {
  static const _byKind = <String, NodeContract>{
    'confirmation': NodeContract(
      'IntoChat.Confirmation.IConfirmations',
      'ConfirmationRequested',
    ),
    'view': NodeContract(
      'IntoChat.Modules.Flutter.Views.IView',
      'FlutterViewChanged',
    ),
    'webbrowser': NodeContract(
      'IntoChat.Modules.Flutter.WebBrowser.IWebBrowser',
      'BrowserObservationChanged',
    ),
    'viewport': NodeContract(
      'IntoChat.Modules.Flutter.Viewport.IViewport',
      'ViewportChanged',
    ),
  };

  static const _shellSources = <String, NodeContract>{
    'ino.presence': NodeContract.source(
      'IntoChat.Modules.Apps.IPresence',
      'PresenceChanged',
    ),
    'os.settings': NodeContract.source(
      'IntoChat.Modules.Apps.IUserSettings',
      'UserSettingsChanged',
    ),
    'os.workspace': NodeContract.source(
      'IntoChat.Modules.Flutter.Workspace.IWorkspace',
      'WorkspaceChanged',
    ),
  };

  static NodeContract? tryResolve(String kind) =>
      _byKind[kind] ?? _shellSources[kind];

  static NodeContract of(String kind) =>
      tryResolve(kind) ??
      (throw ArgumentError.value(kind, 'kind', 'Unknown app UI kind'));
}
