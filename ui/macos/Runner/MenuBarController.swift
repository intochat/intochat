import Carbon.HIToolbox
import Cocoa
import Foundation

/// Native macOS Menu Bar controller (`NSStatusItem`) keeping IntoChat, the `:7443` Mesh,
/// and `self-hosted-ci-runners` reachable when the main window is closed (`⌘W`).
final class MenuBarController: NSObject {
  static let launchAgentLabel = "io.intochat.os"

  private var statusItem: NSStatusItem?
  private var statusMenuItem: NSMenuItem?
  private var consoleMenuItem: NSMenuItem?
  private var companionOrbMenuItem: NSMenuItem?
  private var updateReadyMenuItem: NSMenuItem?
  private var startAtLoginMenuItem: NSMenuItem?
  private var hotKeyRef: EventHotKeyRef?
  private var hotKeyEventHandler: EventHandlerRef?
  private var globalKeyMonitor: Any?
  private var lastCmdSlashTimestamp: TimeInterval = 0
  private var activeHotkeyLabel: String = "⌘/+/"
  private var activeMascot: String = "Ino"

  private let onOpenDeepLink: (String) -> Void
  private let onHostCommand: (String) -> Void
  private let onSummonConsole: () -> Void
  private let onToggleCompanionOrb: () -> Bool
  private let onExplicitQuit: () -> Void

  init(
    onOpenDeepLink: @escaping (String) -> Void,
    onHostCommand: @escaping (String) -> Void,
    onSummonConsole: @escaping () -> Void,
    onToggleCompanionOrb: @escaping () -> Bool,
    onExplicitQuit: @escaping () -> Void
  ) {
    self.onOpenDeepLink = onOpenDeepLink
    self.onHostCommand = onHostCommand
    self.onSummonConsole = onSummonConsole
    self.onToggleCompanionOrb = onToggleCompanionOrb
    self.onExplicitQuit = onExplicitQuit
    super.init()
  }

  func install() {
    let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    if let button = item.button {
      button.image = Self.makeBrandTemplateIcon()
      button.toolTip = "IntoChat — Ino: Ready"
    }

    let menu = NSMenu(title: "IntoChat")

    let statusEntry = NSMenuItem(title: "Ino: Ready", action: nil, keyEquivalent: "")
    statusEntry.isEnabled = false
    self.statusMenuItem = statusEntry
    menu.addItem(statusEntry)

    menu.addItem(NSMenuItem.separator())

    let openChatItem = NSMenuItem(title: "Open Chat", action: #selector(handleOpenChat), keyEquivalent: "")
    openChatItem.target = self
    menu.addItem(openChatItem)

    let voiceItem = NSMenuItem(title: "Start Voice / Record", action: #selector(handleStartVoiceRecord), keyEquivalent: "")
    voiceItem.target = self
    menu.addItem(voiceItem)

    let consoleItem = NSMenuItem(title: "Open Console (\(activeHotkeyLabel))", action: #selector(handleOpenConsole), keyEquivalent: "")
    consoleItem.target = self
    self.consoleMenuItem = consoleItem
    menu.addItem(consoleItem)

    let orbItem = NSMenuItem(title: "Show Floating Companion", action: #selector(handleToggleCompanionOrb), keyEquivalent: "")
    orbItem.target = self
    orbItem.state = .off
    self.companionOrbMenuItem = orbItem
    menu.addItem(orbItem)

    let switchMascotItem = NSMenuItem(title: "Switch Mascot", action: #selector(handleSwitchMascot), keyEquivalent: "")
    switchMascotItem.target = self
    menu.addItem(switchMascotItem)

    let updateReadyItem = NSMenuItem(title: "Update Ready · Restart", action: #selector(handleRestartForUpdate), keyEquivalent: "")
    updateReadyItem.target = self
    updateReadyItem.isHidden = true
    self.updateReadyMenuItem = updateReadyItem
    menu.addItem(updateReadyItem)

    menu.addItem(NSMenuItem.separator())

    let unlockVaultItem = NSMenuItem(title: "Unlock Secret Vault", action: #selector(handleUnlockSecretVault), keyEquivalent: "")
    unlockVaultItem.target = self
    menu.addItem(unlockVaultItem)

    let settingsItem = NSMenuItem(title: "Settings (⌘,)", action: #selector(handleOpenSettings), keyEquivalent: ",")
    settingsItem.target = self
    menu.addItem(settingsItem)

    let loginItem = NSMenuItem(title: "Start at Login", action: #selector(handleToggleStartAtLogin), keyEquivalent: "")
    loginItem.target = self
    loginItem.state = isLaunchAgentInstalled() ? .on : .off
    self.startAtLoginMenuItem = loginItem
    menu.addItem(loginItem)

    let updateItem = NSMenuItem(title: "Check for Updates", action: #selector(handleCheckForUpdates), keyEquivalent: "")
    updateItem.target = self
    menu.addItem(updateItem)

    menu.addItem(NSMenuItem.separator())

    let docsItem = NSMenuItem(title: "Documentation", action: #selector(handleOpenDocumentation), keyEquivalent: "")
    docsItem.target = self
    menu.addItem(docsItem)

    let reportIssueItem = NSMenuItem(title: "Report Issue", action: #selector(handleReportIssue), keyEquivalent: "")
    reportIssueItem.target = self
    menu.addItem(reportIssueItem)

    menu.addItem(NSMenuItem.separator())

    let quitItem = NSMenuItem(title: "Quit IntoChat", action: #selector(handleQuitIntoChat), keyEquivalent: "q")
    quitItem.target = self
    menu.addItem(quitItem)

    item.menu = menu
    self.statusItem = item
    registerDefaultGlobalHotkey()
  }

  deinit {
    unregisterGlobalHotkey()
  }

  // MARK: - Global System-Wide Hotkey (Carbon RegisterEventHotKey)

  func registerDefaultGlobalHotkey() {
    unregisterGlobalHotkey()
    // Primary: Double-tap ⌘ + / + / within 380ms (leaves single ⌘/ untouched for IDEs).
    activeHotkeyLabel = "⌘/+/"
    consoleMenuItem?.title = "Open Console (\(activeHotkeyLabel))"
    globalKeyMonitor = NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { [weak self] event in
      guard let self = self else { return }
      let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
      if event.keyCode == UInt16(kVK_ANSI_Slash) && flags == .command {
        let now = Date().timeIntervalSinceReferenceDate
        if self.lastCmdSlashTimestamp > 0 && (now - self.lastCmdSlashTimestamp) <= 0.38 {
          self.lastCmdSlashTimestamp = 0
          DispatchQueue.main.async {
            self.onSummonConsole()
          }
        } else {
          self.lastCmdSlashTimestamp = now
        }
      } else {
        self.lastCmdSlashTimestamp = 0
      }
    }
  }

  func setGlobalHotkey(combo: String) -> Bool {
    let parts = combo.split(separator: "+").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
    var mods: UInt32 = 0
    var keyToken = ""
    for part in parts {
      switch part {
      case "alt", "option", "opt": mods |= UInt32(optionKey)
      case "cmd", "command", "meta", "super": mods |= UInt32(cmdKey)
      case "shift": mods |= UInt32(shiftKey)
      case "ctrl", "control": mods |= UInt32(controlKey)
      default: keyToken = part
      }
    }
    // Never hijack Spotlight Cmd+Space.
    if mods == UInt32(cmdKey) && keyToken == "space" {
      return false
    }
    guard mods != 0, !keyToken.isEmpty else { return false }
    let keyCode: UInt32
    switch keyToken {
    case "/", "slash": keyCode = UInt32(kVK_ANSI_Slash)
    case "space": keyCode = UInt32(kVK_Space)
    case "k": keyCode = UInt32(kVK_ANSI_K)
    case "j": keyCode = UInt32(kVK_ANSI_J)
    case "i": keyCode = UInt32(kVK_ANSI_I)
    case "o": keyCode = UInt32(kVK_ANSI_O)
    default: keyCode = UInt32(kVK_Space)
    }
    return registerCarbonHotKey(keyCode: keyCode, modifiers: mods, label: combo)
  }

  func unregisterGlobalHotkey() {
    if let monitor = globalKeyMonitor {
      NSEvent.removeMonitor(monitor)
      globalKeyMonitor = nil
    }
    lastCmdSlashTimestamp = 0
    if let ref = hotKeyRef {
      UnregisterEventHotKey(ref)
      hotKeyRef = nil
    }
    if let handler = hotKeyEventHandler {
      RemoveEventHandler(handler)
      hotKeyEventHandler = nil
    }
  }

  private func registerCarbonHotKey(keyCode: UInt32, modifiers: UInt32, label: String) -> Bool {
    unregisterGlobalHotkey()
    var eventType = EventTypeSpec(
      eventClass: OSType(kEventClassKeyboard),
      eventKind: UInt32(kEventHotKeyPressed)
    )
    let selfPtr = Unmanaged.passUnretained(self).toOpaque()
    let installStatus = InstallEventHandler(
      GetApplicationEventTarget(),
      { _, _, userData in
        guard let userData = userData else { return noErr }
        let controller = Unmanaged<MenuBarController>.fromOpaque(userData).takeUnretainedValue()
        DispatchQueue.main.async {
          controller.onSummonConsole()
        }
        return noErr
      },
      1,
      &eventType,
      selfPtr,
      &hotKeyEventHandler
    )
    guard installStatus == noErr else { return false }

    let hotKeyID = EventHotKeyID(signature: OSType(0x49434F53), id: 1)  // 'ICOS'
    let regStatus = RegisterEventHotKey(
      keyCode,
      modifiers,
      hotKeyID,
      GetApplicationEventTarget(),
      0,
      &hotKeyRef
    )
    if regStatus == noErr {
      activeHotkeyLabel = label
      consoleMenuItem?.title = "Open Console (\(label))"
      return true
    }
    unregisterGlobalHotkey()
    return false
  }

  func showAndActivateMainWindow() {
    NSApp.setActivationPolicy(.regular)
    NSApp.activate(ignoringOtherApps: true)
    for window in NSApp.windows {
      if window is MainFlutterWindow || window.contentViewController != nil {
        window.makeKeyAndOrderFront(nil)
        return
      }
    }
  }

  func updatePresenceState(state: String, recording: Bool) {
    let label = recording ? "Recording active" : "\(activeMascot): \(state)"
    statusMenuItem?.title = label
    statusItem?.button?.toolTip = "IntoChat — \(label)"
  }

  func setActiveMascot(_ mascot: String) {
    activeMascot = mascot
    updatePresenceState(state: "Ready", recording: false)
  }

  func setUpdateReady(_ ready: Bool) {
    updateReadyMenuItem?.isHidden = !ready
  }

  func setCompanionOrbChecked(_ visible: Bool) {
    companionOrbMenuItem?.state = visible ? .on : .off
  }

  // MARK: - Menu Actions

  @objc private func handleOpenChat() {
    showAndActivateMainWindow()
    onHostCommand("openChat")
  }

  @objc private func handleStartVoiceRecord() {
    showAndActivateMainWindow()
    onHostCommand("startVoiceRecord")
  }

  @objc private func handleOpenConsole() {
    onSummonConsole()
  }

  @objc private func handleToggleCompanionOrb() {
    let visible = onToggleCompanionOrb()
    setCompanionOrbChecked(visible)
    onHostCommand("toggleCompanionOrb")
  }

  @objc private func handleSwitchMascot() {
    onHostCommand("switchMascot")
  }

  @objc private func handleRestartForUpdate() {
    showAndActivateMainWindow()
    onHostCommand("restartForUpdate")
  }

  @objc private func handleUnlockSecretVault() {
    KernelSupervisor.shared.triggerPinVaultGuiUnlock()
  }

  @objc private func handleOpenSettings() {
    showAndActivateMainWindow()
    onHostCommand("openSettings")
  }

  func isStartAtLoginEnabled() -> Bool {
    return isLaunchAgentInstalled()
  }

  func setStartAtLogin(_ enabled: Bool) -> Bool {
    do {
      if enabled {
        try writeLaunchAgent()
      } else {
        try removeLaunchAgent()
      }
      startAtLoginMenuItem?.state = isLaunchAgentInstalled() ? .on : .off
      return true
    } catch {
      NSLog("[IntoChatOS] Failed to update Start at Login LaunchAgent: %@", String(describing: error))
      return false
    }
  }

  @objc private func handleToggleStartAtLogin() {
    _ = setStartAtLogin(!isLaunchAgentInstalled())
  }

  @objc private func handleCheckForUpdates() {
    showAndActivateMainWindow()
    onOpenDeepLink("intochat://open?app=settings&section=updates")
  }

  @objc private func handleOpenDocumentation() {
    guard let url = URL(string: "https://intochat.ai/docs") else { return }
    NSWorkspace.shared.open(url)
  }

  @objc private func handleReportIssue() {
    guard let url = URL(string: "https://github.com/intochat/intochat/issues") else { return }
    NSWorkspace.shared.open(url)
  }

  @objc private func handleQuitIntoChat() {
    onExplicitQuit()
  }

  // MARK: - LaunchAgents (`~/Library/LaunchAgents/io.intochat.os.plist`)

  private var launchAgentPlistURL: URL {
    FileManager.default.homeDirectoryForCurrentUser
      .appendingPathComponent("Library", isDirectory: true)
      .appendingPathComponent("LaunchAgents", isDirectory: true)
      .appendingPathComponent("\(Self.launchAgentLabel).plist", isDirectory: false)
  }

  private func isLaunchAgentInstalled() -> Bool {
    FileManager.default.fileExists(atPath: launchAgentPlistURL.path)
  }

  private func writeLaunchAgent() throws {
    guard let executablePath = Bundle.main.executablePath else { return }
    let agentsDir = launchAgentPlistURL.deletingLastPathComponent()
    try FileManager.default.createDirectory(at: agentsDir, withIntermediateDirectories: true)

    let plist: [String: Any] = [
      "Label": Self.launchAgentLabel,
      "ProgramArguments": [executablePath, "--background"],
      "RunAtLoad": true,
      "KeepAlive": false,
      "ProcessType": "Interactive"
    ]

    let plistData = try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0)
    try plistData.write(to: launchAgentPlistURL, options: .atomic)
  }

  private static func makeBrandTemplateIcon() -> NSImage {
    let size = NSSize(width: 18, height: 18)
    let image = NSImage(size: size, flipped: false) { _ in
      NSColor.black.setFill()
      NSColor.black.setStroke()

      // Serif "I"
      NSBezierPath(rect: NSRect(x: 1.5, y: 12.2, width: 4.0, height: 1.6)).fill()
      NSBezierPath(rect: NSRect(x: 2.7, y: 5.2, width: 1.6, height: 7.4)).fill()
      NSBezierPath(rect: NSRect(x: 1.5, y: 4.2, width: 4.0, height: 1.6)).fill()

      // Bold "C"
      let cPath = NSBezierPath()
      cPath.lineWidth = 1.9
      cPath.lineCapStyle = .round
      cPath.appendArc(
        withCenter: NSPoint(x: 10.6, y: 9.0),
        radius: 3.7,
        startAngle: 42,
        endAngle: 318,
        clockwise: false
      )
      cPath.stroke()

      // Vertical bar "|"
      NSBezierPath(roundedRect: NSRect(x: 15.3, y: 3.4, width: 1.6, height: 11.2), xRadius: 0.7, yRadius: 0.7).fill()
      return true
    }
    image.isTemplate = true
    image.accessibilityDescription = "IntoChat"
    return image
  }

  private func removeLaunchAgent() throws {
    if FileManager.default.fileExists(atPath: launchAgentPlistURL.path) {
      try FileManager.default.removeItem(at: launchAgentPlistURL)
    }
  }
}
