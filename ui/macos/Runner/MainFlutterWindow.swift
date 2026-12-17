import Cocoa
import FlutterMacOS

class MainFlutterWindow: NSWindow, NSWindowDelegate {
  override func awakeFromNib() {
    // Prepare INTOCHATOS_UI_BASE & presence token and spawn IntoChat.OS.Kernel in parallel (< 1.5 s cold boot)
    // before the Flutter engine evaluates Platform.environment.
    KernelSupervisor.shared.bootstrapConcurrently()

    let flutterViewController = FlutterViewController()
    let windowFrame = self.frame
    self.contentViewController = flutterViewController
    self.setFrame(windowFrame, display: true)
    self.title = "IntoChat OS"
    self.isReleasedWhenClosed = false
    self.delegate = self

    RegisterGeneratedPlugins(registry: flutterViewController)

    super.awakeFromNib()
  }

  func windowShouldClose(_ sender: NSWindow) -> Bool {
    // Hide the window on Cmd+W / red close button instead of destroying the Flutter engine,
    // keeping Brain, :7443 Mesh, and CI runners alive in the macOS Menu Bar.
    sender.orderOut(nil)
    return false
  }
}
