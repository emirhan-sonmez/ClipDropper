import Foundation
import Testing
@testable import ClipKit

@Suite struct SessionTests {
    let v = Vectors.shared

    func authenticatedSession() throws -> ClientSession {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        _ = try session.receive(v.hex("auth.challengeMessage"))
        _ = try session.receive(Data([0x05]) + v.hex("auth.welcome"))
        return session
    }

    func pcChannel() -> SealedChannel {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        return SealedChannel(sendKey: keys.pcToIphone, receiveKey: keys.iphoneToPC)
    }

    @Test func wrongWelcomeFails() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        _ = try session.receive(v.hex("auth.challengeMessage"))
        var bad = v.hex("auth.welcome")
        bad[bad.startIndex] ^= 0x01
        #expect(throws: ProtocolError.badWelcome) { try session.receive(Data([0x05]) + bad) }
        #expect(session.phase == .closed)
    }

    @Test func shortWelcomeFails() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        _ = try session.receive(v.hex("auth.challengeMessage"))
        #expect(throws: ProtocolError.badWelcome) { try session.receive(Data([0x05]) + v.hex("auth.welcome").prefix(31)) }
    }

    @Test func unknownDeviceAndDenied() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        #expect(try session.receive(Data([0x03])) == [.unknownDevice])
        #expect(session.phase == .idle)
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        _ = try session.receive(v.hex("auth.challengeMessage"))
        #expect(try session.receive(Data([0x06])) == [.denied])
        #expect(session.phase == .closed)
    }

    @Test func plaintextAfterWelcomeIsProtocolError() throws {
        var session = try authenticatedSession()
        #expect(throws: ProtocolError.unexpectedMessage(0x02)) { try session.receive(v.hex("auth.challengeMessage")) }
        #expect(session.phase == .closed)
    }

    @Test func sealedBeforeWelcomeIsProtocolError() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startAuthentication(deviceKey: v.deviceKey)
        let entry = v.list("sealed")[2] as! [String: Any]
        #expect(throws: ProtocolError.unexpectedMessage(0x20)) { try session.receive(Hex.decode(entry["message"] as! String)!) }
    }

    @Test func receivesSealedInnerMessages() throws {
        var session = try authenticatedSession()
        var pc = pcChannel()
        let endpoint = Endpoint(hosts: ["192.168.1.20", "10.0.0.5"], port: 51_234)
        #expect(try session.receive(pc.seal(InnerMessage.endpoint(endpoint).encoded)) == [.received(.endpoint(endpoint))])
        #expect(try session.receive(pc.seal(InnerMessage.ping.encoded)) == [.received(.ping)])
        let reply = try session.seal(.pong)
        var pcReceive = pc
        #expect(try pcReceive.open(reply) == InnerMessage.pong.encoded)
    }

    @Test func replayedCounterIsRejected() throws {
        var session = try authenticatedSession()
        var pc = pcChannel()
        let first = try pc.seal(InnerMessage.ping.encoded)
        _ = try session.receive(first)
        #expect(throws: ProtocolError.replayedCounter) { try session.receive(first) }
        #expect(session.phase == .closed)
    }

    @Test func nonIncreasingCounterIsRejected() throws {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        var channel = SealedChannel(sendKey: keys.iphoneToPC, receiveKey: keys.pcToIphone)
        let five = try SealedChannel.seal(key: keys.pcToIphone, counter: 5, inner: Data([0x04]))
        let four = try SealedChannel.seal(key: keys.pcToIphone, counter: 4, inner: Data([0x04]))
        let zero = try SealedChannel.seal(key: keys.pcToIphone, counter: 0, inner: Data([0x04]))
        _ = try channel.open(five)
        #expect(throws: ProtocolError.replayedCounter) { try channel.open(four) }
        #expect(throws: ProtocolError.replayedCounter) { try channel.open(five) }
        var fresh = SealedChannel(sendKey: keys.iphoneToPC, receiveKey: keys.pcToIphone)
        #expect(throws: ProtocolError.replayedCounter) { try fresh.open(zero) }
    }

    @Test func tamperedTagIsRejected() throws {
        var session = try authenticatedSession()
        var pc = pcChannel()
        var message = try pc.seal(InnerMessage.text("hello").encoded)
        message[message.endIndex - 1] ^= 0x80
        #expect(throws: ProtocolError.authenticationFailed) { try session.receive(message) }
    }

    @Test func tamperedCounterIsRejectedAndDoesNotAdvance() throws {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        var channel = SealedChannel(sendKey: keys.iphoneToPC, receiveKey: keys.pcToIphone)
        var forged = try SealedChannel.seal(key: keys.pcToIphone, counter: 1, inner: Data([0x04]))
        forged[forged.startIndex + 8] = 0x09
        #expect(throws: ProtocolError.authenticationFailed) { try channel.open(forged) }
        #expect(channel.lastReceived == 0)
        let good = try SealedChannel.seal(key: keys.pcToIphone, counter: 1, inner: Data([0x04]))
        #expect(try channel.open(good) == Data([0x04]))
    }

    @Test func wrongDirectionKeyFails() throws {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        let message = try SealedChannel.seal(key: keys.iphoneToPC, counter: 1, inner: Data([0x04]))
        #expect(throws: ProtocolError.authenticationFailed) { try SealedChannel.open(key: keys.pcToIphone, message: message) }
    }

    @Test func sealBeforeAuthenticationThrows() {
        var session = ClientSession(deviceId: v.deviceId)
        #expect(throws: ProtocolError.notAuthenticated) { try session.seal(.ping) }
    }

    @Test func sendCountersStartAtOneAndIncrement() throws {
        var session = try authenticatedSession()
        let a = try session.seal(.ping)
        let b = try session.seal(.pong)
        #expect(a.readUInt64BE(at: 1) == 1)
        #expect(b.readUInt64BE(at: 1) == 2)
    }

    @Test func pairFailReasons() throws {
        for (code, reason) in [(UInt8(1), PairFailReason.noActivePairing), (2, .badProof), (3, .rateLimited), (9, .other(9))] {
            var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
            _ = session.startPairing(invite: v.invite, deviceName: v.deviceName)
            #expect(try session.receive(Data([0x12, code])) == [.pairFailed(reason)])
            #expect(session.phase == .idle)
        }
    }

    @Test func tamperedPairOKFails() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        _ = session.startPairing(invite: v.invite, deviceName: v.deviceName)
        var message = v.hex("pair.pairOkMessage")
        message[message.endIndex - 3] ^= 0x10
        #expect(throws: ProtocolError.authenticationFailed) { try session.receive(message) }
    }

    @Test func pairNameIsTruncatedToSixtyFourBytes() {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        let name = String(repeating: "ğ", count: 40)
        let message = session.startPairing(invite: v.invite, deviceName: name)
        #expect(message.count == 1 + 16 + 16 + 32 + 64)
        #expect(String(data: message.suffix(64), encoding: .utf8) == String(repeating: "ğ", count: 32))
    }

    @Test func emptyAndUnknownMessages() throws {
        var session = ClientSession(deviceId: v.deviceId)
        #expect(throws: ProtocolError.emptyMessage) { try session.receive(Data()) }
        var other = ClientSession(deviceId: v.deviceId)
        _ = other.startAuthentication(deviceKey: v.deviceKey)
        #expect(throws: ProtocolError.unexpectedMessage(0x7F)) { try other.receive(Data([0x7F])) }
    }
}
