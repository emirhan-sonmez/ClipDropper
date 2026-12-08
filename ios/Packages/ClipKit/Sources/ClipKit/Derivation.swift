import Foundation

public struct SessionKeys: Equatable, Sendable {
    public let iphoneToPC: Data
    public let pcToIphone: Data
}

public enum Derivation {
    static let pairLabel = Data("CD2-PAIR".utf8)
    static let pairKeyLabel = Data("CD2-PAIR-KEY".utf8)
    static let pairOKLabel = Data("CD2-PAIR-OK".utf8)
    static let authLabel = Data("CD2-AUTH".utf8)
    static let welcomeLabel = Data("CD2-WELCOME".utf8)
    static let sessionLabel = Data("CD2-SESSION".utf8)
    static let httpLabel = Data("CD2-HTTP".utf8)
    static let zeroNonce = Data(count: 12)

    public static func pairProof(pairSecret: Data, pcId: Data, deviceId: Data, nonceI: Data) -> Data {
        CD2Crypto.hmac(key: pairSecret, pairLabel, pcId, deviceId, nonceI)
    }

    public static func pairKey(pairSecret: Data, nonceI: Data, nonceP: Data) -> Data {
        CD2Crypto.hkdf(ikm: pairSecret, salt: nonceI + nonceP, info: pairKeyLabel, length: 32)
    }

    public static func sealDeviceKey(pairKey: Data, pcId: Data, deviceId: Data, deviceKey: Data) throws -> Data {
        try CD2Crypto.seal(key: pairKey, nonce: zeroNonce, aad: pairOKLabel + pcId + deviceId, plaintext: deviceKey)
    }

    public static func openSealedKey(pairKey: Data, pcId: Data, deviceId: Data, sealedKey: Data) throws -> Data {
        let key = try CD2Crypto.open(key: pairKey, nonce: zeroNonce, aad: pairOKLabel + pcId + deviceId, sealed: sealedKey)
        guard key.count == 32 else { throw ProtocolError.malformed("deviceKey") }
        return key
    }

    public static func authMAC(deviceKey: Data, deviceId: Data, nonceI: Data, nonceP: Data) -> Data {
        CD2Crypto.hmac(key: deviceKey, authLabel, deviceId, nonceI, nonceP)
    }

    public static func welcomeMAC(deviceKey: Data, deviceId: Data, nonceI: Data, nonceP: Data) -> Data {
        CD2Crypto.hmac(key: deviceKey, welcomeLabel, deviceId, nonceI, nonceP)
    }

    public static func sessionKeys(deviceKey: Data, nonceI: Data, nonceP: Data) -> SessionKeys {
        let okm = CD2Crypto.hkdf(ikm: deviceKey, salt: nonceI + nonceP, info: sessionLabel, length: 64)
        return SessionKeys(iphoneToPC: okm.slice(0, 32), pcToIphone: okm.slice(32, 32))
    }

    public static func httpToken(deviceKey: Data, deviceId: Data) -> Data {
        CD2Crypto.hmac(key: deviceKey, httpLabel, deviceId)
    }
}

public enum HTTPAuth {
    public static func authorization(deviceId: Data, deviceKey: Data) -> String {
        "CD2 \(Hex.encode(deviceId)) \(Base64URL.encode(Derivation.httpToken(deviceKey: deviceKey, deviceId: deviceId)))"
    }
}

public struct SealedChannel: Sendable {
    public static let overhead = 1 + 8 + 16
    public let sendKey: Data
    public let receiveKey: Data
    public private(set) var sendCounter: UInt64 = 0
    public private(set) var lastReceived: UInt64 = 0

    public init(sendKey: Data, receiveKey: Data) {
        self.sendKey = sendKey
        self.receiveKey = receiveKey
    }

    public static func seal(key: Data, counter: UInt64, inner: Data) throws -> Data {
        let counterBytes = Data(bigEndian: counter)
        let header = Data([MessageType.sealed.rawValue]) + counterBytes
        let body = try CD2Crypto.seal(key: key, nonce: Data(count: 4) + counterBytes, aad: header, plaintext: inner)
        return header + body
    }

    public static func open(key: Data, message: Data) throws -> (counter: UInt64, inner: Data) {
        guard message.count >= overhead + 1, message.first == MessageType.sealed.rawValue else {
            throw ProtocolError.malformed("sealed")
        }
        let counterBytes = message.slice(1, 8)
        let counter = message.readUInt64BE(at: 1)
        let inner = try CD2Crypto.open(
            key: key,
            nonce: Data(count: 4) + counterBytes,
            aad: Data([MessageType.sealed.rawValue]) + counterBytes,
            sealed: message.tail(from: 9)
        )
        return (counter, inner)
    }

    public mutating func seal(_ inner: Data) throws -> Data {
        guard sendCounter < UInt64.max else { throw ProtocolError.invalidState }
        sendCounter += 1
        return try Self.seal(key: sendKey, counter: sendCounter, inner: inner)
    }

    public mutating func open(_ message: Data) throws -> Data {
        guard message.count >= Self.overhead + 1, message.first == MessageType.sealed.rawValue else {
            throw ProtocolError.malformed("sealed")
        }
        let counter = message.readUInt64BE(at: 1)
        guard counter > lastReceived else { throw ProtocolError.replayedCounter }
        let opened = try Self.open(key: receiveKey, message: message)
        lastReceived = opened.counter
        return opened.inner
    }
}
