import Foundation
import CryptoKit

// Keep storage and Keychain access in the host. Authenticate the namespace
// too, so one store cannot accidentally be substituted for a different one.
@objc(EESealer)
final class EESealer: NSObject {
    @objc(seal:key:area:)
    static func seal(_ data: Data, key: Data, area: String) -> Data? {
        guard key.count == 32 else { return nil }
        let box = try? AES.GCM.seal(data, using: SymmetricKey(data: key),
                                   authenticating: Data(area.utf8))
        return box?.combined
    }

    @objc(open:key:area:)
    static func open(_ data: Data, key: Data, area: String) -> Data? {
        guard key.count == 32, let box = try? AES.GCM.SealedBox(combined: data) else { return nil }
        return try? AES.GCM.open(box, using: SymmetricKey(data: key),
                                 authenticating: Data(area.utf8))
    }
}
