abstract final class RemoteControlInjector {
  static bool get isSupported => false;

  static void moveMouseNormalized(double nx, double ny) {}
  static void mouseButton({required String button, required bool down}) {}
  static void mouseWheel({required double dx, required double dy}) {}
  static void keyEvent({required int virtualKey, required bool down}) {}
}
