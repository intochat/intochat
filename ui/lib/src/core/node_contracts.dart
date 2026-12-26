final class NodeContract {
  const NodeContract(this.contract, this.changed);

  const NodeContract.source(this.contract, this.changed);
  final String contract, changed;
}

abstract final class NodeContracts {
  static const _byKind = <String, NodeContract>{
    'confirmation': NodeContract('confirmations', 'ConfirmationRequested'),
    'view': NodeContract('view', 'ViewChanged'),
    'webbrowser': NodeContract('webbrowser', 'BrowserObservationChanged'),
    'viewport': NodeContract('viewport', 'ViewportChanged'),
  };

  static const _shellSources = <String, NodeContract>{
    'ino.presence': NodeContract.source('ino.presence', 'PresenceChanged'),
    'os.settings': NodeContract.source('os.settings', 'UserSettingsChanged'),
    'os.workspace': NodeContract.source('ui.workspace', 'WorkspaceChanged'),
  };

  static NodeContract? tryResolve(String kind) =>
      _byKind[kind] ?? _shellSources[kind];

  static NodeContract of(String kind) =>
      tryResolve(kind) ??
      (throw ArgumentError.value(kind, 'kind', 'Unknown app UI kind'));
}
