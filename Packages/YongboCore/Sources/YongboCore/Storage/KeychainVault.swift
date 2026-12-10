import Foundation
import Security

public struct SavedLoginCredential: Equatable, Sendable, Codable {
    public let baseURL: String
    public let authMode: ApiAuthMode
    public let username: String
    public let password: String

    public init(baseURL: String, authMode: ApiAuthMode, username: String, password: String) {
        self.baseURL = baseURL
        self.authMode = authMode
        self.username = username
        self.password = password
    }
}

/// 基于 macOS Keychain Services 的安全自动登录凭证保险箱（绝不以明文落盘）。
public enum KeychainVault {
    private static let service = "com.yongbo.oa.macos.autologin"
    private static let account = "default-session"

    @discardableResult
    public static func save(_ credential: SavedLoginCredential) -> Bool {
        guard let data = try? YongboJSON.encoder.encode(credential) else { return false }

        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account
        ]

        SecItemDelete(query as CFDictionary)

        var attributes = query
        attributes[kSecValueData as String] = data
        attributes[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly

        let status = SecItemAdd(attributes as CFDictionary, nil)
        return status == errSecSuccess
    }

    public static func load() -> SavedLoginCredential? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]

        var result: AnyObject?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else {
            return nil
        }
        return try? YongboJSON.decoder.decode(SavedLoginCredential.self, from: data)
    }

    public static func clear() {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account
        ]
        SecItemDelete(query as CFDictionary)
    }
}
