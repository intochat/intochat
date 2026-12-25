import Cocoa
import FlutterMacOS

class MainFlutterWindow: NSPanel, NSWindowDelegate {
  private var isSecondaryOrOrbWindow = false
  private var isConsoleWindow = false

  override var canBecomeKey: Bool {
    return true
  }

  override func awakeFromNib() {
    let args = CommandLine.arguments
    let isOrb = args.contains("--into-window-kind=orb")
    let isConsole = args.contains("--into-window-kind=console")
    let secondaryTitle = Self.argumentValue(prefix: "--into-window-title=", in: args)
    let isSecondary = args.contains { $0.hasPrefix("--into-window-app=") }
    let hasExternalBase = !(ProcessInfo.processInfo.environment["INTOCHATOS_UI_BASE"] ?? "").isEmpty

    // Prepare INTOCHATOS_UI_BASE & presence token and spawn IntoChat.OS.Kernel in parallel (< 1.5 s cold boot)
    // only for the primary window when not already connected to an external Kernel.
    if !isOrb && !isConsole && !isSecondary && !hasExternalBase {
      KernelSupervisor.shared.bootstrapConcurrently()
    }
    self.isConsoleWindow = isConsole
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
      let defaults = UserDefaults.standard
      if defaults.object(forKey: "intochat.orb.x") != nil &&
         defaults.object(forKey: "intochat.orb.y") != nil {
        let savedOrigin = NSPoint(
          x: defaults.double(forKey: "intochat.orb.x"),
          y: defaults.double(forKey: "intochat.orb.y")
        )
        self.setFrame(NSRect(origin: savedOrigin, size: orbSize), display: true)
      } else if let visibleFrame = NSScreen.main?.visibleFrame {
        let origin = NSPoint(
          x: visibleFrame.maxX - orbSize.width - 24,
          y: visibleFrame.minY + 24
        )
        self.setFrame(NSRect(origin: origin, size: orbSize), display: true)
      } else {
        self.setContentSize(orbSize)
      }
    } else if isConsole {
      self.styleMask = [.borderless, .nonactivatingPanel]
      self.isOpaque = false
      self.backgroundColor = .clear
      self.hasShadow = true
      self.level = .floating
      self.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
      self.isFloatingPanel = true
      self.hidesOnDeactivate = false
      self.title = "IntoChat Console"
      self.centerOnCursorScreen()
    } else if isSecondary {
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
      self.setContentSize(NSSize(width: 1120, height: 760))
    } else {
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
    }

    RegisterGeneratedPlugins(registry: flutterViewController)

    super.awakeFromNib()
  }

  func centerOnCursorScreen() {
    let mouse = NSEvent.mouseLocation
    let targetScreen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
    let consoleSize = NSSize(width: 680, height: 440)
    guard let visibleFrame = targetScreen?.visibleFrame else {
      self.setContentSize(consoleSize)
      return
    }
    let originX = visibleFrame.minX + (visibleFrame.width - consoleSize.width) / 2.0
    let rawY = visibleFrame.maxY - consoleSize.height - (visibleFrame.height * 0.18)
    let clampedY = min(
      max(rawY, visibleFrame.minY + 8),
      max(visibleFrame.minY + 8, visibleFrame.maxY - consoleSize.height - 8)
    )
    self.setFrame(NSRect(origin: NSPoint(x: originX, y: clampedY), size: consoleSize), display: true)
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
    UserDefaults.standard.set(Double(snappedX), forKey: "intochat.orb.x")
    UserDefaults.standard.set(Double(clampedY), forKey: "intochat.orb.y")
  }

  func windowDidResignKey(_ notification: Notification) {
    if isConsoleWindow {
      self.orderOut(nil)
    }
  }

  func windowShouldClose(_ sender: NSWindow) -> Bool {
    if isConsoleWindow {
      sender.orderOut(nil)
      return false
    }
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
