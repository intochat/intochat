import Cocoa
import FlutterMacOS
import WebKit

private final class WeakScriptMessageHandler: NSObject, WKScriptMessageHandler {
  private weak var delegate: WKScriptMessageHandler?

  init(delegate: WKScriptMessageHandler) {
    self.delegate = delegate
    super.init()
  }

  func userContentController(
    _ userContentController: WKUserContentController,
    didReceive message: WKScriptMessage
  ) {
    delegate?.userContentController(userContentController, didReceive: message)
  }
}

private final class MacWebViewContainer: NSView, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {
  private static let bridgeHandlerName = "intochatBridge"

  private let webView: WKWebView
  private let channel: FlutterMethodChannel

  init(frame: NSRect, viewId: Int64, messenger: FlutterBinaryMessenger, initialUrl: String?) {
    let userContentController = WKUserContentController()
    let config = WKWebViewConfiguration()
    config.userContentController = userContentController
    config.preferences.javaScriptCanOpenWindowsAutomatically = false
    config.mediaTypesRequiringUserActionForPlayback = []
    if #available(macOS 12.3, *) {
      config.preferences.isElementFullscreenEnabled = true
    }

    let wv = WKWebView(frame: frame, configuration: config)
    wv.translatesAutoresizingMaskIntoConstraints = false
    #if DEBUG
    if #available(macOS 13.3, *) {
      wv.isInspectable = true
    }
    #endif
    self.webView = wv
    self.channel = FlutterMethodChannel(
      name: "intochat.os/macos_webview_\(viewId)",
      binaryMessenger: messenger
    )

    super.init(frame: frame)

    self.autoresizesSubviews = true
    self.autoresizingMask = [.width, .height]
    wv.navigationDelegate = self
    wv.uiDelegate = self
    userContentController.add(WeakScriptMessageHandler(delegate: self), name: Self.bridgeHandlerName)
    addSubview(wv)
    NSLayoutConstraint.activate([
      wv.leadingAnchor.constraint(equalTo: leadingAnchor),
      wv.trailingAnchor.constraint(equalTo: trailingAnchor),
      wv.topAnchor.constraint(equalTo: topAnchor),
      wv.bottomAnchor.constraint(equalTo: bottomAnchor),
    ])

    channel.setMethodCallHandler { [weak self] call, result in
      self?.handleMethodCall(call, result: result)
    }

    if let rawUrl = initialUrl?.trimmingCharacters(in: .whitespacesAndNewlines),
       !rawUrl.isEmpty,
       let url = URL(string: rawUrl) {
      wv.load(URLRequest(url: url))
    }
  }

  @available(*, unavailable)
  required init?(coder: NSCoder) {
    fatalError("init(coder:) is not supported")
  }

  deinit {
    webView.configuration.userContentController.removeScriptMessageHandler(forName: Self.bridgeHandlerName)
    channel.setMethodCallHandler(nil)
  }

  private func handleMethodCall(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
    let args = call.arguments as? [String: Any]
    switch call.method {
    case "loadUrl":
      guard let rawUrl = args?["url"] as? String,
            let url = URL(string: rawUrl.trimmingCharacters(in: .whitespacesAndNewlines)) else {
        result(FlutterError(code: "INVALID_URL", message: "Invalid or missing URL.", details: nil))
        return
      }
      webView.load(URLRequest(url: url))
      result(true)

    case "reload":
      webView.reload()
      result(true)

    case "setBackgroundColor":
      if let argb = (args?["argb"] as? NSNumber)?.uint32Value {
        let a = CGFloat((argb >> 24) & 0xff) / 255.0
        let r = CGFloat((argb >> 16) & 0xff) / 255.0
        let g = CGFloat((argb >> 8) & 0xff) / 255.0
        let b = CGFloat(argb & 0xff) / 255.0
        let color = NSColor(srgbRed: r, green: g, blue: b, alpha: a)
        wantsLayer = true
        layer?.backgroundColor = color.cgColor
        webView.setValue(false, forKey: "drawsBackground")
      }
      result(true)

    case "postWebMessage":
      guard let rawMessage = args?["message"] as? String else {
        result(FlutterError(code: "INVALID_ARGS", message: "Missing message string.", details: nil))
        return
      }
      guard let jsonData = try? JSONSerialization.data(withJSONObject: [rawMessage]),
            let arrayLiteral = String(data: jsonData, encoding: .utf8),
            arrayLiteral.count >= 2 else {
        result(FlutterError(code: "ENCODE_ERROR", message: "Failed to encode message.", details: nil))
        return
      }
      let jsLiteral = String(arrayLiteral.dropFirst().dropLast())
      let script = "if (window.__intochatReceiveHostMessage) { window.__intochatReceiveHostMessage(\(jsLiteral)); }"
      webView.evaluateJavaScript(script) { _, error in
        if let error = error {
          NSLog("[IntoChatOS] MacWebView postWebMessage JS error: %@", String(describing: error))
        }
      }
      result(true)

    case "setHidden":
      let hidden = (args?["hidden"] as? Bool) ?? false
      self.isHidden = hidden
      webView.isHidden = hidden
      result(true)

    default:
      result(FlutterMethodNotImplemented)
    }
  }

  func userContentController(
    _ userContentController: WKUserContentController,
    didReceive message: WKScriptMessage
  ) {
    channel.invokeMethod("onWebMessage", arguments: message.body)
  }

  func webView(
    _ webView: WKWebView,
    decidePolicyFor navigationAction: WKNavigationAction,
    decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
  ) {
    if navigationAction.targetFrame == nil, let url = navigationAction.request.url {
      NSWorkspace.shared.open(url)
      decisionHandler(.cancel)
      return
    }
    decisionHandler(.allow)
  }

  func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
    NSLog("[IntoChatOS] MacWebView didFail: %@", error.localizedDescription)
    channel.invokeMethod("onLoadError", arguments: error.localizedDescription)
  }

  func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
    NSLog("[IntoChatOS] MacWebView didFailProvisionalNavigation: %@", error.localizedDescription)
    channel.invokeMethod("onLoadError", arguments: error.localizedDescription)
  }

  // MARK: - WKUIDelegate

  func webView(
    _ webView: WKWebView,
    createWebViewWith configuration: WKWebViewConfiguration,
    for navigationAction: WKNavigationAction,
    windowFeatures: WKWindowFeatures
  ) -> WKWebView? {
    if let url = navigationAction.request.url {
      NSWorkspace.shared.open(url)
    }
    return nil
  }

  func webView(
    _ webView: WKWebView,
    runOpenPanelWith parameters: WKOpenPanelParameters,
    initiatedByFrame frame: WKFrameInfo,
    completionHandler: @escaping ([URL]?) -> Void
  ) {
    let panel = NSOpenPanel()
    panel.canChooseFiles = true
    panel.canChooseDirectories = parameters.allowsDirectories
    panel.allowsMultipleSelection = parameters.allowsMultipleSelection
    let finish: (NSApplication.ModalResponse) -> Void = { response in
      completionHandler(response == .OK ? panel.urls : nil)
    }
    if let hostWindow = self.window, hostWindow.isVisible {
      panel.beginSheetModal(for: hostWindow, completionHandler: finish)
    } else {
      finish(panel.runModal())
    }
  }

  func webView(
    _ webView: WKWebView,
    runJavaScriptAlertPanelWithMessage message: String,
    initiatedByFrame frame: WKFrameInfo,
    completionHandler: @escaping () -> Void
  ) {
    let alert = NSAlert()
    alert.messageText = "IntoChat Studio"
    alert.informativeText = message
    alert.addButton(withTitle: "OK")
    alert.runModal()
    completionHandler()
  }

  func webView(
    _ webView: WKWebView,
    runJavaScriptConfirmPanelWithMessage message: String,
    initiatedByFrame frame: WKFrameInfo,
    completionHandler: @escaping (Bool) -> Void
  ) {
    let alert = NSAlert()
    alert.messageText = "IntoChat Studio"
    alert.informativeText = message
    alert.addButton(withTitle: "OK")
    alert.addButton(withTitle: "Cancel")
    completionHandler(alert.runModal() == .alertFirstButtonReturn)
  }

  func webView(
    _ webView: WKWebView,
    runJavaScriptTextInputPanelWithPrompt prompt: String,
    defaultText: String?,
    initiatedByFrame frame: WKFrameInfo,
    completionHandler: @escaping (String?) -> Void
  ) {
    let alert = NSAlert()
    alert.messageText = "IntoChat Studio"
    alert.informativeText = prompt
    let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 260, height: 24))
    field.stringValue = defaultText ?? ""
    alert.accessoryView = field
    alert.addButton(withTitle: "OK")
    alert.addButton(withTitle: "Cancel")
    if alert.runModal() == .alertFirstButtonReturn {
      completionHandler(field.stringValue)
    } else {
      completionHandler(nil)
    }
  }
}

private final class MacWebViewFactory: NSObject, FlutterPlatformViewFactory {
  private let messenger: FlutterBinaryMessenger

  init(messenger: FlutterBinaryMessenger) {
    self.messenger = messenger
    super.init()
  }

  func createArgsCodec() -> (any FlutterMessageCodec & NSObjectProtocol)? {
    return FlutterStandardMessageCodec.sharedInstance()
  }

  func create(withViewIdentifier viewId: Int64, arguments args: Any?) -> NSView {
    let dict = args as? [String: Any]
    let initialUrl = dict?["url"] as? String
    return MacWebViewContainer(
      frame: NSRect(x: 0, y: 0, width: 800, height: 600),
      viewId: viewId,
      messenger: messenger,
      initialUrl: initialUrl
    )
  }
}

final class MacWebViewPlugin: NSObject, FlutterPlugin {
  static func register(with registrar: FlutterPluginRegistrar) {
    let factory = MacWebViewFactory(messenger: registrar.messenger)
    registrar.register(factory, withId: "intochat.os/macos_webview")
  }
}
