import 'package:intochat_os_flutter_shell/src/core/node_contracts.dart';
import 'package:test/test.dart';

void main() {
  test('every app UI kind maps to its contract and change signal', () {
    expect(
      NodeContracts.of('view').contract,
      'IntoChat.Modules.Flutter.Views.IView',
    );
    expect(NodeContracts.of('view').changed, 'FlutterViewChanged');
    expect(
      NodeContracts.of('viewport').contract,
      'IntoChat.Modules.Flutter.Viewport.IViewport',
    );
    expect(NodeContracts.of('viewport').changed, 'ViewportChanged');
    expect(
      NodeContracts.of('webbrowser').contract,
      'IntoChat.Modules.Flutter.WebBrowser.IWebBrowser',
    );
    expect(
      NodeContracts.of('confirmation').contract,
      'IntoChat.Confirmation.IConfirmations',
    );
    expect(
      NodeContracts.of('ino.presence').contract,
      'IntoChat.Modules.Apps.IPresence',
    );
    expect(
      NodeContracts.of('os.settings').contract,
      'IntoChat.Modules.Apps.IUserSettings',
    );
    expect(
      NodeContracts.of('os.workspace').contract,
      'IntoChat.Modules.Flutter.Workspace.IWorkspace',
    );
  });

  test('the per-widget and retired legacy kinds are gone', () {
    for (final kind in [
      'button',
      'text',
      'surface',
      'scene',
      'toggle',
      'chat',
      'composer',
      'field',
      'person',
      'collection',
      'card',
      'friends.space',
    ]) {
      expect(() => NodeContracts.of(kind), throwsArgumentError, reason: kind);
    }
  });
}
