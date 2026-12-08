import Foundation

public enum SessionEvent: Equatable, Sendable {
    case send(Data)
    case paired(deviceKey: Data)
    case authenticated
    case unknownDevice
    case denied
    case pairFailed(PairFailReason)
    case received(InnerMessage)
}

public enum SessionPhase: Equatable, Sendable {
    case idle
    case awaitingChallenge
    case awaitingWelcome
    case awaitingPairResult
    case authenticated
    case closed
}

public struct ClientSession: Sendable {
    private enum State: Sendable {
        case idle
        case hello(deviceKey: Data, nonceI: Data)
        case auth(deviceKey: Data, nonceI: Data, nonceP: Data)
        case pair(invite: PairingInvite, nonceI: Data)
        case authenticated(SealedChannel)
        case closed
    }

    public let deviceId: Data
    private let nonceSource: @Sendable () -> Data
    private var state: State = .idle

    public init(deviceId: Data, nonceSource: @escaping @Sendable () -> Data = { SecureRandom.bytes(OuterMessage.nonceLength) }) {
        precondition(deviceId.count == OuterMessage.idLength)
        self.deviceId = deviceId
        self.nonceSource = nonceSource
    }

    public var phase: SessionPhase {
        switch state {
        case .idle: return .idle
        case .hello: return .awaitingChallenge
        case .auth: return .awaitingWelcome
        case .pair: return .awaitingPairResult
        case .authenticated: return .authenticated
        case .closed: return .closed
        }
    }

    public var isAuthenticated: Bool { phase == .authenticated }

    public mutating func startAuthentication(deviceKey: Data) -> Data {
        let nonceI = nonceSource()
        state = .hello(deviceKey: deviceKey, nonceI: nonceI)
        return OuterMessage.hello(deviceId: deviceId, nonceI: nonceI)
    }

    public mutating func startPairing(invite: PairingInvite, deviceName: String) -> Data {
        let nonceI = nonceSource()
        state = .pair(invite: invite, nonceI: nonceI)
        let proof = Derivation.pairProof(pairSecret: invite.pairSecret, pcId: invite.pcId, deviceId: deviceId, nonceI: nonceI)
        return OuterMessage.pair(deviceId: deviceId, nonceI: nonceI, proof: proof, deviceName: deviceName)
    }

    public mutating func close() {
        state = .closed
    }

    public mutating func seal(_ inner: InnerMessage) throws -> Data {
        guard case .authenticated(var channel) = state else { throw ProtocolError.notAuthenticated }
        let message = try channel.seal(inner.encoded)
        state = .authenticated(channel)
        return message
    }

    public mutating func receive(_ message: Data) throws -> [SessionEvent] {
        do {
            return try handle(message)
        } catch {
            state = .closed
            throw error
        }
    }

    private mutating func handle(_ message: Data) throws -> [SessionEvent] {
        guard let typeByte = message.first else { throw ProtocolError.emptyMessage }
        let body = message.tail(from: 1)
        let type = MessageType(rawValue: typeByte)
        switch (state, type) {
        case (.authenticated(var channel), .sealed?):
            let inner = try channel.open(message)
            state = .authenticated(channel)
            return [.received(try InnerMessage.decode(inner))]

        case (.hello(let deviceKey, let nonceI), .challenge?):
            guard body.count == OuterMessage.nonceLength else { throw ProtocolError.malformed("challenge") }
            let mac = Derivation.authMAC(deviceKey: deviceKey, deviceId: deviceId, nonceI: nonceI, nonceP: body)
            state = .auth(deviceKey: deviceKey, nonceI: nonceI, nonceP: body)
            return [.send(OuterMessage.auth(mac: mac))]

        case (.hello, .unknownDevice?):
            guard body.isEmpty else { throw ProtocolError.malformed("unknownDevice") }
            state = .idle
            return [.unknownDevice]

        case (.hello, .denied?), (.auth, .denied?):
            state = .closed
            return [.denied]

        case (.auth(let deviceKey, let nonceI, let nonceP), .welcome?):
            let expected = Derivation.welcomeMAC(deviceKey: deviceKey, deviceId: deviceId, nonceI: nonceI, nonceP: nonceP)
            guard body.count == OuterMessage.macLength, ConstantTime.equals(body, expected) else {
                throw ProtocolError.badWelcome
            }
            let keys = Derivation.sessionKeys(deviceKey: deviceKey, nonceI: nonceI, nonceP: nonceP)
            state = .authenticated(SealedChannel(sendKey: keys.iphoneToPC, receiveKey: keys.pcToIphone))
            return [.authenticated]

        case (.pair(let invite, let nonceI), .pairOK?):
            guard body.count == OuterMessage.nonceLength + OuterMessage.sealedKeyLength else {
                throw ProtocolError.malformed("pairOK")
            }
            let nonceP = body.slice(0, OuterMessage.nonceLength)
            let sealedKey = body.tail(from: OuterMessage.nonceLength)
            let pk = Derivation.pairKey(pairSecret: invite.pairSecret, nonceI: nonceI, nonceP: nonceP)
            let deviceKey = try Derivation.openSealedKey(pairKey: pk, pcId: invite.pcId, deviceId: deviceId, sealedKey: sealedKey)
            let hello = startAuthentication(deviceKey: deviceKey)
            return [.paired(deviceKey: deviceKey), .send(hello)]

        case (.pair, .pairFail?):
            guard body.count == 1 else { throw ProtocolError.malformed("pairFail") }
            state = .idle
            return [.pairFailed(PairFailReason(code: body[body.startIndex]))]

        default:
            throw ProtocolError.unexpectedMessage(typeByte)
        }
    }
}
