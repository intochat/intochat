import Cocoa
import FlutterMacOS

class MainFlutterWindow: NSPanel, NSWindowDelegate {
  private var isSecondaryOrOrbWindow = false
  private var isConsoleWindow = false
  private var isOrbWindow = false
  private var isOrbDragging = false
  private var dragStartMouse = NSPoint.zero
  private var dragStartOrigin = NSPoint.zero
  private var lastMouseDownScreen: NSPoint?
  private var lastMouseDownOrigin: NSPoint?

  override var canBecomeKey: Bool {
    return true
  }

  override func sendEvent(_ event: NSEvent) {
    if isOrbWindow {
      switch event.type {
      case .leftMouseDown:
        isOrbDragging = false
        lastMouseDownScreen = NSEvent.mouseLocation
        lastMouseDownOrigin = frame.origin
      case .leftMouseDragged:
        if isOrbDragging {
          updateOrbDragPosition()
          return
        }
      case .leftMouseUp:
        lastMouseDownScreen = nil
        lastMouseDownOrigin = nil
        if isOrbDragging {
          finishOrbDrag()
        }
      case .mouseMoved:
        if isOrbDragging && (NSEvent.pressedMouseButtons & 1) == 0 {
          finishOrbDrag()
        }
      default:
        break
      }
    }
    super.sendEvent(event)
  }

  override func awakeFromNib() {
    let args = CommandLine.arguments
    let isOrb = args.contains("--into-window-kind=orb")
    let isConsole = args.contains("--into-window-kind=console")
    let isTray = args.contains("--into-window-kind=tray")
    let isSecure = args.contains("--into-window-kind=secure")
    let secondaryTitle = Self.argumentValue(prefix: "--into-window-title=", in: args)
    let isSecondary = args.contains { $0.hasPrefix("--into-window-app=") }
    let reqW = Self.argumentValue(prefix: "--into-window-w=", in: args).flatMap(Int.init) ?? 0
    let reqH = Self.argumentValue(prefix: "--into-window-h=", in: args).flatMap(Int.init) ?? 0
    let reqMinW = Self.argumentValue(prefix: "--into-window-min-w=", in: args).flatMap(Int.init) ?? 0
    let reqMinH = Self.argumentValue(prefix: "--into-window-min-h=", in: args).flatMap(Int.init) ?? 0
    let hasExternalBase = !(ProcessInfo.processInfo.environment["INTOCHATOS_UI_BASE"] ?? "").isEmpty

    // Prepare INTOCHATOS_UI_BASE & presence token and spawn IntoChat.OS.Kernel in parallel (< 1.5 s cold boot)
    // only for the primary window when not already connected to an external Kernel.
    if !isOrb && !isConsole && !isTray && !isSecondary && !hasExternalBase {
      KernelSupervisor.shared.bootstrapConcurrently()
    }
    self.isConsoleWindow = isConsole || isTray
    self.isOrbWindow = isOrb
    self.isSecondaryOrOrbWindow = isOrb || isSecondary || isTray

    let project = FlutterDartProject()
    let cliArgs = Array(CommandLine.arguments.dropFirst())
    if !cliArgs.isEmpty {
      project.dartEntrypointArguments = cliArgs
    }
    let flutterViewController = FlutterViewController(project: project)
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
      self.isMovableByWindowBackground = false
      self.title = "Ino"
      let orbSize = NSSize(width: 148, height: 164)
      let defaults = UserDefaults.standard
      if defaults.object(forKey: "intochat.orb.x") != nil &&
         defaults.object(forKey: "intochat.orb.y") != nil {
        let savedOrigin = NSPoint(
          x: defaults.double(forKey: "intochat.orb.x"),
          y: defaults.double(forKey: "intochat.orb.y")
        )
        let savedRect = NSRect(origin: savedOrigin, size: orbSize)
        if NSScreen.screens.contains(where: { $0.visibleFrame.intersects(savedRect) }) {
          self.setFrame(savedRect, display: true)
        } else if let visibleFrame = NSScreen.main?.visibleFrame {
          let origin = NSPoint(
            x: visibleFrame.maxX - orbSize.width - 24,
            y: visibleFrame.minY + 24
          )
          self.setFrame(NSRect(origin: origin, size: orbSize), display: true)
        } else {
          self.setContentSize(orbSize)
        }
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
    } else if isTray {
      self.styleMask = [.borderless, .nonactivatingPanel]
      self.isOpaque = false
      self.backgroundColor = .clear
      self.hasShadow = true
      self.level = .floating
      self.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
      self.isFloatingPanel = true
      self.hidesOnDeactivate = true
      self.title = "IntoChat Tray"
      self.setContentSize(NSSize(width: 348, height: 430))
    } else if isSecondary {
      self.styleMask.formUnion([.titled, .closable, .miniaturizable, .resizable])
      self.collectionBehavior = [.fullScreenPrimary]
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
      if isSecure {
        self.sharingType = .none
      }
      let minW = CGFloat(max(320, reqMinW > 0 ? reqMinW : 640))
      let minH = CGFloat(max(240, reqMinH > 0 ? reqMinH : 460))
      self.minSize = NSSize(width: minW, height: minH)
      let targetW = CGFloat(max(Int(minW), reqW > 0 ? reqW : 1080))
      let targetH = CGFloat(max(Int(minH), reqH > 0 ? reqH : 720))
      if let visibleFrame = (NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main)?.visibleFrame {
        let clampedW = min(targetW, max(minW, visibleFrame.width * 0.85))
        let clampedH = min(targetH, max(minH, visibleFrame.height * 0.85))
        let ox = visibleFrame.minX + (visibleFrame.width - clampedW) / 2.0
        let oy = visibleFrame.minY + (visibleFrame.height - clampedH) / 2.0
        self.setFrame(NSRect(x: ox, y: oy, width: clampedW, height: clampedH), display: true)
      } else {
        self.setContentSize(NSSize(width: targetW, height: targetH))
      }
    } else {
      self.styleMask.formUnion([.titled, .closable, .miniaturizable, .resizable])
      self.collectionBehavior = [.fullScreenPrimary]
      self.title = secondaryTitle?.isEmpty == false ? secondaryTitle! : "IntoChat"
      let minW = CGFloat(max(320, reqMinW > 0 ? reqMinW : 680))
      let minH = CGFloat(max(240, reqMinH > 0 ? reqMinH : 500))
      self.minSize = NSSize(width: minW, height: minH)
      let targetW = CGFloat(max(Int(minW), reqW > 0 ? reqW : 1080))
      let targetH = CGFloat(max(Int(minH), reqH > 0 ? reqH : 720))
      if let visibleFrame = NSScreen.main?.visibleFrame {
        let clampedW = min(targetW, max(minW, visibleFrame.width * 0.85))
        let clampedH = min(targetH, max(minH, visibleFrame.height * 0.85))
        let ox = visibleFrame.minX + (visibleFrame.width - clampedW) / 2.0
        let oy = visibleFrame.minY + (visibleFrame.height - clampedH) / 2.0
        self.setFrame(NSRect(x: ox, y: oy, width: clampedW, height: clampedH), display: true)
      } else {
        self.setContentSize(NSSize(width: targetW, height: targetH))
      }
    }

    RegisterGeneratedPlugins(registry: flutterViewController)
    MacWebViewPlugin.register(with: flutterViewController.registrar(forPlugin: "MacWebViewPlugin"))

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

  func beginOrbDrag() {
    guard (NSEvent.pressedMouseButtons & 1) != 0 else {
      isOrbDragging = false
      lastMouseDownScreen = nil
      lastMouseDownOrigin = nil
      return
    }
    dragStartMouse = lastMouseDownScreen ?? NSEvent.mouseLocation
    dragStartOrigin = lastMouseDownOrigin ?? frame.origin
    isOrbDragging = true
    updateOrbDragPosition()
  }

  private func updateOrbDragPosition() {
    guard (NSEvent.pressedMouseButtons & 1) != 0 else {
      finishOrbDrag()
      return
    }
    let mouse = NSEvent.mouseLocation
    setFrameOrigin(NSPoint(
      x: dragStartOrigin.x + (mouse.x - dragStartMouse.x),
      y: dragStartOrigin.y + (mouse.y - dragStartMouse.y)
    ))
  }

  func finishOrbDrag() {
    guard isOrbDragging else { return }
    isOrbDragging = false
    clampOrbToVisibleScreenAndPersist()
  }

  func clampOrbToVisibleScreenAndPersist() {
    let current = self.frame
    let center = NSPoint(x: current.midX, y: current.midY)
    let targetScreen = NSScreen.screens.first { $0.frame.contains(center) }
      ?? self.screen
      ?? NSScreen.main
    var origin = current.origin
    if let visible = targetScreen?.visibleFrame {
      let margin: CGFloat = 8
      let minX = visible.minX + margin
      let maxX = max(minX, visible.maxX - current.width - margin)
      let minY = visible.minY + margin
      let maxY = max(minY, visible.maxY - current.height - margin)
      origin = NSPoint(
        x: min(max(origin.x, minX), maxX),
        y: min(max(origin.y, minY), maxY)
      )
      if origin != current.origin {
        self.setFrameOrigin(origin)
      }
    }
    UserDefaults.standard.set(Double(origin.x), forKey: "intochat.orb.x")
    UserDefaults.standard.set(Double(origin.y), forKey: "intochat.orb.y")
  }

  func windowDidResignKey(_ notification: Notification) {
    if isConsoleWindow {
      self.orderOut(nil)
    }
    if isOrbWindow && isOrbDragging && (NSEvent.pressedMouseButtons & 1) == 0 {
      finishOrbDrag()
    }
  }

  func windowDidResize(_ notification: Notification) {
    contentView?.needsLayout = true
  }

  func windowDidEnterFullScreen(_ notification: Notification) {
    contentView?.needsLayout = true
    contentView?.layoutSubtreeIfNeeded()
  }

  func windowDidExitFullScreen(_ notification: Notification) {
    contentView?.needsLayout = true
    contentView?.layoutSubtreeIfNeeded()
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
