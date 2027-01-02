import AVFoundation
import Cocoa
import CoreAudio
import FlutterMacOS
import UniformTypeIdentifiers

@main
class AppDelegate: FlutterAppDelegate {
  private static let deepLinkChannelName = "intochat.os/deep_links"
  private static let hostShellChannelName = "intochat.os/host_shell"
  private static let orbStateNotification = Notification.Name("io.intochat.os.companionState")
  private static let hostCommandNotification = Notification.Name("io.intochat.os.hostCommand")

  private var menuBarController: MenuBarController?
  private var deepLinkChannel: FlutterMethodChannel?
  private var hostShellChannel: FlutterMethodChannel?
  private var pendingDeepLinks: [String] = []
  private var spawnedWindows: [String: NSWindow] = [:]
  private var spawnedWindowControllers: [String: ChildWindowSession] = [:]
  private var orbPanel: FloatingPanel?
  private var orbEngine: FlutterEngine?
  private var orbChannel: FlutterMethodChannel?
  private var consolePanel: FloatingPanel?
  private var consoleEngine: FlutterEngine?
  private var consoleChannel: FlutterMethodChannel?
  private var currentMascot: String = "ino"
  private var orbAnimTimer: DispatchSourceTimer?
  private var isTerminating = false
  private var micEngine: AVAudioEngine?
  private let micSamplesLock = NSLock()
  private var micSamples: [Int16] = []
  private var micSampleRate: Double = 16000

  private final class ChildWindowSession: NSObject, NSWindowDelegate {
    let appId: String
    let engine: FlutterEngine
    let channel: FlutterMethodChannel
    private let onClosed: (String) -> Void

    init(
      appId: String,
      engine: FlutterEngine,
      channel: FlutterMethodChannel,
      onClosed: @escaping (String) -> Void
    ) {
      self.appId = appId
      self.engine = engine
      self.channel = channel
      self.onClosed = onClosed
      super.init()
    }

    func windowDidResize(_ notification: Notification) {
      (notification.object as? NSWindow)?.contentView?.needsLayout = true
    }

    func windowDidEnterFullScreen(_ notification: Notification) {
      if let win = notification.object as? NSWindow {
        win.contentView?.needsLayout = true
        win.contentView?.layoutSubtreeIfNeeded()
      }
    }

    func windowDidExitFullScreen(_ notification: Notification) {
      if let win = notification.object as? NSWindow {
        win.contentView?.needsLayout = true
        win.contentView?.layoutSubtreeIfNeeded()
      }
    }

    func windowWillClose(_ notification: Notification) {
      if let window = notification.object as? NSWindow {
        window.contentViewController = nil
      }
      channel.setMethodCallHandler(nil)
      engine.shutDownEngine()
      onClosed(appId)
    }
  }

  private final class FloatingPanel: NSPanel, NSWindowDelegate {
    var isConsolePanel = false
    var isOrbPanel = false
    private var isOrbDragging = false
    private var dragStartMouse = NSPoint.zero
    private var dragStartOrigin = NSPoint.zero
    private var lastMouseDownScreen: NSPoint?
    private var lastMouseDownOrigin: NSPoint?

    override var canBecomeKey: Bool {
      return true
    }

    override func sendEvent(_ event: NSEvent) {
      if isOrbPanel {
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

    func centerOnCursorScreen() {
      let mouse = NSEvent.mouseLocation
      let targetScreen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
      let consoleSize = NSSize(width: 680, height: 440)
      guard let visibleFrame = targetScreen?.visibleFrame else {
        setContentSize(consoleSize)
        return
      }
      let originX = visibleFrame.minX + (visibleFrame.width - consoleSize.width) / 2.0
      let rawY = visibleFrame.maxY - consoleSize.height - (visibleFrame.height * 0.18)
      let clampedY = min(
        max(rawY, visibleFrame.minY + 8),
        max(visibleFrame.minY + 8, visibleFrame.maxY - consoleSize.height - 8)
      )
      setFrame(NSRect(origin: NSPoint(x: originX, y: clampedY), size: consoleSize), display: true)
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
      let current = frame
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
          setFrameOrigin(origin)
        }
      }
      UserDefaults.standard.set(Double(origin.x), forKey: "intochat.orb.x")
      UserDefaults.standard.set(Double(origin.y), forKey: "intochat.orb.y")
    }

    func windowDidResignKey(_ notification: Notification) {
      if isConsolePanel {
        orderOut(nil)
      }
      if isOrbPanel && isOrbDragging && (NSEvent.pressedMouseButtons & 1) == 0 {
        finishOrbDrag()
      }
    }
  }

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
    // Note: FlutterAppDelegate does not implement applicationDidFinishLaunching(_:) in Objective-C;
    // calling super would throw NSInvalidArgumentException and abort startup setup.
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
        self?.handleHostShellCall(call, result: result, sourceWindow: window)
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
          let nextVisible = !(self.orbPanel?.isVisible ?? false)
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

    if CommandLine.arguments.contains("--into-window-kind=orb"),
       CommandLine.arguments.contains("--background") {
      mainFlutterWindow?.orderOut(nil)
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
    // FlutterAppDelegate does not implement applicationWillTerminate(_:) in Objective-C.
    guard !isTerminating else { return }
    isTerminating = true
    menuBarController?.unregisterGlobalHotkey()
    DistributedNotificationCenter.default().removeObserver(self)
    terminateChildProcesses()
    if !isSecondaryOrOrb {
      KernelSupervisor.shared.requestGracefulShutdownAndWait()
    }
  }

  override func applicationSupportsSecureRestorableState(_ app: NSApplication) -> Bool {
    return true
  }

  // MARK: - intochat.os/host_shell MethodChannel

  @objc func openSettingsFromMenu(_ sender: Any?) {
    menuBarController?.showAndActivateMainWindow()
    sendHostCommand("openSettings")
  }

  @objc func openCommandCenterFromMenu(_ sender: Any?) {
    menuBarController?.showAndActivateMainWindow()
    sendHostCommand("openConsole")
  }

  private func handleHostShellCall(
    _ call: FlutterMethodCall,
    result: @escaping FlutterResult,
    sourceWindow: NSWindow? = nil
  ) {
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
      if let window = spawnedWindows[appId] {
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        result(true)
      } else {
        result(false)
      }

    case "closeNativeWindow":
      guard let appId = args?["appId"] as? String, !appId.isEmpty else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing required appId.", details: nil))
        return
      }
      if let window = spawnedWindows[appId] {
        window.close()
        result(true)
      } else {
        result(false)
      }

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
      (sourceWindow ?? mainFlutterWindow)?.title = title
      result(true)

    case "setWindowDirty":
      let dirty = (args?["dirty"] as? Bool) ?? false
      (sourceWindow ?? mainFlutterWindow)?.isDocumentEdited = dirty
      result(true)

    case "setWindowSecure":
      let enabled = (args?["enabled"] as? Bool) ?? false
      (sourceWindow ?? mainFlutterWindow)?.sharingType = enabled ? .none : .readOnly
      result(true)

    case "startOrbDrag":
      orbAnimTimer?.cancel()
      orbAnimTimer = nil
      let targetWin = sourceWindow ?? orbPanel ?? mainFlutterWindow
      if let panel = targetWin as? FloatingPanel {
        panel.beginOrbDrag()
      } else if let mainWin = targetWin as? MainFlutterWindow {
        mainWin.beginOrbDrag()
      }
      result(true)

    case "snapOrbToEdge":
      // Free-floating placement (parity with Windows): do not magnetically yank the mascot to an edge.
      result(true)

    case "setGlobalHotkey":
      guard let combo = (args?["hotkey"] as? String) ?? (args?["combo"] as? String) else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing hotkey.", details: nil))
        return
      }
      result(menuBarController?.setGlobalHotkey(combo: combo) ?? false)

    case "pushCompanionState":
      let persona = (args?["persona"] as? String) ?? currentMascot
      let state = (args?["state"] as? String) ?? "idle"
      let tool = (args?["activeToolLabel"] as? String) ?? ""
      currentMascot = persona
      pushOrbState(persona: persona, state: state, tool: tool)
      result(true)

    case "setMascot":
      let mascot = (args?["mascot"] as? String) ?? "Ino"
      currentMascot = mascot
      menuBarController?.setActiveMascot(mascot)
      pushOrbState(persona: mascot, state: "idle", tool: "")
      result(true)

    case "setUpdateReady":
      let ready = (args?["ready"] as? Bool) ?? false
      menuBarController?.setUpdateReady(ready)
      result(true)

    case "hideConsoleWindow":
      if let target = sourceWindow ?? consolePanel, target === consolePanel || isConsoleWindow {
        target.orderOut(nil)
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

    case "getHotkeyLabel":
      result(menuBarController?.currentHotkeyLabel ?? "⌥Space")

    case "openExternalUrl":
      guard let raw = args?["url"] as? String,
            let url = URL(string: raw.trimmingCharacters(in: .whitespacesAndNewlines)) else {
        result(false)
        return
      }
      result(NSWorkspace.shared.open(url))

    case "pickFiles":
      presentOpenFilePanel(
        filterSpec: args?["filterSpec"] as? String,
        allowMultiple: (args?["allowMultiple"] as? Bool) ?? true,
        hostWindow: sourceWindow ?? mainFlutterWindow,
        completion: result
      )

    case "pickSaveFile":
      presentSaveFilePanel(
        suggestedName: args?["suggestedName"] as? String,
        defaultExt: args?["defaultExt"] as? String,
        filterSpec: args?["filterSpec"] as? String,
        hostWindow: sourceWindow ?? mainFlutterWindow,
        completion: result
      )

    case "startMicCapture":
      result(startMicCaptureSession())

    case "stopMicCapture":
      result(stopMicCaptureAndEncodeWav())

    case "listMediaDevices":
      result(Self.listMediaDevices())

    default:
      result(FlutterMethodNotImplemented)
    }
  }

  private static func listMediaDevices() -> [String: [String]] {
    var mics: [String] = []
    var speakers: [String] = []

    var address = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDevices,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: kAudioObjectPropertyElementMain
    )
    var dataSize: UInt32 = 0
    if AudioObjectGetPropertyDataSize(
      AudioObjectID(kAudioObjectSystemObject),
      &address,
      0,
      nil,
      &dataSize
    ) == noErr && dataSize > 0 {
      let count = Int(dataSize) / MemoryLayout<AudioDeviceID>.size
      var deviceIds = [AudioDeviceID](repeating: 0, count: count)
      if AudioObjectGetPropertyData(
        AudioObjectID(kAudioObjectSystemObject),
        &address,
        0,
        nil,
        &dataSize,
        &deviceIds
      ) == noErr {
        for deviceId in deviceIds {
          guard let name = coreAudioDeviceName(deviceId), !name.isEmpty else { continue }
          if coreAudioHasChannels(deviceId, scope: kAudioDevicePropertyScopeInput),
             !mics.contains(name) {
            mics.append(name)
          }
          if coreAudioHasChannels(deviceId, scope: kAudioDevicePropertyScopeOutput),
             !speakers.contains(name) {
            speakers.append(name)
          }
        }
      }
    }

    let discovery = AVCaptureDevice.DiscoverySession(
      deviceTypes: [.builtInWideAngleCamera, .external],
      mediaType: .video,
      position: .unspecified
    )
    var cameras: [String] = []
    for dev in discovery.devices {
      let name = dev.localizedName.trimmingCharacters(in: .whitespacesAndNewlines)
      if !name.isEmpty, !cameras.contains(name) {
        cameras.append(name)
      }
    }

    return [
      "mics": mics.isEmpty ? ["System Default"] : mics,
      "speakers": speakers.isEmpty ? ["System Default"] : speakers,
      "cameras": cameras.isEmpty ? ["System Default"] : cameras,
    ]
  }

  private static func coreAudioDeviceName(_ deviceId: AudioDeviceID) -> String? {
    var address = AudioObjectPropertyAddress(
      mSelector: kAudioObjectPropertyName,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: kAudioObjectPropertyElementMain
    )
    var cfName: Unmanaged<CFString>?
    var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
    let status = withUnsafeMutablePointer(to: &cfName) { ptr in
      AudioObjectGetPropertyData(deviceId, &address, 0, nil, &size, ptr)
    }
    guard status == noErr, let unmanaged = cfName else { return nil }
    let value = unmanaged.takeRetainedValue() as String
    let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
    return trimmed.isEmpty ? nil : trimmed
  }

  private static func coreAudioHasChannels(
    _ deviceId: AudioDeviceID,
    scope: AudioObjectPropertyScope
  ) -> Bool {
    var address = AudioObjectPropertyAddress(
      mSelector: kAudioDevicePropertyStreamConfiguration,
      mScope: scope,
      mElement: kAudioObjectPropertyElementMain
    )
    var size: UInt32 = 0
    guard AudioObjectGetPropertyDataSize(deviceId, &address, 0, nil, &size) == noErr,
          size >= UInt32(MemoryLayout<AudioBufferList>.size) else {
      return false
    }
    let raw = UnsafeMutableRawPointer.allocate(
      byteCount: Int(size),
      alignment: MemoryLayout<AudioBufferList>.alignment
    )
    defer { raw.deallocate() }
    guard AudioObjectGetPropertyData(deviceId, &address, 0, nil, &size, raw) == noErr else {
      return false
    }
    let bufferList = UnsafeMutableAudioBufferListPointer(raw.assumingMemoryBound(to: AudioBufferList.self))
    return bufferList.contains { $0.mNumberChannels > 0 }
  }

  private static func parseAllowedContentTypes(filterSpec: String?, defaultExt: String? = nil) -> [UTType] {
    var tokens: [String] = []
    if let filterSpec = filterSpec {
      let separators = CharacterSet(charactersIn: ";, \t\n")
      tokens.append(contentsOf: filterSpec.components(separatedBy: separators))
    }
    if let defaultExt = defaultExt, !defaultExt.isEmpty {
      tokens.append(defaultExt)
    }
    var seen = Set<String>()
    var types: [UTType] = []
    for raw in tokens {
      var ext = raw.trimmingCharacters(in: .whitespacesAndNewlines)
      while ext.hasPrefix("*") || ext.hasPrefix(".") {
        ext.removeFirst()
      }
      let lower = ext.lowercased()
      if lower.isEmpty || lower == "*" || !seen.insert(lower).inserted {
        continue
      }
      if let ut = UTType(filenameExtension: lower) {
        types.append(ut)
      }
    }
    return types
  }

  private func presentOpenFilePanel(
    filterSpec: String?,
    allowMultiple: Bool,
    hostWindow: NSWindow?,
    completion: @escaping FlutterResult
  ) {
    let present = {
      let panel = NSOpenPanel()
      panel.canChooseFiles = true
      panel.canChooseDirectories = false
      panel.allowsMultipleSelection = allowMultiple
      panel.allowsOtherFileTypes = true
      let allowedTypes = Self.parseAllowedContentTypes(filterSpec: filterSpec)
      if !allowedTypes.isEmpty {
        panel.allowedContentTypes = allowedTypes
      }
      let finish: (NSApplication.ModalResponse) -> Void = { response in
        if response == .OK {
          completion(panel.urls.map(\.path))
        } else {
          completion([String]())
        }
      }
      if let hostWindow = hostWindow, hostWindow.isVisible {
        panel.beginSheetModal(for: hostWindow, completionHandler: finish)
      } else {
        NSApp.activate(ignoringOtherApps: true)
        finish(panel.runModal())
      }
    }
    if Thread.isMainThread {
      present()
    } else {
      DispatchQueue.main.async(execute: present)
    }
  }

  private func presentSaveFilePanel(
    suggestedName: String?,
    defaultExt: String?,
    filterSpec: String?,
    hostWindow: NSWindow?,
    completion: @escaping FlutterResult
  ) {
    let present = {
      let panel = NSSavePanel()
      panel.canCreateDirectories = true
      panel.allowsOtherFileTypes = true
      if let suggested = suggestedName?.trimmingCharacters(in: .whitespacesAndNewlines),
         !suggested.isEmpty {
        panel.nameFieldStringValue = suggested
      }
      let allowedTypes = Self.parseAllowedContentTypes(filterSpec: filterSpec, defaultExt: defaultExt)
      if !allowedTypes.isEmpty {
        panel.allowedContentTypes = allowedTypes
      }
      let finish: (NSApplication.ModalResponse) -> Void = { response in
        completion(response == .OK ? (panel.url?.path ?? "") : "")
      }
      if let hostWindow = hostWindow, hostWindow.isVisible {
        panel.beginSheetModal(for: hostWindow, completionHandler: finish)
      } else {
        NSApp.activate(ignoringOtherApps: true)
        finish(panel.runModal())
      }
    }
    if Thread.isMainThread {
      present()
    } else {
      DispatchQueue.main.async(execute: present)
    }
  }

  private func startMicCaptureSession() -> Bool {
    stopMicCaptureEngineOnly()
    let engine = AVAudioEngine()
    let input = engine.inputNode
    let format = input.outputFormat(forBus: 0)
    guard format.channelCount > 0, format.sampleRate > 0 else {
      return false
    }

    micSamplesLock.lock()
    micSamples.removeAll(keepingCapacity: true)
    micSampleRate = format.sampleRate
    micSamplesLock.unlock()

    input.installTap(onBus: 0, bufferSize: 1024, format: format) { [weak self] buffer, _ in
      guard let self = self,
            let channelData = buffer.floatChannelData else { return }
      let frameCount = Int(buffer.frameLength)
      let channels = Int(buffer.format.channelCount)
      guard frameCount > 0, channels > 0 else { return }
      var chunk = [Int16](repeating: 0, count: frameCount)
      for i in 0..<frameCount {
        var sum: Float = 0
        for c in 0..<channels {
          sum += channelData[c][i]
        }
        let avg = max(-1.0, min(1.0, sum / Float(channels)))
        chunk[i] = Int16(avg * Float(Int16.max))
      }
      self.micSamplesLock.lock()
      self.micSamples.append(contentsOf: chunk)
      self.micSamplesLock.unlock()
    }

    do {
      try engine.start()
      micEngine = engine
      return true
    } catch {
      input.removeTap(onBus: 0)
      return false
    }
  }

  private func stopMicCaptureEngineOnly() {
    if let engine = micEngine {
      engine.inputNode.removeTap(onBus: 0)
      engine.stop()
      micEngine = nil
    }
  }

  private func stopMicCaptureAndEncodeWav() -> String {
    stopMicCaptureEngineOnly()
    micSamplesLock.lock()
    let samples = micSamples
    let rate = UInt32(max(8000, Int(micSampleRate.rounded())))
    micSamples.removeAll(keepingCapacity: false)
    micSamplesLock.unlock()

    guard !samples.isEmpty else { return "" }
    let dataSize = UInt32(samples.count * MemoryLayout<Int16>.size)
    let riffSize = UInt32(36) + dataSize
    var wav = Data(capacity: 44 + Int(dataSize))
    func appendLE(_ value: UInt32) {
      var le = value.littleEndian
      withUnsafeBytes(of: &le) { wav.append(contentsOf: $0) }
    }
    func appendLE16(_ value: UInt16) {
      var le = value.littleEndian
      withUnsafeBytes(of: &le) { wav.append(contentsOf: $0) }
    }

    wav.append("RIFF".data(using: .ascii)!)
    appendLE(riffSize)
    wav.append("WAVE".data(using: .ascii)!)
    wav.append("fmt ".data(using: .ascii)!)
    appendLE(16)
    appendLE16(1)
    appendLE16(1)
    appendLE(rate)
    appendLE(rate * 2)
    appendLE16(2)
    appendLE16(16)
    wav.append("data".data(using: .ascii)!)
    appendLE(dataSize)
    samples.withUnsafeBufferPointer { buf in
      wav.append(UnsafeBufferPointer(
        start: UnsafeRawPointer(buf.baseAddress)?.assumingMemoryBound(to: UInt8.self),
        count: Int(dataSize)
      ))
    }
    return wav.base64EncodedString()
  }

  private func resolvePresenceToken() -> String {
    let token = KernelSupervisor.shared.presenceToken
    if !token.isEmpty {
      return token
    }
    let prefix = "--presence-token="
    if let arg = CommandLine.arguments.first(where: { $0.hasPrefix(prefix) }) {
      return String(arg.dropFirst(prefix.count))
    }
    return ""
  }

  private func ensureOrbPanel(mascot: String) -> FloatingPanel? {
    currentMascot = mascot
    if let existing = orbPanel {
      return existing
    }
    var arguments = ["--into-window-kind=orb"]
    let token = resolvePresenceToken()
    if !token.isEmpty {
      arguments.append("--presence-token=\(token)")
    }

    let project = FlutterDartProject()
    project.dartEntrypointArguments = arguments

    let engine = FlutterEngine(name: "intochat.orb", project: project)
    guard engine.run(withEntrypoint: nil) else {
      NSLog("[IntoChatOS] Failed to start in-process FlutterEngine for Floating Companion Orb")
      return nil
    }

    let orbSize = NSSize(width: 148, height: 164)
    let viewController = FlutterViewController(engine: engine, nibName: nil, bundle: nil)
    viewController.backgroundColor = .clear
    viewController.preferredContentSize = orbSize
    RegisterGeneratedPlugins(registry: viewController)
    MacWebViewPlugin.register(with: viewController.registrar(forPlugin: "MacWebViewPlugin"))

    let defaults = UserDefaults.standard
    let origin: NSPoint
    if defaults.object(forKey: "intochat.orb.x") != nil &&
       defaults.object(forKey: "intochat.orb.y") != nil {
      let savedOrigin = NSPoint(
        x: defaults.double(forKey: "intochat.orb.x"),
        y: defaults.double(forKey: "intochat.orb.y")
      )
      let savedRect = NSRect(origin: savedOrigin, size: orbSize)
      if NSScreen.screens.contains(where: { $0.visibleFrame.intersects(savedRect) }) {
        origin = savedOrigin
      } else if let visibleFrame = NSScreen.main?.visibleFrame {
        origin = NSPoint(
          x: visibleFrame.maxX - orbSize.width - 24,
          y: visibleFrame.minY + 24
        )
      } else {
        origin = NSPoint(x: 100, y: 100)
      }
    } else if let visibleFrame = NSScreen.main?.visibleFrame {
      origin = NSPoint(
        x: visibleFrame.maxX - orbSize.width - 24,
        y: visibleFrame.minY + 24
      )
    } else {
      origin = NSPoint(x: 100, y: 100)
    }

    let orbFrame = NSRect(origin: origin, size: orbSize)
    let panel = FloatingPanel(
      contentRect: orbFrame,
      styleMask: [.borderless, .nonactivatingPanel],
      backing: .buffered,
      defer: false
    )
    panel.isOrbPanel = true
    panel.isFloatingPanel = true
    panel.hidesOnDeactivate = false
    panel.isOpaque = false
    panel.backgroundColor = .clear
    panel.hasShadow = false
    panel.level = .floating
    panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
    panel.isMovableByWindowBackground = false
    panel.isReleasedWhenClosed = false
    panel.title = "Ino"
    panel.contentViewController = viewController
    panel.setFrame(orbFrame, display: true)
    panel.delegate = panel

    let channel = FlutterMethodChannel(
      name: Self.hostShellChannelName,
      binaryMessenger: engine.binaryMessenger
    )
    channel.setMethodCallHandler { [weak self, weak panel] call, result in
      self?.handleHostShellCall(call, result: result, sourceWindow: panel)
    }

    self.orbEngine = engine
    self.orbChannel = channel
    self.orbPanel = panel
    panel.orderOut(nil)
    return panel
  }

  private func ensureConsolePanel() -> FloatingPanel? {
    if let existing = consolePanel {
      return existing
    }
    var arguments = ["--into-window-kind=console"]
    let token = resolvePresenceToken()
    if !token.isEmpty {
      arguments.append("--presence-token=\(token)")
    }

    let project = FlutterDartProject()
    project.dartEntrypointArguments = arguments

    let consoleEngine = FlutterEngine(name: "intochat.console", project: project)
    guard consoleEngine.run(withEntrypoint: nil) else {
      NSLog("[IntoChatOS] Failed to start in-process FlutterEngine for Floating Console")
      return nil
    }

    let viewController = FlutterViewController(engine: consoleEngine, nibName: nil, bundle: nil)
    viewController.backgroundColor = .clear
    viewController.preferredContentSize = NSSize(width: 680, height: 440)
    RegisterGeneratedPlugins(registry: viewController)
    MacWebViewPlugin.register(with: viewController.registrar(forPlugin: "MacWebViewPlugin"))

    let panel = FloatingPanel(
      contentRect: NSRect(x: 0, y: 0, width: 680, height: 440),
      styleMask: [.borderless, .nonactivatingPanel],
      backing: .buffered,
      defer: false
    )
    panel.isConsolePanel = true
    panel.isFloatingPanel = true
    panel.hidesOnDeactivate = false
    panel.isOpaque = false
    panel.backgroundColor = .clear
    panel.hasShadow = true
    panel.level = .floating
    panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
    panel.isReleasedWhenClosed = false
    panel.title = "IntoChat Console"
    panel.contentViewController = viewController
    panel.delegate = panel
    panel.centerOnCursorScreen()

    let channel = FlutterMethodChannel(
      name: Self.hostShellChannelName,
      binaryMessenger: consoleEngine.binaryMessenger
    )
    channel.setMethodCallHandler { [weak self, weak panel] call, result in
      self?.handleHostShellCall(call, result: result, sourceWindow: panel)
    }

    self.consoleEngine = consoleEngine
    self.consoleChannel = channel
    self.consolePanel = panel
    panel.orderOut(nil)
    return panel
  }

  private func pushOrbState(persona: String, state: String, tool: String) {
    let payload: [String: Any] = [
      "persona": persona,
      "state": state,
      "activeToolLabel": tool
    ]
    orbChannel?.invokeMethod("onCompanionState", arguments: payload)
    DistributedNotificationCenter.default().postNotificationName(
      Self.orbStateNotification,
      object: "\(persona)|\(state)|\(tool)",
      userInfo: nil,
      deliverImmediately: true
    )
  }

  private func summonConsoleWindow() -> Bool {
    guard let panel = ensureConsolePanel() else { return false }
    if panel.isVisible {
      panel.orderOut(nil)
    } else {
      panel.centerOnCursorScreen()
      NSApp.activate(ignoringOtherApps: true)
      panel.makeKeyAndOrderFront(nil)
      consoleChannel?.invokeMethod("onHostCommand", arguments: ["command": "openConsole"])
    }
    return true
  }

  private func sendHostCommand(_ command: String) {
    hostShellChannel?.invokeMethod("onHostCommand", arguments: ["command": command])
  }

  private func openOrFocusNativeWindow(
    appId: String, title: String, uri: String?, secure: Bool = false,
    width: Int = 0, height: Int = 0, minWidth: Int = 0, minHeight: Int = 0, placement: String? = nil
  ) -> Bool {
    if let existing = spawnedWindows[appId] {
      if existing.isMiniaturized {
        existing.deminiaturize(nil)
      }
      NSApp.activate(ignoringOtherApps: true)
      existing.makeKeyAndOrderFront(nil)
      if let uri = uri, !uri.isEmpty {
        spawnedWindowControllers[appId]?.channel.invokeMethod(
          "onHostCommand",
          arguments: ["command": "openDocument:\(uri)"]
        )
      }
      return true
    }

    var arguments = [
      "--into-window-app=\(appId)",
      "--into-window-title=\(title)"
    ]
    if secure {
      arguments.append("--into-window-kind=secure")
    }
    if let uri = uri, !uri.isEmpty {
      arguments.append("--into-window-uri=\(uri)")
    }
    let token = resolvePresenceToken()
    if !token.isEmpty {
      arguments.append("--presence-token=\(token)")
    }

    let project = FlutterDartProject()
    project.dartEntrypointArguments = arguments

    let engine = FlutterEngine(name: "intochat.\(appId)", project: project)
    guard engine.run(withEntrypoint: nil) else {
      NSLog("[IntoChatOS] Failed to run FlutterEngine for native window %@", appId)
      return false
    }

    let viewController = FlutterViewController(engine: engine, nibName: nil, bundle: nil)
    RegisterGeneratedPlugins(registry: viewController)
    MacWebViewPlugin.register(with: viewController.registrar(forPlugin: "MacWebViewPlugin"))

    let minW = CGFloat(max(320, minWidth > 0 ? minWidth : 640))
    let minH = CGFloat(max(240, minHeight > 0 ? minHeight : 460))
    let targetW = CGFloat(max(Int(minW), width > 0 ? width : 1080))
    let targetH = CGFloat(max(Int(minH), height > 0 ? height : 720))

    let mouse = NSEvent.mouseLocation
    let targetScreen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
    let visibleFrame = targetScreen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
    let clampedW = min(targetW, max(minW, visibleFrame.width * 0.85))
    let clampedH = min(targetH, max(minH, visibleFrame.height * 0.85))
    let ox = visibleFrame.minX + (visibleFrame.width - clampedW) / 2.0
    let oy = visibleFrame.minY + (visibleFrame.height - clampedH) / 2.0
    let targetRect = NSRect(x: ox, y: oy, width: clampedW, height: clampedH)
    viewController.view.autoresizingMask = [.width, .height]

    let window = NSWindow(
      contentRect: targetRect,
      styleMask: [.titled, .closable, .miniaturizable, .resizable],
      backing: .buffered,
      defer: false
    )
    window.title = title.isEmpty ? "IntoChat" : title
    window.minSize = NSSize(width: minW, height: minH)
    window.collectionBehavior = [.fullScreenPrimary]
    window.isReleasedWhenClosed = false
    window.contentViewController = viewController
    window.setFrame(targetRect, display: true)
    window.setFrameAutosaveName("IntoChatWindow.\(appId)")
    if secure {
      window.sharingType = .none
    }

    let childChannel = FlutterMethodChannel(
      name: Self.hostShellChannelName,
      binaryMessenger: engine.binaryMessenger
    )
    childChannel.setMethodCallHandler { [weak self, weak window] call, result in
      self?.handleHostShellCall(call, result: result, sourceWindow: window)
    }

    let session = ChildWindowSession(
      appId: appId,
      engine: engine,
      channel: childChannel
    ) { [weak self] closedId in
      self?.spawnedWindows.removeValue(forKey: closedId)
      self?.spawnedWindowControllers.removeValue(forKey: closedId)
    }
    window.delegate = session

    spawnedWindows[appId] = window
    spawnedWindowControllers[appId] = session

    NSApp.setActivationPolicy(.regular)
    NSApp.activate(ignoringOtherApps: true)
    window.makeKeyAndOrderFront(nil)
    return true
  }

  private func prewarmCompanionOrb(mascot: String) -> Bool {
    return ensureOrbPanel(mascot: mascot) != nil
  }

  private func transitionCompanionOrb(
    dockedExternal: Bool,
    mascot: String,
    anchorX: Double?,
    anchorY: Double?,
    reducedMotion: Bool,
    statusLabel: String
  ) -> Bool {
    let wasFresh = (orbPanel == nil)
    guard let panel = ensureOrbPanel(mascot: mascot) else {
      return false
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

    let durationSec = reducedMotion ? 0.0 : (dockedExternal ? 0.48 : 0.42)
    orbAnimTimer?.cancel()
    orbAnimTimer = nil

    if !dockedExternal && !panel.isVisible {
      sendHostCommand("companionOrbDocked")
      menuBarController?.setCompanionOrbChecked(false)
      return true
    }

    let runParabolicFlight = { [weak self, weak panel] (fromPt: NSPoint, toPt: NSPoint, onComplete: @escaping () -> Void) in
      guard let panel = panel else { return }
      if durationSec <= 0 {
        panel.setFrameOrigin(toPt)
        onComplete()
        return
      }
      let startTime = CACurrentMediaTime()
      let timer = DispatchSource.makeTimerSource(queue: .main)
      timer.schedule(deadline: .now(), repeating: .milliseconds(10))
      timer.setEventHandler { [weak self, weak panel] in
        guard let panel = panel else {
          self?.orbAnimTimer?.cancel()
          self?.orbAnimTimer = nil
          return
        }
        let t = min(max((CACurrentMediaTime() - startTime) / durationSec, 0.0), 1.0)
        let inv = 1.0 - t
        let eased = 1.0 - (inv * inv * inv * inv * inv)
        let arcY = sin(Double.pi * t) * 16.0
        let curX = Double(fromPt.x) + (Double(toPt.x) - Double(fromPt.x)) * eased
        let curY = Double(fromPt.y) + (Double(toPt.y) - Double(fromPt.y)) * eased + arcY
        panel.setFrameOrigin(NSPoint(x: curX, y: curY))
        if t >= 1.0 {
          self?.orbAnimTimer?.cancel()
          self?.orbAnimTimer = nil
          onComplete()
        }
      }
      self?.orbAnimTimer = timer
      timer.resume()
    }

    if dockedExternal {
      pushOrbState(persona: mascot, state: "takeoff", tool: statusLabel)
      if wasFresh {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [weak self] in
          self?.pushOrbState(persona: mascot, state: "takeoff", tool: statusLabel)
        }
      }
      let fromPt = NSPoint(x: startX, y: startY)
      let toPt = NSPoint(x: dockX, y: dockY)
      panel.setFrame(NSRect(origin: fromPt, size: NSSize(width: orbW, height: orbH)), display: true)
      panel.orderFrontRegardless()
      runParabolicFlight(fromPt, toPt) { [weak self] in
        UserDefaults.standard.set(Double(toPt.x), forKey: "intochat.orb.x")
        UserDefaults.standard.set(Double(toPt.y), forKey: "intochat.orb.y")
        self?.pushOrbState(persona: mascot, state: "happy", tool: statusLabel)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.65) { [weak self] in
          self?.pushOrbState(persona: mascot, state: "idle", tool: "")
        }
      }
    } else {
      pushOrbState(persona: mascot, state: "land", tool: "")
      let fromPt = panel.frame.origin
      let toPt = NSPoint(x: startX, y: startY)
      runParabolicFlight(fromPt, toPt) { [weak self, weak panel] in
        panel?.orderOut(nil)
        self?.sendHostCommand("companionOrbDocked")
      }
    }

    menuBarController?.setCompanionOrbChecked(dockedExternal)
    return true
  }

  private func setCompanionOrbVisible(_ visible: Bool) -> Bool {
    if visible {
      let wasFresh = (orbPanel == nil)
      guard let panel = ensureOrbPanel(mascot: currentMascot) else {
        return false
      }
      pushOrbState(persona: currentMascot, state: "idle", tool: "")
      if wasFresh {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [weak self] in
          guard let self = self else { return }
          self.pushOrbState(persona: self.currentMascot, state: "idle", tool: "")
        }
      }
      panel.orderFrontRegardless()
      menuBarController?.setCompanionOrbChecked(true)
      return true
    }

    orbAnimTimer?.cancel()
    orbAnimTimer = nil
    orbPanel?.orderOut(nil)
    menuBarController?.setCompanionOrbChecked(false)
    return true
  }

  private func terminateChildProcesses() {
    orbAnimTimer?.cancel()
    orbAnimTimer = nil

    orbChannel?.setMethodCallHandler(nil)
    orbChannel = nil
    orbPanel?.orderOut(nil)
    orbPanel?.close()
    orbPanel = nil
    orbEngine?.shutDownEngine()
    orbEngine = nil

    consoleChannel?.setMethodCallHandler(nil)
    consoleChannel = nil
    consolePanel?.orderOut(nil)
    consolePanel?.close()
    consolePanel = nil
    consoleEngine?.shutDownEngine()
    consoleEngine = nil

    let windowsToClose = Array(spawnedWindows.values)
    spawnedWindows.removeAll()
    spawnedWindowControllers.removeAll()
    for win in windowsToClose {
      win.close()
    }
  }

  // MARK: - Deep Links

  private func forwardDeepLink(_ rawUrl: String) {
    if let channel = deepLinkChannel {
      channel.invokeMethod("onDeepLink", arguments: rawUrl)
    } else {
      pendingDeepLinks.append(rawUrl)
    }

    // Forward custom intochat:// scheme activation to the local Kernel when reachable.
    let token = resolvePresenceToken()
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
