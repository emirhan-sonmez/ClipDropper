import Foundation

public enum ProtocolError: Error, Equatable, Sendable {
    case emptyFragment
    case badFragmentFlag(UInt8)
    case messageTooLarge
    case emptyMessage
    case unexpectedMessage(UInt8)
    case malformed(String)
    case authenticationFailed
    case badWelcome
    case replayedCounter
    case notAuthenticated
    case invalidState
}

public enum InviteError: Error, Equatable, Sendable {
    case notClipDropperURL
    case unsupportedVersion
    case missingField(String)
    case invalidField(String)
}

public enum BlobError: Error, Equatable, Sendable {
    case tooLarge
    case unexpectedID
    case badOffset
    case overflow
    case sizeMismatch
    case hashMismatch
    case writeFailed
}
