import Cocoa
import Foundation

/// Native macOS Menu Bar controller (`NSStatusItem`) keeping IntoChat OS, the `:7443` Mesh,
/// and `self-hosted-ci-runners` reachable when the main window is closed (`⌘W`).
final class MenuBarController: NSObject {
  static let launchAgentLabel = "io.intochat.os"

  private var statusItem: NSStatusItem?
  private var startAtLoginMenuItem: NSMenuItem?
  private let onOpenDeepLink: (String) -> Void
  private let onExplicitQuit: () -> Void

  init(onOpenDeepLink: @escaping (String) -> Void, onExplicitQuit: @escaping () -> Void) {
    self.onOpenDeepLink = onOpenDeepLink
    self.onExplicitQuit = onExplicitQuit
    super.init()
  }

  func install() {
    let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    if let button = item.button {
      if let symbol = NSImage(systemSymbolName: "sparkles", accessibilityDescription: "IntoChat OS") {
        symbol.isTemplate = true
        button.image = symbol
      } else {
        button.title = "IC"
      }
      button.toolTip = "IntoChat OS"
    }

    let menu = NSMenu(title: "IntoChat OS")

    let openItem = NSMenuItem(title: "Open IntoChat OS", action: #selector(handleOpenMainWindow), keyEquivalent: "")
    openItem.target = self
    menu.addItem(openItem)

    let askInoItem = NSMenuItem(title: "Ask @Ino (⌘Space)", action: #selector(handleAskIno), keyEquivalent: "")
    askInoItem.target = self
    menu.addItem(askInoItem)

    menu.addItem(NSMenuItem.separator())

    let unlockVaultItem = NSMenuItem(title: "Unlock PinVault", action: #selector(handleUnlockPinVault), keyEquivalent: "")
    unlockVaultItem.target = self
    menu.addItem(unlockVaultItem)

    let loginItem = NSMenuItem(title: "Start at Login", action: #selector(handleToggleStartAtLogin), keyEquivalent: "")
    loginItem.target = self
    loginItem.state = isLaunchAgentInstalled() ? .on : .off
    self.startAtLoginMenuItem = loginItem
    menu.addItem(loginItem)

    let updateItem = NSMenuItem(title: "Check for Updates", action: #selector(handleCheckForUpdates), keyEquivalent: "")
    updateItem.target = self
    menu.addItem(updateItem)

    menu.addItem(NSMenuItem.separator())

    let quitItem = NSMenuItem(title: "Quit IntoChat OS", action: #selector(handleQuitIntoChat), keyEquivalent: "q")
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

  // MARK: - Menu Actions

  @objc private func handleOpenMainWindow() {
    showAndActivateMainWindow()
  }

  @objc private func handleAskIno() {
    showAndActivateMainWindow()
    onOpenDeepLink("intochat://open?app=chat&target=ino")
  }

  @objc private func handleUnlockPinVault() {
    KernelSupervisor.shared.triggerPinVaultGuiUnlock()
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
