import Cocoa
import CryptoKit
import Darwin
import Foundation
import Security

/// Native Swift supervisor for `IntoChat.OS.Kernel` inside `IntoChat OS.app`:
/// - Acquires `~/.intochat/run/kernel.lock` (`0700` `~/.intochat`) via `flock(LOCK_EX | LOCK_NB)`.
/// - Provisions/loads the 32-byte master key in macOS Login Keychain (`io.intochat.os.masterkey`,
///   `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`).
/// - Writes a one-time `0600` `KernelBootManifest` JSON (`kernel.manifest.json`) zeroized by `IntoChat.OS.Kernel`.
/// - Launches `Contents/Resources/runtime/os/IntoChat.OS.Kernel` concurrently with Flutter startup (`< 1.5 s` cold boot).
/// - Supervises clean journal-flushed shutdown via `POST /runtime/shutdown` on explicit Quit (`⌘Q`).
final class KernelSupervisor {
  static let shared = KernelSupervisor()

  static let keychainService = "io.intochat.os.masterkey"
  static let keychainAccount = "master-root-v1"
  static let defaultPort = 5080

  private let queue = DispatchQueue(label: "io.intochat.os.kernel-supervisor", qos: .userInitiated)
  private var lockFileDescriptor: Int32 = -1
  private var kernelProcess: Process?
  private var isShuttingDown = false
  private(set) var kernelPort: Int = KernelSupervisor.defaultPort
  private(set) var presenceToken: String = ""

  var kernelBaseURL: URL {
    URL(string: "http://127.0.0.1:\(kernelPort)")!
  }

  var homeDirectoryURL: URL {
    if let configured = ProcessInfo.processInfo.environment["IntoChatOS__Home"],
       !configured.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
      return URL(fileURLWithPath: (configured as NSString).expandingTildeInPath, isDirectory: true)
    }
    return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".intochat", isDirectory: true)
  }

  private init() {
    if let rawPort = ProcessInfo.processInfo.environment["INTOCHATOS_DESKTOP_PORT"],
       let parsed = Int(rawPort), parsed > 0 && parsed < 65536 {
      kernelPort = parsed
    }
  }

  /// Resolves the UI base and presence token synchronously (< 5 ms) so Flutter `INTOCHATOS_UI_BASE`
  /// and `INTOCHAT_PRESENCE_TOKEN` environment variables are ready before `FlutterViewController` initializes,
  /// while `IntoChat.OS.Kernel` launches concurrently in the background.
  func bootstrapConcurrently() {
    if ProcessInfo.processInfo.environment["INTOCHATOS_UI_BASE"] != nil {
      // External launcher (e.g. `intochat.cs local` / Aspire) already owns the Kernel.
      return
    }

    do {
      let home = homeDirectoryURL
      let runDir = home.appendingPathComponent("run", isDirectory: true)
      let logsDir = home.appendingPathComponent("logs", isDirectory: true)
      let secretsDir = home.appendingPathComponent("secrets", isDirectory: true)

      try ensureSecureDirectory(home)
      try ensureSecureDirectory(runDir)
      try ensureSecureDirectory(logsDir)
      try ensureSecureDirectory(secretsDir)

      let presenceURL = runDir.appendingPathComponent("presence", isDirectory: false)
      let token = try loadOrCreatePresenceToken(at: presenceURL)
      self.presenceToken = token

      setenv("INTOCHATOS_UI_BASE", kernelBaseURL.absoluteString, 1)
      setenv("INTOCHAT_PRESENCE_TOKEN", token, 1)

      let lockAcquired = acquireExclusiveKernelLock(in: runDir)
      guard lockAcquired else {
        NSLog("[IntoChatOS] Existing kernel.lock holder detected; attaching Flutter shell to running Kernel on port %d.", kernelPort)
        return
      }

      queue.async { [weak self] in
        self?.launchBundledKernel(home: home, runDir: runDir, logsDir: logsDir, presenceURL: presenceURL, presenceToken: token)
      }
    } catch {
      NSLog("[IntoChatOS] KernelSupervisor bootstrap failed: %@", String(describing: error))
    }
  }

  func requestGracefulShutdownAndWait(timeout: TimeInterval = 5.0) {
    isShuttingDown = true
    guard let proc = kernelProcess else {
      releaseKernelLock()
      return
    }

    if proc.isRunning && !presenceToken.isEmpty {
      let semaphore = DispatchSemaphore(value: 0)
      var request = URLRequest(url: kernelBaseURL.appendingPathComponent("runtime/shutdown"))
      request.httpMethod = "POST"
      request.timeoutInterval = 2.0
      request.setValue(presenceToken, forHTTPHeaderField: "X-IntoChat-Presence")

      URLSession.shared.dataTask(with: request) { _, _, _ in
        semaphore.signal()
      }.resume()
      _ = semaphore.wait(timeout: .now() + 2.0)
    }

    let deadline = Date().addingTimeInterval(timeout)
    while proc.isRunning && Date() < deadline {
      Thread.sleep(forTimeInterval: 0.05)
    }

    if proc.isRunning {
      proc.terminate()
    }

    kernelProcess = nil
    releaseKernelLock()
  }

  func triggerPinVaultGuiUnlock() {
    guard let pinVaultURL = resolveBundledRuntimeBinary(named: "pin-vault") else {
      NSLog("[IntoChatOS] Bundled pin-vault binary not found.")
      return
    }

    let proc = Process()
    proc.executableURL = pinVaultURL
    proc.arguments = ["unlock", "--gui"]
    var env = ProcessInfo.processInfo.environment
    env["PIN_VAULT_KEYCHAIN_SERVICE"] = "io.intochat.os.pinvault"
    proc.environment = env
    try? proc.run()
  }

  func resolveBundledRuntimeBinary(named binaryName: String) -> URL? {
    if let resourceURL = Bundle.main.resourceURL {
      let candidate = resourceURL
        .appendingPathComponent("runtime", isDirectory: true)
        .appendingPathComponent("bin", isDirectory: true)
        .appendingPathComponent(binaryName, isDirectory: false)
      if FileManager.default.isExecutableFile(atPath: candidate.path) {
        return candidate
      }
    }

    for fallback in ["/Applications/PinVault.app/Contents/MacOS/\(binaryName)",
                     "/opt/homebrew/bin/\(binaryName)",
                     "/usr/local/bin/\(binaryName)"] {
      if FileManager.default.isExecutableFile(atPath: fallback) {
        return URL(fileURLWithPath: fallback)
      }
    }
    return nil
  }

  // MARK: - Private Implementation

  private func launchBundledKernel(home: URL, runDir: URL, logsDir: URL, presenceURL: URL, presenceToken: String) {
    guard let resourceURL = Bundle.main.resourceURL else { return }
    let kernelExe = resourceURL
      .appendingPathComponent("runtime", isDirectory: true)
      .appendingPathComponent("os", isDirectory: true)
      .appendingPathComponent("IntoChat.OS.Kernel", isDirectory: false)

    guard FileManager.default.isExecutableFile(atPath: kernelExe.path) else {
      NSLog("[IntoChatOS] Bundled Kernel binary not present at %@ (dev mode).", kernelExe.path)
      return
    }

    do {
      let masterKeyBytes = try loadOrProvisionMasterKeyFromKeychain()
      let masterKeyBase64 = masterKeyBytes.base64EncodedString()
      let tokenSecretData = decodeBase64Url(presenceToken) ?? Data(presenceToken.utf8)
      let tokenHashHex = SHA256.hash(data: tokenSecretData).map { String(format: "%02x", $0) }.joined()
      let allowLan = readAllowLanSetting(runDir: runDir)

      let manifestURL = runDir.appendingPathComponent("kernel.manifest.json", isDirectory: false)
      let manifestPayload: [String: Any] = [
        "homeDirectory": home.path,
        "masterKey": masterKeyBase64,
        "presenceTokenFile": presenceURL.path,
        "presenceTokenHash": tokenHashHex,
        "port": kernelPort,
        "allowLanMobile": allowLan
      ]
      let jsonData = try JSONSerialization.data(withJSONObject: manifestPayload, options: [.prettyPrinted, .sortedKeys])
      try writeSecureOwnerFile(at: manifestURL, data: jsonData)

      let logFileURL = logsDir.appendingPathComponent("kernel.log", isDirectory: false)
      if !FileManager.default.fileExists(atPath: logFileURL.path) {
        FileManager.default.createFile(atPath: logFileURL.path, contents: nil, attributes: [.posixPermissions: 0o600])
      }
      let logHandle = try? FileHandle(forWritingTo: logFileURL)
      logHandle?.seekToEndOfFile()

      let proc = Process()
      proc.executableURL = kernelExe
      proc.currentDirectoryURL = kernelExe.deletingLastPathComponent()
      proc.arguments = ["--manifest=\(manifestURL.path)"]
      proc.environment = buildScrubbedKernelEnvironment(allowLan: allowLan, resourceURL: resourceURL)
      if let handle = logHandle {
        proc.standardOutput = handle
        proc.standardError = handle
      }

      proc.terminationHandler = { [weak self] exited in
        guard let self = self, !self.isShuttingDown else { return }
        NSLog("[IntoChatOS] IntoChat.OS.Kernel exited unexpectedly with status %d.", exited.terminationStatus)
      }

      try proc.run()
      self.kernelProcess = proc
      NSLog("[IntoChatOS] Launched IntoChat.OS.Kernel (PID %d) on port %d.", proc.processIdentifier, kernelPort)
    } catch {
      NSLog("[IntoChatOS] Failed to launch IntoChat.OS.Kernel: %@", String(describing: error))
    }
  }

  private func buildScrubbedKernelEnvironment(allowLan: Bool, resourceURL: URL) -> [String: String] {
    let runtimeBin = resourceURL.appendingPathComponent("runtime/bin", isDirectory: true).path
    let unitHostDir = resourceURL.appendingPathComponent("runtime/unithost", isDirectory: true).path
    let existingPath = ProcessInfo.processInfo.environment["PATH"] ?? "/usr/bin:/bin:/usr/sbin:/sbin"

    var env: [String: String] = [
      "HOME": FileManager.default.homeDirectoryForCurrentUser.path,
      "PATH": "\(runtimeBin):\(unitHostDir):/opt/homebrew/bin:/usr/local/bin:\(existingPath)",
      "ASPNETCORE_ENVIRONMENT": "Production",
      "DOTNET_NOLOGO": "1",
      "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
      "IntoChatOS__Authority__Identity__Posture": allowLan ? "Paired" : "Open",
      "PIN_VAULT_KEYCHAIN_SERVICE": "io.intochat.os.pinvault"
    ]

    if let lang = ProcessInfo.processInfo.environment["LANG"] {
      env["LANG"] = lang
    }
    return env
  }

  private func acquireExclusiveKernelLock(in runDir: URL) -> Bool {
    let lockPath = runDir.appendingPathComponent("kernel.lock", isDirectory: false).path
    let fd = open(lockPath, O_CREAT | O_RDWR, S_IRUSR | S_IWUSR)
    guard fd >= 0 else { return false }

    if flock(fd, LOCK_EX | LOCK_NB) != 0 {
      close(fd)
      return false
    }

    let pidLine = "\(ProcessInfo.processInfo.processIdentifier)\n"
    _ = ftruncate(fd, 0)
    pidLine.withCString { ptr in
      _ = write(fd, ptr, strlen(ptr))
    }
    lockFileDescriptor = fd
    return true
  }

  private func releaseKernelLock() {
    guard lockFileDescriptor >= 0 else { return }
    _ = flock(lockFileDescriptor, LOCK_UN)
    close(lockFileDescriptor)
    lockFileDescriptor = -1
  }

  private func loadOrProvisionMasterKeyFromKeychain() throws -> Data {
    let query: [String: Any] = [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: Self.keychainService,
      kSecAttrAccount as String: Self.keychainAccount,
      kSecReturnData as String: true,
      kSecMatchLimit as String: kSecMatchLimitOne
    ]

    var item: CFTypeRef?
    let status = SecItemCopyMatching(query as CFDictionary, &item)
    if status == errSecSuccess, let existing = item as? Data, existing.count == 32 {
      return existing
    }

    if status != errSecItemNotFound && status != errSecSuccess {
      throw NSError(domain: NSOSStatusErrorDomain, code: Int(status), userInfo: [
        NSLocalizedDescriptionKey: "SecItemCopyMatching failed for \(Self.keychainService) (\(status))."
      ])
    }

    var generated = Data(count: 32)
    let rngStatus = generated.withUnsafeMutableBytes { rawPtr -> Int32 in
      guard let base = rawPtr.baseAddress else { return errSecAllocate }
      return SecRandomCopyBytes(kSecRandomDefault, 32, base)
    }
    guard rngStatus == errSecSuccess else {
      throw NSError(domain: NSOSStatusErrorDomain, code: Int(rngStatus))
    }

    let addQuery: [String: Any] = [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: Self.keychainService,
      kSecAttrAccount as String: Self.keychainAccount,
      kSecValueData as String: generated,
      kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
    ]

    let addStatus = SecItemAdd(addQuery as CFDictionary, nil)
    if addStatus == errSecDuplicateItem {
      var raced: CFTypeRef?
      if SecItemCopyMatching(query as CFDictionary, &raced) == errSecSuccess,
         let racedData = raced as? Data, racedData.count == 32 {
        return racedData
      }
    } else if addStatus != errSecSuccess {
      throw NSError(domain: NSOSStatusErrorDomain, code: Int(addStatus), userInfo: [
        NSLocalizedDescriptionKey: "SecItemAdd failed for \(Self.keychainService) (\(addStatus))."
      ])
    }

    return generated
  }

  private func loadOrCreatePresenceToken(at url: URL) throws -> String {
    if let existingData = try? Data(contentsOf: url),
       let text = String(data: existingData, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines),
       text.count >= 32 {
      return text
    }

    var randomBytes = Data(count: 32)
    _ = randomBytes.withUnsafeMutableBytes { ptr in
      SecRandomCopyBytes(kSecRandomDefault, 32, ptr.baseAddress!)
    }
    let token = base64UrlEncode(randomBytes)
    try writeSecureOwnerFile(at: url, data: Data(token.utf8))
    return token
  }

  private func readAllowLanSetting(runDir: URL) -> Bool {
    if let raw = ProcessInfo.processInfo.environment["INTOCHATOS_ALLOW_LAN"] {
      return raw.caseInsensitiveCompare("true") == .orderedSame
    }
    let settingsURL = runDir.appendingPathComponent("desktop.network.json", isDirectory: false)
    guard let data = try? Data(contentsOf: settingsURL),
          let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
          let allow = obj["allowLanMobile"] as? Bool else {
      return false
    }
    return allow
  }

  private func ensureSecureDirectory(_ url: URL) throws {
    try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true, attributes: [
      .posixPermissions: 0o700
    ])
    _ = chmod(url.path, S_IRWXU)
  }

  private func writeSecureOwnerFile(at url: URL, data: Data) throws {
    let tempURL = url.deletingLastPathComponent().appendingPathComponent(".\(url.lastPathComponent).\(UUID().uuidString).tmp")
    let fd = open(tempURL.path, O_CREAT | O_WRONLY | O_TRUNC, S_IRUSR | S_IWUSR)
    guard fd >= 0 else {
      throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno))
    }
    defer {
      if fd >= 0 { close(fd) }
    }
    try data.withUnsafeBytes { rawBuffer in
      guard let base = rawBuffer.baseAddress else { return }
      var written = 0
      while written < data.count {
        let n = write(fd, base.advanced(by: written), data.count - written)
        if n < 0 {
          throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno))
        }
        written += n
      }
    }
    _ = fsync(fd)
    _ = fchmod(fd, S_IRUSR | S_IWUSR)

    if FileManager.default.fileExists(atPath: url.path) {
      _ = try FileManager.default.replaceItemAt(url, withItemAt: tempURL)
    } else {
      try FileManager.default.moveItem(at: tempURL, to: url)
    }
    _ = chmod(url.path, S_IRUSR | S_IWUSR)
  }

  private func base64UrlEncode(_ data: Data) -> String {
    data.base64EncodedString()
      .replacingOccurrences(of: "+", with: "-")
      .replacingOccurrences(of: "/", with: "_")
      .replacingOccurrences(of: "=", with: "")
  }

  private func decodeBase64Url(_ text: String) -> Data? {
    var base64 = text
      .replacingOccurrences(of: "-", with: "+")
      .replacingOccurrences(of: "_", with: "/")
    let remainder = base64.count % 4
    if remainder == 2 {
      base64 += "=="
    } else if remainder == 3 {
      base64 += "="
    } else if remainder == 1 {
      return nil
    }
    return Data(base64Encoded: base64)
  }
}
