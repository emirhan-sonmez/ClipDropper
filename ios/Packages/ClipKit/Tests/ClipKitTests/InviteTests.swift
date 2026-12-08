import Foundation
import Testing
@testable import ClipKit

@Suite struct InviteTests {
    let v = Vectors.shared

    func url(replacing name: String, with value: String?) -> String {
        var parts = v.string("qr").components(separatedBy: "?")[1].components(separatedBy: "&")
        parts.removeAll { $0.hasPrefix("\(name)=") }
        if let value { parts.append("\(name)=\(value)") }
        return "clipdropper://pair?" + parts.joined(separator: "&")
    }

    @Test func missingFields() {
        for name in ["v", "pc", "n", "s", "fp"] {
            #expect(throws: InviteError.missingField(name)) { try PairingInvite.parse(url(replacing: name, with: nil)) }
            #expect(throws: InviteError.missingField(name)) { try PairingInvite.parse(url(replacing: name, with: "")) }
        }
    }

    @Test func wrongVersion() {
        #expect(throws: InviteError.unsupportedVersion) { try PairingInvite.parse(url(replacing: "v", with: "1")) }
    }

    @Test func invalidFields() {
        #expect(throws: InviteError.invalidField("pc")) { try PairingInvite.parse(url(replacing: "pc", with: "007e")) }
        #expect(throws: InviteError.invalidField("pc")) { try PairingInvite.parse(url(replacing: "pc", with: String(repeating: "g", count: 32))) }
        #expect(throws: InviteError.invalidField("s")) { try PairingInvite.parse(url(replacing: "s", with: "Zo0dyuNx")) }
        #expect(throws: InviteError.invalidField("s")) { try PairingInvite.parse(url(replacing: "s", with: "Zo0dyuNxZ1KjwA1XjueuJyfxnLDcCBw0guM6fBg3XA8=")) }
        #expect(throws: InviteError.invalidField("fp")) { try PairingInvite.parse(url(replacing: "fp", with: "YDk0FVAwifPc1dJeOIJSkepi0UpLV1au6Qjb1Vn8EE")) }
        #expect(throws: InviteError.invalidField("n")) { try PairingInvite.parse(url(replacing: "n", with: String(repeating: "A", count: 65))) }
        #expect(throws: InviteError.invalidField("n")) { try PairingInvite.parse(url(replacing: "n", with: "%20%20")) }
    }

    @Test func duplicateFieldRejected() {
        #expect(throws: InviteError.invalidField("pc")) { try PairingInvite.parse(v.string("qr") + "&pc=007e610fc6028a01594cb72f85ab63db") }
    }

    @Test func notClipDropper() {
        #expect(throws: InviteError.notClipDropperURL) { try PairingInvite.parse("https://example.com/pair?v=2") }
        #expect(throws: InviteError.notClipDropperURL) { try PairingInvite.parse("clipdropper://open?v=2") }
        #expect(throws: InviteError.notClipDropperURL) { try PairingInvite.parse("hello world") }
    }

    @Test func percentEncodedNameRoundTrips() throws {
        let invite = try PairingInvite.parse(url(replacing: "n", with: "Emir%27s%20PC%20%C3%A7"))
        #expect(invite.pcName == "Emir's PC ç")
        #expect(try PairingInvite.parse(invite.url) == invite)
    }

    @Test func uppercaseHexAndScheme() throws {
        let upper = url(replacing: "pc", with: "007E610FC6028A01594CB72F85AB63DB").replacingOccurrences(of: "clipdropper://", with: "ClipDropper://")
        #expect(try PairingInvite.parse(upper).pcId == v.pcId)
    }
}
