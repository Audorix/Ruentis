import Security
import UserNotifications

/// Completes notifications from the push gateway (Phase 126). Apple gets only a number; this helper fetches what the
/// notification says from the person's own server before the iPhone shows it. When it cannot, "New message" stays.
/// The secret is written by src/phoneKey.ts, in the keychain of the app group.
final class NoticeService: UNNotificationServiceExtension, URLSessionTaskDelegate {
  private struct PhoneKey: Decodable {
    let server: String
    let key: String
  }

  private struct Notice: Decodable {
    let title: String
    let body: String
    let url: String
    let tag: String
    let conversationId: String?
    let sequence: Int64?
    let threadRootId: String?
    let unreadTotal: Int?
  }

  private let lock = NSLock()
  private var handler: ((UNNotificationContent) -> Void)?
  private var content: UNMutableNotificationContent?
  private var session: URLSession?

  override func didReceive(_ request: UNNotificationRequest, withContentHandler contentHandler: @escaping (UNNotificationContent) -> Void) {
    guard let data = request.content.userInfo["body"] as? [String: Any], data["server"] is String, let id = data["id"] as? String,
      id.range(of: "^[A-Za-z0-9_-]{8,64}$", options: .regularExpression) != nil,
      let content = request.content.mutableCopy() as? UNMutableNotificationContent
    else {
      contentHandler(request.content) // from a server with its own credentials: already complete
      return
    }

    if Locale.preferredLanguages.first?.hasPrefix("es") == true {
      content.body = "Nuevo mensaje"
    }
    self.content = content
    handler = contentHandler

    guard let phone = Self.phoneKey(), let url = URL(string: "\(phone.server)/api/v1/notifications/phone/\(id)") else {
      finish()
      return
    }
    var ask = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
    ask.setValue("application/json", forHTTPHeaderField: "Accept")
    ask.setValue("Ruentis (iPhone)", forHTTPHeaderField: "User-Agent")
    ask.setValue(phone.key, forHTTPHeaderField: "X-Ruentis-Phone-Key")
    let session = URLSession(configuration: .ephemeral, delegate: self, delegateQueue: nil)
    self.session = session
    session.dataTask(with: ask) { [weak self] data, response, _ in
      guard let self else { return }
      if (response as? HTTPURLResponse)?.statusCode == 200, let data, let notice = try? JSONDecoder().decode(Notice.self, from: data) {
        self.complete(with: notice)
      }
      self.finish()
    }.resume()
  }

  /// The iPhone waits no longer: what is there is shown.
  override func serviceExtensionTimeWillExpire() {
    finish()
  }

  /// The secret goes to the person's server only.
  func urlSession(
    _ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
    completionHandler: @escaping (URLRequest?) -> Void
  ) {
    completionHandler(nil)
  }

  private func complete(with notice: Notice) {
    lock.lock()
    defer { lock.unlock() }
    guard handler != nil, let content else { return }
    var data: [String: Any] = ["url": notice.url, "tag": notice.tag]
    content.title = notice.title
    content.body = notice.body
    content.threadIdentifier = notice.tag
    if let conversationId = notice.conversationId, let sequence = notice.sequence {
      data["conversationId"] = conversationId
      data["sequence"] = sequence
      data["threadRootId"] = notice.threadRootId
      content.categoryIdentifier = "message" // the buttons the app defines (src/notificationActions.ts)
      content.badge = notice.unreadTotal.map { NSNumber(value: $0) }
    }
    content.userInfo["body"] = data // where the app's library looks for it
  }

  /// Shows the notification, once.
  private func finish() {
    lock.lock()
    let show = handler
    handler = nil
    lock.unlock()
    if let show, let content { show(content) }
    session?.finishTasksAndInvalidate()
  }

  private static func phoneKey() -> PhoneKey? {
    let name = Data("ruentis.phonekey".utf8)
    let query: [String: Any] = [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: "ruentis-notice:no-auth", // as expo-secure-store names it
      kSecAttrGeneric as String: name,
      kSecAttrAccount as String: name,
      kSecAttrAccessGroup as String: "group.com.ruentis.app",
      kSecMatchLimit as String: kSecMatchLimitOne,
      kSecReturnData as String: true,
    ]
    var found: CFTypeRef?
    guard SecItemCopyMatching(query as CFDictionary, &found) == errSecSuccess, let data = found as? Data else { return nil }
    return try? JSONDecoder().decode(PhoneKey.self, from: data)
  }
}
