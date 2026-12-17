import Cocoa
import FlutterMacOS

@main
class AppDelegate: FlutterAppDelegate {
  private static let deepLinkChannelName = "intochat.os/deep_links"
  private var menuBarController: MenuBarController?
  private var deepLinkChannel: FlutterMethodChannel?
  private var pendingDeepLinks: [String] = []
  private var isTerminating = false

  override func applicationWillFinishLaunching(_ notification: Notification) {
    KernelSupervisor.shared.bootstrapConcurrently()
    super.applicationWillFinishLaunching(notification)
  }

  override func applicationDidFinishLaunching(_ notification: Notification) {
    super.applicationDidFinishLaunching(notification)

    if let window = mainFlutterWindow,
       let controller = window.contentViewController as? FlutterViewController {
      let channel = FlutterMethodChannel(
        name: Self.deepLinkChannelName,
        binaryMessenger: controller.engine.binaryMessenger
      )
      self.deepLinkChannel = channel
      flushPendingDeepLinks()
    }

    let menuController = MenuBarController(
      onOpenDeepLink: { [weak self] urlString in
        self?.forwardDeepLink(urlString)
      },
      onExplicitQuit: {
        NSApp.terminate(nil)
      }
    )
    menuController.install()
    self.menuBarController = menuController

    if CommandLine.arguments.contains("--background") {
      mainFlutterWindow?.orderOut(nil)
    }
  }

  override func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
    return false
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
    KernelSupervisor.shared.requestGracefulShutdownAndWait()
    super.applicationWillTerminate(notification)
  }

  override func applicationSupportsSecureRestorableState(_ app: NSApplication) -> Bool {
    return true
  }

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

  private func flushPendingDeepLinks() {
    guard let channel = deepLinkChannel, !pendingDeepLinks.isEmpty else { return }
    let queued = pendingDeepLinks
    pendingDeepLinks.removeAll()
    for link in queued {
      channel.invokeMethod("onDeepLink", arguments: link)
    }
  }
}
