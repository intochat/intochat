import Cocoa
import FlutterMacOS

class MainFlutterWindow: NSWindow, NSWindowDelegate {
  private var isSecondaryOrOrbWindow = false

  override func awakeFromNib() {
    // Prepare INTOCHATOS_UI_BASE & presence token and spawn IntoChat.OS.Kernel in parallel (< 1.5 s cold boot)
    // before the Flutter engine evaluates Platform.environment.
    KernelSupervisor.shared.bootstrapConcurrently()

    let args = CommandLine.arguments
    let isOrb = args.contains("--into-window-kind=orb")
    let secondaryTitle = Self.argumentValue(prefix: "--into-window-title=", in: args)
    let isSecondary = args.contains { $0.hasPrefix("--into-window-app=") }
    self.isSecondaryOrOrbWindow = isOrb || isSecondary

    let flutterViewController = FlutterViewController()
    let windowFrame = self.frame
    self.contentViewController = flutterViewController
    self.setFrame(windowFrame, display: true)
    self.isReleasedWhenClosed = false
    self.delegate = self

    if isOrb {
      self.styleMask = [.borderless]
      self.isOpaque = false
      self.backgroundColor = .clear
      self.hasShadow = false
      self.level = .floating
      self.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
      self.isMovableByWindowBackground = true
      self.title = "Ino"
      let orbSize = NSSize(width: 148, height: 164)
      if let visibleFrame = NSScreen.main?.visibleFrame {
        let origin = NSPoint(
          x: visibleFrame.maxX - orbSize.width - 24,
          y: visibleFrame.minY + 24
        )
        self.setFrame(NSRect(origin: origin, size: orbSize), display: true)
      } else {
        self.setContentSize(orbSize)
      }
    } else if isSecondary {
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
      self.setContentSize(NSSize(width: 1120, height: 760))
    } else {
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
    }

    RegisterGeneratedPlugins(registry: flutterViewController)

    super.awakeFromNib()
  }

  func snapOrbToEdge() {
    guard let screenFrame = (self.screen ?? NSScreen.main)?.visibleFrame else { return }
    let margin: CGFloat = 16
    let current = self.frame
    let distLeft = abs(current.minX - screenFrame.minX)
    let distRight = abs(screenFrame.maxX - current.maxX)
    let snappedX = distLeft <= distRight
      ? screenFrame.minX + margin
      : screenFrame.maxX - current.width - margin
    let clampedY = min(
      max(current.minY, screenFrame.minY + margin),
      screenFrame.maxY - current.height - margin
    )
    self.setFrameOrigin(NSPoint(x: snappedX, y: clampedY))
  }

  func windowShouldClose(_ sender: NSWindow) -> Bool {
    if isSecondaryOrOrbWindow {
      return true
    }
    // Hide the primary window on Cmd+W / red close button instead of destroying the Flutter engine,
    // keeping Brain, :7443 Mesh, and CI runners alive in the macOS Menu Bar.
    sender.orderOut(nil)
    return false
  }

  private static func argumentValue(prefix: String, in args: [String]) -> String? {
    for arg in args where arg.hasPrefix(prefix) {
      return String(arg.dropFirst(prefix.count))
    }
    return nil
  }
}
