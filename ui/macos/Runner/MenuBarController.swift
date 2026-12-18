import Cocoa
import Foundation

/// Native macOS Menu Bar controller (`NSStatusItem`) keeping IntoChat, the `:7443` Mesh,
/// and `self-hosted-ci-runners` reachable when the main window is closed (`⌘W`).
final class MenuBarController: NSObject {
  static let launchAgentLabel = "io.intochat.os"

  private var statusItem: NSStatusItem?
  private var statusMenuItem: NSMenuItem?
  private var companionOrbMenuItem: NSMenuItem?
  private var startAtLoginMenuItem: NSMenuItem?

  private let onOpenDeepLink: (String) -> Void
  private let onHostCommand: (String) -> Void
  private let onToggleCompanionOrb: () -> Bool
  private let onExplicitQuit: () -> Void

  init(
    onOpenDeepLink: @escaping (String) -> Void,
    onHostCommand: @escaping (String) -> Void,
    onToggleCompanionOrb: @escaping () -> Bool,
    onExplicitQuit: @escaping () -> Void
  ) {
    self.onOpenDeepLink = onOpenDeepLink
    self.onHostCommand = onHostCommand
    self.onToggleCompanionOrb = onToggleCompanionOrb
    self.onExplicitQuit = onExplicitQuit
    super.init()
  }

  func install() {
    let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    if let button = item.button {
      if let symbol = NSImage(systemSymbolName: "sparkles", accessibilityDescription: "IntoChat") {
        symbol.isTemplate = true
        button.image = symbol
      } else {
        button.title = "IC"
      }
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

    let consoleItem = NSMenuItem(title: "Open Console (⌘K)", action: #selector(handleOpenConsole), keyEquivalent: "")
    consoleItem.target = self
    menu.addItem(consoleItem)

    let orbItem = NSMenuItem(title: "Show Floating Ino Orb", action: #selector(handleToggleCompanionOrb), keyEquivalent: "")
    orbItem.target = self
    orbItem.state = .off
    self.companionOrbMenuItem = orbItem
    menu.addItem(orbItem)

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

    let quitItem = NSMenuItem(title: "Quit IntoChat", action: #selector(handleQuitIntoChat), keyEquivalent: "q")
    quitItem.target = self
    menu.addItem(quitItem)

    item.menu = menu
    self.statusItem = item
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
    let label = recording ? "Recording active" : "Ino: \(state)"
    statusMenuItem?.title = label
    statusItem?.button?.toolTip = "IntoChat — \(label)"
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
    showAndActivateMainWindow()
    onHostCommand("openConsole")
  }

  @objc private func handleToggleCompanionOrb() {
    let visible = onToggleCompanionOrb()
    setCompanionOrbChecked(visible)
    onHostCommand("toggleCompanionOrb")
  }

  @objc private func handleUnlockSecretVault() {
    KernelSupervisor.shared.triggerPinVaultGuiUnlock()
  }

  @objc private func handleOpenSettings() {
    showAndActivateMainWindow()
    onHostCommand("openSettings")
  }

  @objc private func handleToggleStartAtLogin() {
    let currentlyInstalled = isLaunchAgentInstalled()
    do {
      if currentlyInstalled {
        try removeLaunchAgent()
      } else {
        try writeLaunchAgent()
      }
    } catch {
      NSLog("[IntoChatOS] Failed to update Start at Login LaunchAgent: %@", String(describing: error))
    }
    startAtLoginMenuItem?.state = isLaunchAgentInstalled() ? .on : .off
  }

  @objc private func handleCheckForUpdates() {
    showAndActivateMainWindow()
    onOpenDeepLink("intochat://open?app=settings&section=updates")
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

  private func removeLaunchAgent() throws {
    if FileManager.default.fileExists(atPath: launchAgentPlistURL.path) {
      try FileManager.default.removeItem(at: launchAgentPlistURL)
    }
  }
}
