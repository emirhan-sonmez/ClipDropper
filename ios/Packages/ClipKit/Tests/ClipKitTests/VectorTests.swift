import Foundation
import Testing
@testable import ClipKit

@Suite struct VectorTests {
    let v = Vectors.shared

    @Test func pairProof() {
        let proof = Derivation.pairProof(pairSecret: v.pairSecret, pcId: v.pcId, deviceId: v.deviceId, nonceI: v.nonceI)
        #expect(Hex.encode(proof) == v.string("pair.proof"))
    }

    @Test func pairKey() {
        let pk = Derivation.pairKey(pairSecret: v.pairSecret, nonceI: v.nonceI, nonceP: v.nonceP)
        #expect(Hex.encode(pk) == v.string("pair.pairKey"))
    }

    @Test func sealedKeyEncryptAndOpen() throws {
        let pk = v.hex("pair.pairKey")
        let sealed = try Derivation.sealDeviceKey(pairKey: pk, pcId: v.pcId, deviceId: v.deviceId, deviceKey: v.deviceKey)
        #expect(Hex.encode(sealed) == v.string("pair.sealedKey"))
        let opened = try Derivation.openSealedKey(pairKey: pk, pcId: v.pcId, deviceId: v.deviceId, sealedKey: v.hex("pair.sealedKey"))
        #expect(opened == v.deviceKey)
    }

    @Test func pairMessages() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        let pair = session.startPairing(invite: v.invite, deviceName: v.deviceName)
        #expect(Hex.encode(pair) == v.string("pair.pairMessage"))
        let events = try session.receive(v.hex("pair.pairOkMessage"))
        #expect(events == [.paired(deviceKey: v.deviceKey), .send(v.hex("auth.helloMessage"))])
        #expect(session.phase == .awaitingChallenge)
        #expect(Hex.encode(OuterMessage.pairOK(nonceP: v.nonceP, sealedKey: v.hex("pair.sealedKey"))) == v.string("pair.pairOkMessage"))
    }

    @Test func helloAndChallenge() {
        #expect(Hex.encode(OuterMessage.hello(deviceId: v.deviceId, nonceI: v.nonceI)) == v.string("auth.helloMessage"))
        #expect(Hex.encode(OuterMessage.challenge(nonceP: v.nonceP)) == v.string("auth.challengeMessage"))
    }

    @Test func authAndWelcomeMACs() {
        let auth = Derivation.authMAC(deviceKey: v.deviceKey, deviceId: v.deviceId, nonceI: v.nonceI, nonceP: v.nonceP)
        let welcome = Derivation.welcomeMAC(deviceKey: v.deviceKey, deviceId: v.deviceId, nonceI: v.nonceI, nonceP: v.nonceP)
        #expect(Hex.encode(auth) == v.string("auth.auth"))
        #expect(Hex.encode(welcome) == v.string("auth.welcome"))
    }

    @Test func fullAuthenticationFlow() throws {
        var session = ClientSession(deviceId: v.deviceId, nonceSource: v.fixedNonce())
        let hello = session.startAuthentication(deviceKey: v.deviceKey)
        #expect(Hex.encode(hello) == v.string("auth.helloMessage"))
        let challengeEvents = try session.receive(v.hex("auth.challengeMessage"))
        #expect(challengeEvents == [.send(Data([0x04]) + v.hex("auth.auth"))])
        let welcomeEvents = try session.receive(Data([0x05]) + v.hex("auth.welcome"))
        #expect(welcomeEvents == [.authenticated])
        #expect(session.isAuthenticated)
    }

    @Test func sessionKeys() {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        #expect(Hex.encode(keys.iphoneToPC) == v.string("session.kI2P"))
        #expect(Hex.encode(keys.pcToIphone) == v.string("session.kP2I"))
    }

    @Test func authorizationHeader() {
        #expect(HTTPAuth.authorization(deviceId: v.deviceId, deviceKey: v.deviceKey) == v.string("http.authorization"))
    }

    @Test func sealedCases() throws {
        let cases = v.list("sealed")
        #expect(cases.count == 3)
        for item in cases {
            let entry = item as! [String: Any]
            let key = v.hex("session.\(entry["key"] as! String)")
            let counter = UInt64(entry["counter"] as! Int)
            let inner = Hex.decode(entry["inner"] as! String)!
            let message = Hex.decode(entry["message"] as! String)!
            let sealed = try SealedChannel.seal(key: key, counter: counter, inner: inner)
            #expect(sealed == message)
            let opened = try SealedChannel.open(key: key, message: message)
            #expect(opened.counter == counter)
            #expect(opened.inner == inner)
        }
    }

    @Test func sealedViaChannelsMatchVectors() throws {
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        var phone = SealedChannel(sendKey: keys.iphoneToPC, receiveKey: keys.pcToIphone)
        let first = v.list("sealed")[0] as! [String: Any]
        let text = try InnerMessage.decode(Hex.decode(first["inner"] as! String)!)
        #expect(text == .text("Merhaba dünya 👋"))
        #expect(try phone.seal(text.encoded) == Hex.decode(first["message"] as! String)!)
        for index in 1...2 {
            let entry = v.list("sealed")[index] as! [String: Any]
            let inner = try phone.open(Hex.decode(entry["message"] as! String)!)
            #expect(inner == Hex.decode(entry["inner"] as! String)!)
        }
        #expect(phone.lastReceived == 2)
    }

    @Test func offerInnerDecodesAndReencodesExactly() throws {
        let entry = v.list("sealed")[1] as! [String: Any]
        let inner = Hex.decode(entry["inner"] as! String)!
        guard case .offer(let offer) = try InnerMessage.decode(inner) else {
            Issue.record("expected offer")
            return
        }
        #expect(offer.kind == .image)
        #expect(offer.name == "Screenshot 2026-12-08.png")
        #expect(offer.mime == "image/png")
        #expect(offer.size == 123_456)
        #expect(offer.id.hex == "fa2c8cc4f28176bbeed4b736df569a34")
        #expect(InnerMessage.offer(offer).encoded == inner)
        let ping = v.list("sealed")[2] as! [String: Any]
        #expect(try InnerMessage.decode(Hex.decode(ping["inner"] as! String)!) == .ping)
    }

    @Test func fragmentation() throws {
        let mtu = Int(v.root["fragmentation"].flatMap { ($0 as! [String: Any])["mtu"] as? Int }!)
        let chunk = Int(v.root["fragmentation"].flatMap { ($0 as! [String: Any])["chunk"] as? Int }!)
        #expect(Framing.chunkSize(mtu: mtu) == chunk)
        #expect(chunk == 181)
        let message = v.hex("fragmentation.message")
        let expected = v.list("fragmentation.fragments").map { Hex.decode($0 as! String)! }
        let fragments = Framing.fragments(of: message, chunkSize: chunk)
        #expect(fragments == expected)
        var reassembler = Reassembler()
        var output: [Data] = []
        for fragment in fragments {
            if let complete = try reassembler.append(fragment) {
                output.append(complete)
            }
        }
        #expect(output == [message])
        let keys = Derivation.sessionKeys(deviceKey: v.deviceKey, nonceI: v.nonceI, nonceP: v.nonceP)
        let opened = try SealedChannel.open(key: keys.pcToIphone, message: message)
        #expect(opened.counter == 3)
        #expect(opened.inner == Data([0x01]) + Data(String(repeating: "x", count: 600).utf8))
    }

    @Test func qrParsesVector() throws {
        let invite = try PairingInvite.parse(v.string("qr"))
        #expect(invite == v.invite)
        #expect(invite.url == v.string("qr"))
    }
}
