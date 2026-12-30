import Cocoa
import FlutterMacOS

@main
class AppDelegate: FlutterAppDelegate {
  private static let deepLinkChannelName = "intochat.os/deep_links"
  private static let hostShellChannelName = "intochat.os/host_shell"
  private static let companionStateNotification = Notification.Name("io.intochat.os.companionState")
  private static let orbTransitionNotification = Notification.Name("io.intochat.os.orbTransition")
  private static let consoleSummonNotification = Notification.Name("io.intochat.os.summonConsole")
  private static let hostCommandNotification = Notification.Name("io.intochat.os.hostCommand")

  private var menuBarController: MenuBarController?
  private var deepLinkChannel: FlutterMethodChannel?
  private var hostShellChannel: FlutterMethodChannel?
  private var pendingDeepLinks: [String] = []
  private var spawnedWindows: [String: Process] = [:]
  private var orbProcess: Process?
  private var consoleProcess: Process?
  private var orbAnimTimer: DispatchSourceTimer?
  private var isTerminating = false

  private var isConsoleWindow: Bool {
    CommandLine.arguments.contains("--into-window-kind=console")
  }

  private var isSecondaryOrOrb: Bool {
    let args = CommandLine.arguments
    return args.contains("--into-window-kind=orb") ||
      args.contains("--into-window-kind=console") ||
      args.contains { $0.hasPrefix("--into-window-app=") }
  }

  override func applicationWillFinishLaunching(_ notification: Notification) {
    KernelSupervisor.shared.bootstrapConcurrently()
    super.applicationWillFinishLaunching(notification)
  }

  override func applicationDidFinishLaunching(_ notification: Notification) {
    super.applicationDidFinishLaunching(notification)

    if let window = mainFlutterWindow,
       let controller = window.contentViewController as? FlutterViewController {
      let deepChannel = FlutterMethodChannel(
        name: Self.deepLinkChannelName,
        binaryMessenger: controller.engine.binaryMessenger
      )
      self.deepLinkChannel = deepChannel
      flushPendingDeepLinks()

      let shellChannel = FlutterMethodChannel(
        name: Self.hostShellChannelName,
        binaryMessenger: controller.engine.binaryMessenger
      )
      shellChannel.setMethodCallHandler { [weak self] call, result in
        self?.handleHostShellCall(call, result: result)
      }
      self.hostShellChannel = shellChannel
    }

    if !isSecondaryOrOrb {
      let menuController = MenuBarController(
        onOpenDeepLink: { [weak self] urlString in
          self?.forwardDeepLink(urlString)
        },
        onHostCommand: { [weak self] command in
          self?.sendHostCommand(command)
        },
        onSummonConsole: { [weak self] in
          _ = self?.summonConsoleWindow()
        },
        onToggleCompanionOrb: { [weak self] in
          guard let self = self else { return false }
          let nextVisible = !(self.orbProcess?.isRunning ?? false)
          _ = self.setCompanionOrbVisible(nextVisible)
          return nextVisible
        },
        onExplicitQuit: { [weak self] in
          self?.terminateChildProcesses()
          NSApp.terminate(nil)
        }
      )
      menuController.install()
      self.menuBarController = menuController
      DistributedNotificationCenter.default().addObserver(
        self,
        selector: #selector(handleHostCommandNotification(_:)),
        name: Self.hostCommandNotification,
        object: nil
      )
    }

    if CommandLine.arguments.contains("--into-window-kind=orb") {
      DistributedNotificationCenter.default().addObserver(
        self,
        selector: #selector(handleCompanionStateNotification(_:)),
        name: Self.companionStateNotification,
        object: nil
      )
      DistributedNotificationCenter.default().addObserver(
        self,
        selector: #selector(handleOrbTransitionNotification(_:)),
        name: Self.orbTransitionNotification,
        object: nil
      )
      if CommandLine.arguments.contains("--background") {
        mainFlutterWindow?.orderOut(nil)
      }
    }

    if isConsoleWindow {
      DistributedNotificationCenter.default().addObserver(
        self,
        selector: #selector(handleConsoleSummonNotification(_:)),
        name: Self.consoleSummonNotification,
        object: nil
      )
    }

    if !CommandLine.arguments.contains("--into-window-kind=orb") && !isConsoleWindow {
      let appArgPrefix = "--into-window-app="
      let key = CommandLine.arguments
        .first(where: { $0.hasPrefix(appArgPrefix) })
        .map { String($0.dropFirst(appArgPrefix.count)) }
        .flatMap { $0.isEmpty ? nil : $0 } ?? "main"
      mainFlutterWindow?.setFrameAutosaveName("IntoChatWindow.\(key)")
    }

    if CommandLine.arguments.contains("--background") && !isSecondaryOrOrb {
      mainFlutterWindow?.orderOut(nil)
    }
  }

  override func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
    return isSecondaryOrOrb
  }

  override func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
    if !flag {
      menuBarController?.showAndActivateMainWindow()
    }
    return true
  }

  override func application(_ application: NSApplication, open urls: [URL]) {
    menuBarController?.showAndActivateMainWindow()
    for url in urls where url.scheme?.caseInsensitiveCompare("intochat") == .orderedSame {
      forwardDeepLink(url.absoluteString)
    }
    super.application(application, open: urls)
  }

  override func applicationWillTerminate(_ notification: Notification) {
    guard !isTerminating else { return }
    isTerminating = true
    menuBarController?.unregisterGlobalHotkey()
    DistributedNotificationCenter.default().removeObserver(self)
    terminateChildProcesses()
    if !isSecondaryOrOrb {
      KernelSupervisor.shared.requestGracefulShutdownAndWait()
    }
    super.applicationWillTerminate(notification)
  }

  override func applicationSupportsSecureRestorableState(_ app: NSApplication) -> Bool {
    return true
  }

  // MARK: - intochat.os/host_shell MethodChannel

  private func handleHostShellCall(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
    let args = call.arguments as? [String: Any]

    switch call.method {
    case "openNativeWindow":
      guard let appId = args?["appId"] as? String, !appId.isEmpty else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required appId.", details: nil))
        return
      }
      let title = (args?["title"] as? String) ?? "IntoChat"
      let uri = args?["uri"] as? String
      let secure = (args?["secure"] as? Bool) ?? false
      let width = (args?["width"] as? NSNumber)?.intValue ?? 0
      let height = (args?["height"] as? NSNumber)?.intValue ?? 0
      let minWidth = (args?["minWidth"] as? NSNumber)?.intValue ?? 0
      let minHeight = (args?["minHeight"] as? NSNumber)?.intValue ?? 0
      let placement = args?["placement"] as? String
      result(openOrFocusNativeWindow(
        appId: appId, title: title, uri: uri, secure: secure,
        width: width, height: height, minWidth: minWidth, minHeight: minHeight, placement: placement
      ))

    case "focusNativeWindow":
      guard let appId = args?["appId"] as? String, !appId.isEmpty else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required appId.", details: nil))
        return
      }
      if let existing = spawnedWindows[appId] {
        if existing.isRunning {
          let focused = NSRunningApplication(processIdentifier: existing.processIdentifier)?
            .activate(options: .activateIgnoringOtherApps) ?? false
          result(focused)
        } else {
          spawnedWindows.removeValue(forKey: appId)
          result(false)
        }
      } else {
        result(false)
      }

    case "closeNativeWindow":
      guard let appId = args?["appId"] as? String, !appId.isEmpty else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required appId.", details: nil))
        return
      }
      if let existing = spawnedWindows.removeValue(forKey: appId) {
        if existing.isRunning {
          existing.terminate()
        }
        result(true)
      } else {
        result(false)
      }

    case "openExternalUrl":
      guard let rawUrl = args?["url"] as? String else {
        result(false)
        return
      }
      let trimmed = rawUrl.trimmingCharacters(in: .whitespacesAndNewlines)
      guard let url = URL(string: trimmed),
            url.scheme?.lowercased() == "https",
            let host = url.host, !host.isEmpty else {
        result(false)
        return
      }
      result(NSWorkspace.shared.open(url))

    case "focusMainWindow":
      if isSecondaryOrOrb {
        DistributedNotificationCenter.default().postNotificationName(
          Self.hostCommandNotification,
          object: "focusMainWindow",
          userInfo: nil,
          deliverImmediately: true
        )
      } else {
        menuBarController?.showAndActivateMainWindow()
      }
      result(true)

    case "openChat", "startVoiceRecord", "openSettings":
      if isSecondaryOrOrb {
        DistributedNotificationCenter.default().postNotificationName(
          Self.hostCommandNotification,
          object: call.method,
          userInfo: nil,
          deliverImmediately: true
        )
      } else {
        if call.method == "openChat" || call.method == "openSettings" {
          menuBarController?.showAndActivateMainWindow()
        }
        sendHostCommand(call.method)
      }
      result(true)

    case "sendHostCommand":
      guard let command = args?["command"] as? String, !command.isEmpty else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required command.", details: nil))
        return
      }
      if isSecondaryOrOrb {
        DistributedNotificationCenter.default().postNotificationName(
          Self.hostCommandNotification,
          object: command,
          userInfo: nil,
          deliverImmediately: true
        )
      } else {
        if command == "openChat" || command == "openSettings" {
          menuBarController?.showAndActivateMainWindow()
        }
        sendHostCommand(command)
      }
      result(true)

    case "prewarmCompanionOrb":
      let mascot = (args?["mascot"] as? String) ?? "ino"
      result(prewarmCompanionOrb(mascot: mascot))

    case "transitionCompanionOrb":
      let dockedExternal = (args?["dockedExternal"] as? Bool) ?? true
      let mascot = (args?["mascot"] as? String) ?? "ino"
      let reducedMotion = (args?["reducedMotion"] as? Bool) ?? false
      let statusLabel = (args?["statusLabel"] as? String) ?? ""
      let anchorX = (args?["anchorLogicalX"] as? NSNumber)?.doubleValue
      let anchorY = (args?["anchorLogicalY"] as? NSNumber)?.doubleValue
      result(transitionCompanionOrb(
        dockedExternal: dockedExternal,
        mascot: mascot,
        anchorX: anchorX,
        anchorY: anchorY,
        reducedMotion: reducedMotion,
        statusLabel: statusLabel
      ))

    case "setCompanionOrbVisible":
      guard let visible = args?["visible"] as? Bool else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required visible bool.", details: nil))
        return
      }
      let ok = setCompanionOrbVisible(visible)
      menuBarController?.setCompanionOrbChecked(visible && ok)
      result(ok)

    case "updatePresenceState":
      let state = (args?["state"] as? String) ?? "Ready"
      let recording = (args?["recording"] as? Bool) ?? false
      menuBarController?.updatePresenceState(state: state, recording: recording)
      result(true)

    case "setWindowTitle":
      guard let title = args?["title"] as? String else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required title.", details: nil))
        return
      }
      mainFlutterWindow?.title = title
      result(true)

    case "startOrbDrag":
      if let event = NSApp.currentEvent {
        mainFlutterWindow?.performDrag(with: event)
      }
      if let mainWin = mainFlutterWindow as? MainFlutterWindow {
        mainWin.snapOrbToEdge()
      }
      result(true)

    case "snapOrbToEdge":
      if let mainWin = mainFlutterWindow as? MainFlutterWindow {
        mainWin.snapOrbToEdge()
      }
      result(true)

    case "setGlobalHotkey":
      guard let combo = (args?["hotkey"] as? String) ?? (args?["combo"] as? String) else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing hotkey.", details: nil))
        return
      }
      result(menuBarController?.setGlobalHotkey(combo: combo) ?? false)

    case "pushCompanionState":
      let persona = (args?["persona"] as? String) ?? "Ino"
      let state = (args?["state"] as? String) ?? "idle"
      let tool = (args?["activeToolLabel"] as? String) ?? ""
      DistributedNotificationCenter.default().postNotificationName(
        Self.companionStateNotification,
        object: "\(persona)|\(state)|\(tool)",
        userInfo: nil,
        deliverImmediately: true
      )
      result(true)

    case "setMascot":
      let mascot = (args?["mascot"] as? String) ?? "Ino"
      menuBarController?.setActiveMascot(mascot)
      DistributedNotificationCenter.default().postNotificationName(
        Self.companionStateNotification,
        object: "\(mascot)|idle|",
        userInfo: nil,
        deliverImmediately: true
      )
      result(true)

    case "setUpdateReady":
      let ready = (args?["ready"] as? Bool) ?? false
      menuBarController?.setUpdateReady(ready)
      result(true)

    case "hideConsoleWindow":
      if isConsoleWindow {
        mainFlutterWindow?.orderOut(nil)
      }
      result(true)

    case "setStartAtLogin":
      guard let enabled = args?["enabled"] as? Bool else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required enabled bool.", details: nil))
        return
      }
      result(menuBarController?.setStartAtLogin(enabled) ?? false)

    case "getStartAtLogin":
      result(menuBarController?.isStartAtLoginEnabled() ?? false)

    default:
      result(FlutterMethodNotImplemented)
    }
  }

  @objc private func handleCompanionStateNotification(_ notification: Notification) {
    guard let raw = notification.object as? String else { return }
    let parts = raw.split(separator: "|", omittingEmptySubsequences: false).map(String.init)
    let payload: [String: Any] = [
      "persona": parts.count > 0 ? parts[0] : "Ino",
      "state": parts.count > 1 ? parts[1] : "idle",
      "activeToolLabel": parts.count > 2 ? parts[2] : ""
    ]
    hostShellChannel?.invokeMethod("onCompanionState", arguments: payload)
  }

  @objc private func handleConsoleSummonNotification(_ notification: Notification) {
    guard isConsoleWindow, let window = mainFlutterWindow else { return }
    if window.isVisible {
      window.orderOut(nil)
    } else {
      if let mainWin = window as? MainFlutterWindow {
        mainWin.centerOnCursorScreen()
      }
      NSApp.activate(ignoringOtherApps: true)
      window.makeKeyAndOrderFront(nil)
      sendHostCommand("openConsole")
    }
  }

  private func summonConsoleWindow() -> Bool {
    if let existing = consoleProcess, existing.isRunning {
      DistributedNotificationCenter.default().postNotificationName(
        Self.consoleSummonNotification,
        object: nil,
        userInfo: nil,
        deliverImmediately: true
      )
      return true
    }
    guard let executablePath = Bundle.main.executablePath else { return false }
    let proc = Process()
    proc.executableURL = URL(fileURLWithPath: executablePath)
    proc.arguments = ["--into-window-kind=console"]
    proc.environment = ProcessInfo.processInfo.environment
    do {
      try proc.run()
      self.consoleProcess = proc
      return true
    } catch {
      NSLog("[IntoChatOS] Failed to spawn floating console: %@", String(describing: error))
      return false
    }
  }

  private func sendHostCommand(_ command: String) {
    hostShellChannel?.invokeMethod("onHostCommand", arguments: ["command": command])
  }

  private func openOrFocusNativeWindow(
    appId: String, title: String, uri: String?, secure: Bool = false,
    width: Int = 0, height: Int = 0, minWidth: Int = 0, minHeight: Int = 0, placement: String? = nil
  ) -> Bool {
    if let existing = spawnedWindows[appId] {
      if existing.isRunning {
        if let app = NSRunningApplication(processIdentifier: existing.processIdentifier) {
          app.activate(options: .activateIgnoringOtherApps)
          return true
        }
      } else {
        spawnedWindows.removeValue(forKey: appId)
      }
    }

    guard let executablePath = Bundle.main.executablePath else { return false }
    let proc = Process()
    proc.executableURL = URL(fileURLWithPath: executablePath)
    var arguments = [
      "--into-window-app=\(appId)",
      "--into-window-title=\(title)"
    ]
    if secure {
      arguments.append("--into-window-kind=secure")
    }
    if width > 0 { arguments.append("--into-window-w=\(width)") }
    if height > 0 { arguments.append("--into-window-h=\(height)") }
    if minWidth > 0 { arguments.append("--into-window-min-w=\(minWidth)") }
    if minHeight > 0 { arguments.append("--into-window-min-h=\(minHeight)") }
    if let placement = placement, !placement.isEmpty {
      arguments.append("--into-window-place=\(placement)")
    }
    if let uri = uri, !uri.isEmpty {
      arguments.append("--into-window-uri=\(uri)")
    }
    proc.arguments = arguments
    proc.environment = ProcessInfo.processInfo.environment

    do {
      try proc.run()
      spawnedWindows[appId] = proc
      return true
    } catch {
      NSLog("[IntoChatOS] Failed to spawn native window %@: %@", appId, String(describing: error))
      return false
    }
  }

  @objc private func handleOrbTransitionNotification(_ notification: Notification) {
    guard CommandLine.arguments.contains("--into-window-kind=orb"),
          let raw = notification.object as? String,
          let data = raw.data(using: .utf8),
          let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
          let window = mainFlutterWindow else { return }

    let mode = (dict["mode"] as? String) ?? "showDirect"
    let mascot = (dict["mascot"] as? String) ?? "ino"
    let statusLabel = (dict["statusLabel"] as? String) ?? ""
    let durationSec = ((dict["durationMs"] as? NSNumber)?.doubleValue ?? 320.0) / 1000.0
    let startX = (dict["startX"] as? NSNumber)?.doubleValue ?? Double(window.frame.origin.x)
    let startY = (dict["startY"] as? NSNumber)?.doubleValue ?? Double(window.frame.origin.y)
    let endX = (dict["endX"] as? NSNumber)?.doubleValue ?? startX
    let endY = (dict["endY"] as? NSNumber)?.doubleValue ?? startY

    DispatchQueue.main.async { [weak self] in
      guard let self = self else { return }
      self.orbAnimTimer?.cancel()
      self.orbAnimTimer = nil
      if mode == "hideDirect" {
        window.orderOut(nil)
        return
      }
      if mode == "showDirect" {
        self.hostShellChannel?.invokeMethod("onCompanionState", arguments: [
          "persona": mascot, "state": "idle", "activeToolLabel": statusLabel
        ])
        window.orderFrontRegardless()
        return
      }
      if mode == "flyBack" && !window.isVisible {
        DistributedNotificationCenter.default().postNotificationName(
          Self.hostCommandNotification,
          object: "companionOrbDocked",
          userInfo: nil,
          deliverImmediately: true
        )
        return
      }

      let runParabolicFlight = { (fromPt: NSPoint, toPt: NSPoint, onComplete: @escaping () -> Void) in
        if durationSec <= 0 {
          window.setFrameOrigin(toPt)
          onComplete()
          return
        }
        let startTime = CACurrentMediaTime()
        let timer = DispatchSource.makeTimerSource(queue: .main)
        timer.schedule(deadline: .now(), repeating: .milliseconds(10))
        timer.setEventHandler { [weak self] in
          let t = min(max((CACurrentMediaTime() - startTime) / durationSec, 0.0), 1.0)
          let inv = 1.0 - t
          let eased = 1.0 - (inv * inv * inv * inv * inv)
          let arcY = sin(Double.pi * t) * 16.0
          let curX = Double(fromPt.x) + (Double(toPt.x) - Double(fromPt.x)) * eased
          let curY = Double(fromPt.y) + (Double(toPt.y) - Double(fromPt.y)) * eased + arcY
          window.setFrameOrigin(NSPoint(x: curX, y: curY))
          if t >= 1.0 {
            self?.orbAnimTimer?.cancel()
            self?.orbAnimTimer = nil
            onComplete()
          }
        }
        self.orbAnimTimer = timer
        timer.resume()
      }

      if mode == "stepOut" {
        self.hostShellChannel?.invokeMethod("onCompanionState", arguments: [
          "persona": mascot, "state": "takeoff", "activeToolLabel": statusLabel
        ])
        let fromPt = NSPoint(x: startX, y: startY)
        let toPt = NSPoint(x: endX, y: endY)
        window.setFrameOrigin(fromPt)
        window.orderFrontRegardless()
        runParabolicFlight(fromPt, toPt) { [weak self] in
          self?.hostShellChannel?.invokeMethod("onCompanionState", arguments: [
            "persona": mascot, "state": "happy", "activeToolLabel": statusLabel
          ])
          DispatchQueue.main.asyncAfter(deadline: .now() + 0.65) { [weak self] in
            self?.hostShellChannel?.invokeMethod("onCompanionState", arguments: [
              "persona": mascot, "state": "idle", "activeToolLabel": ""
            ])
          }
        }
      } else if mode == "flyBack" {
        self.hostShellChannel?.invokeMethod("onCompanionState", arguments: [
          "persona": mascot, "state": "land", "activeToolLabel": ""
        ])
        let fromPt = window.frame.origin
        let toPt = NSPoint(x: endX, y: endY)
        runParabolicFlight(fromPt, toPt) {
          window.orderOut(nil)
          DistributedNotificationCenter.default().postNotificationName(
            Self.hostCommandNotification,
            object: "companionOrbDocked",
            userInfo: nil,
            deliverImmediately: true
          )
        }
      }
    }
  }

  private func prewarmCompanionOrb(mascot: String) -> Bool {
    if let existing = orbProcess, existing.isRunning {
      return true
    }
    guard let executablePath = Bundle.main.executablePath else { return false }
    let proc = Process()
    proc.executableURL = URL(fileURLWithPath: executablePath)
    proc.arguments = ["--into-window-kind=orb", "--background"]
    proc.environment = ProcessInfo.processInfo.environment
    do {
      try proc.run()
      self.orbProcess = proc
      return true
    } catch {
      NSLog("[IntoChatOS] Failed to prewarm companion orb: %@", String(describing: error))
      return false
    }
  }

  private func transitionCompanionOrb(
    dockedExternal: Bool,
    mascot: String,
    anchorX: Double?,
    anchorY: Double?,
    reducedMotion: Bool,
    statusLabel: String
  ) -> Bool {
    if dockedExternal {
      _ = prewarmCompanionOrb(mascot: mascot)
    }
    guard let mainWin = mainFlutterWindow else {
      return setCompanionOrbVisible(dockedExternal)
    }
    let orbW: CGFloat = 148
    let orbH: CGFloat = 164
    let gap: CGFloat = 16
    let margin: CGFloat = 12
    let contentH = mainWin.contentView?.bounds.height ?? mainWin.frame.height
    let localPt = NSPoint(
      x: CGFloat(anchorX ?? Double(mainWin.frame.width / 2)),
      y: contentH - CGFloat(anchorY ?? 160.0)
    )
    let screenPt = mainWin.convertPoint(toScreen: localPt)
    let startX = screenPt.x - orbW / 2
    let startY = screenPt.y - 97.0
    let visible = (mainWin.screen ?? NSScreen.main)?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)

    var dockX = mainWin.frame.maxX + gap
    var dockY = min(max(startY, visible.minY + margin), visible.maxY - orbH - margin)
    if dockX + orbW > visible.maxX - margin {
      let leftX = mainWin.frame.minX - orbW - gap
      if leftX >= visible.minX + margin {
        dockX = leftX
      } else {
        dockX = visible.maxX - orbW - 24
        dockY = visible.minY + 24
      }
    }

    let payload: [String: Any] = [
      "mode": dockedExternal ? "stepOut" : "flyBack",
      "mascot": mascot,
      "statusLabel": statusLabel,
      "durationMs": reducedMotion ? 0 : (dockedExternal ? 480 : 420),
      "startX": Double(startX),
      "startY": Double(startY),
      "endX": Double(dockedExternal ? dockX : startX),
      "endY": Double(dockedExternal ? dockY : startY)
    ]
    if let data = try? JSONSerialization.data(withJSONObject: payload),
       let jsonStr = String(data: data, encoding: .utf8) {
      DistributedNotificationCenter.default().postNotificationName(
        Self.orbTransitionNotification,
        object: jsonStr,
        userInfo: nil,
        deliverImmediately: true
      )
    }
    menuBarController?.setCompanionOrbChecked(dockedExternal)
    return true
  }

  private func setCompanionOrbVisible(_ visible: Bool) -> Bool {
    if visible {
      _ = prewarmCompanionOrb(mascot: "ino")
      if let data = try? JSONSerialization.data(withJSONObject: ["mode": "showDirect", "mascot": "ino"]),
         let jsonStr = String(data: data, encoding: .utf8) {
        DistributedNotificationCenter.default().postNotificationName(
          Self.orbTransitionNotification,
          object: jsonStr,
          userInfo: nil,
          deliverImmediately: true
        )
      }
      return true
    }

    if let data = try? JSONSerialization.data(withJSONObject: ["mode": "hideDirect"]),
       let jsonStr = String(data: data, encoding: .utf8) {
      DistributedNotificationCenter.default().postNotificationName(
        Self.orbTransitionNotification,
        object: jsonStr,
        userInfo: nil,
        deliverImmediately: true
      )
    }
    return true
  }

  private func terminateChildProcesses() {
    if let orb = orbProcess, orb.isRunning {
      orb.terminate()
    }
    orbProcess = nil

    if let console = consoleProcess, console.isRunning {
      console.terminate()
    }
    consoleProcess = nil

    for (_, proc) in spawnedWindows where proc.isRunning {
      proc.terminate()
    }
    spawnedWindows.removeAll()
  }

  // MARK: - Deep Links

  private func forwardDeepLink(_ rawUrl: String) {
    if let channel = deepLinkChannel {
      channel.invokeMethod("onDeepLink", arguments: rawUrl)
    } else {
      pendingDeepLinks.append(rawUrl)
    }

    // Forward custom intochat:// scheme activation to the local Kernel when reachable.
    let token = KernelSupervisor.shared.presenceToken
    guard !token.isEmpty else { return }
    var components = URLComponents(
      url: KernelSupervisor.shared.kernelBaseURL.appendingPathComponent("api/workspace/deep-link"),
      resolvingAgainstBaseURL: false
    )
    components?.queryItems = [URLQueryItem(name: "uri", value: rawUrl)]
    guard let endpoint = components?.url else { return }

    var request = URLRequest(url: endpoint)
    request.httpMethod = "POST"
    request.timeoutInterval = 2.0
    request.setValue(token, forHTTPHeaderField: "X-IntoChat-Presence")
    URLSession.shared.dataTask(with: request) { _, _, _ in }.resume()
  }

  @objc private func handleHostCommandNotification(_ notification: Notification) {
    guard let command = notification.object as? String, !command.isEmpty else { return }
    DispatchQueue.main.async { [weak self] in
      guard let self = self else { return }
      if command == "focusMainWindow" {
        self.menuBarController?.showAndActivateMainWindow()
      } else {
        if command == "openChat" || command == "openSettings" {
          self.menuBarController?.showAndActivateMainWindow()
        }
        self.sendHostCommand(command)
      }
    }
  }

  private func flushPendingDeepLinks() {
    guard let channel = deepLinkChannel, !pendingDeepLinks.isEmpty else { return }
    let queued = pendingDeepLinks
    pendingDeepLinks.removeAll()
    for link in queued {
      channel.invokeMethod("onDeepLink", arguments: link)
    }
  }
}
