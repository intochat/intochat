import 'package:intochat_os_flutter_shell/src/core/node_contracts.dart';
import 'package:test/test.dart';

void main() {
  test('every app UI kind maps to its contract and change signal', () {
    expect(NodeContracts.of('view').contract, 'view');
    expect(NodeContracts.of('view').changed, 'ViewChanged');
    expect(NodeContracts.of('viewport').contract, 'viewport');
    expect(NodeContracts.of('viewport').changed, 'ViewportChanged');
    expect(NodeContracts.of('webbrowser').contract, 'webbrowser');
    expect(NodeContracts.of('confirmation').contract, 'confirmations');
    expect(NodeContracts.of('ino.presence').contract, 'ino.presence');
    expect(NodeContracts.of('os.settings').contract, 'os.settings');
    expect(NodeContracts.of('os.workspace').contract, 'ui.workspace');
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
