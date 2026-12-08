import Foundation
import Security
import ClipKit

enum LANError: Error, Sendable {
    case unreachable
    case status(Int)
    case pinMismatch
    case badResponse
    case hashMismatch
}

struct LANTarget: Sendable, Hashable {
    let pcId: Data
    let hosts: [String]
    let port: Int
    let certFp: Data
    let authorization: String

    func url(host: String, path: String, query: [URLQueryItem] = []) -> URL? {
        var components = URLComponents()
        components.scheme = "https"
        components.host = host.contains(":") ? "[\(host)]" : host
        components.port = port
        components.percentEncodedPath = path
        if !query.isEmpty {
            components.percentEncodedQueryItems = query.map {
                URLQueryItem(name: $0.name, value: $0.value.map(LANTarget.encode))
            }
        }
        return components.url
    }

    static func encode(_ value: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? ""
    }
}

struct PinnedResponse: Sendable {
    let status: Int
    let headers: [String: String]
    let body: Data
}

final class PinnedRequest: NSObject, URLSessionDataDelegate, URLSessionDownloadDelegate, @unchecked Sendable {
    enum Body: Sendable {
        case none
        case file(URL)
    }

    private let certFp: Data
    private let progress: (@Sendable (Int64, Int64) -> Void)?
    private let destination: URL?
    private let lock = NSLock()
    private var continuation: CheckedContinuation<PinnedResponse, Error>?
    private var body = Data()
    private var pinFailed = false
    private var moveError: Error?

    init(certFp: Data, destination: URL? = nil, progress: (@Sendable (Int64, Int64) -> Void)? = nil) {
        self.certFp = certFp
        self.destination = destination
        self.progress = progress
    }

    static func configuration(timeout: TimeInterval) -> URLSessionConfiguration {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = timeout
        config.timeoutIntervalForResource = 60 * 60 * 6
        config.waitsForConnectivity = false
        config.urlCache = nil
        config.httpCookieStorage = nil
        config.httpShouldSetCookies = false
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        config.tlsMinimumSupportedProtocolVersion = .TLSv12
        config.httpMaximumConnectionsPerHost = 2
        return config
    }

    func run(_ request: URLRequest, body requestBody: Body = .none, timeout: TimeInterval) async throws -> PinnedResponse {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 1
        let session = URLSession(configuration: Self.configuration(timeout: timeout), delegate: self, delegateQueue: queue)
        let task: URLSessionTask
        switch (requestBody, destination) {
        case (.file(let file), _):
            task = session.uploadTask(with: request, fromFile: file)
        case (.none, .some):
            task = session.downloadTask(with: request)
        case (.none, .none):
            task = session.dataTask(with: request)
        }
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                lock.lock()
                self.continuation = continuation
                lock.unlock()
                task.resume()
            }
        } onCancel: {
            task.cancel()
        }
    }

    private func finish(_ result: Result<PinnedResponse, Error>) {
        lock.lock()
        let continuation = self.continuation
        self.continuation = nil
        lock.unlock()
        continuation?.resume(with: result)
    }

    func urlSession(_ session: URLSession, didReceive challenge: URLAuthenticationChallenge) async -> (URLSession.AuthChallengeDisposition, URLCredential?) {
        guard challenge.protectionSpace.authenticationMethod == NSURLAuthenticationMethodServerTrust,
              let trust = challenge.protectionSpace.serverTrust else {
            return (.performDefaultHandling, nil)
        }
        guard let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
              let leaf = chain.first else {
            markPinFailure()
            return (.cancelAuthenticationChallenge, nil)
        }
        let der = SecCertificateCopyData(leaf) as Data
        guard ConstantTime.equals(CD2Crypto.sha256(der), certFp) else {
            markPinFailure()
            return (.cancelAuthenticationChallenge, nil)
        }
        return (.useCredential, URLCredential(trust: trust))
    }

    private func markPinFailure() {
        lock.lock()
        pinFailed = true
        lock.unlock()
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        lock.lock()
        if body.count < 1 << 20 {
            body.append(data)
        }
        lock.unlock()
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didSendBodyData bytesSent: Int64, totalBytesSent: Int64, totalBytesExpectedToSend: Int64) {
        progress?(totalBytesSent, totalBytesExpectedToSend)
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData bytesWritten: Int64, totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        progress?(totalBytesWritten, totalBytesExpectedToWrite)
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard let destination else { return }
        do {
            let manager = FileManager.default
            if manager.fileExists(atPath: destination.path) {
                try manager.removeItem(at: destination)
            }
            try manager.moveItem(at: location, to: destination)
        } catch {
            lock.lock()
            moveError = error
            lock.unlock()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: (any Error)?) {
        session.finishTasksAndInvalidate()
        lock.lock()
        let pinFailed = self.pinFailed
        let moveError = self.moveError
        let body = self.body
        lock.unlock()
        if pinFailed {
            finish(.failure(LANError.pinMismatch))
            return
        }
        if let error {
            finish(.failure(error))
            return
        }
        if let moveError {
            finish(.failure(moveError))
            return
        }
        guard let http = task.response as? HTTPURLResponse else {
            finish(.failure(LANError.badResponse))
            return
        }
        var headers: [String: String] = [:]
        for (key, value) in http.allHeaderFields {
            if let key = key as? String, let value = value as? String {
                headers[key.lowercased()] = value
            }
        }
        finish(.success(PinnedResponse(status: http.statusCode, headers: headers, body: body)))
    }
}
