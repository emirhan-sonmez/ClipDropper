import Foundation
import ClipKit

struct DownloadedBlob: Sendable {
    let url: URL
    let kind: OfferKind?
    let name: String?
    let mime: String?
}

actor LANClient {
    static let shared = LANClient()

    static let connectTimeout: TimeInterval = 1.5
    static let transferIdleTimeout: TimeInterval = 30

    private var preferredHost: [Data: (host: String, at: Date)] = [:]

    func reachableHost(_ target: LANTarget) async -> String? {
        if let cached = preferredHost[target.pcId], Date().timeIntervalSince(cached.at) < 90, target.hosts.contains(cached.host) {
            return cached.host
        }
        for host in target.hosts {
            if await ping(target, host: host) {
                preferredHost[target.pcId] = (host, Date())
                return host
            }
        }
        preferredHost[target.pcId] = nil
        return nil
    }

    func forget(_ pcId: Data) {
        preferredHost[pcId] = nil
    }

    func ping(_ target: LANTarget, host: String) async -> Bool {
        guard let url = target.url(host: host, path: "/v2/ping") else { return false }
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.setValue(target.authorization, forHTTPHeaderField: "Authorization")
        request.timeoutInterval = Self.connectTimeout
        do {
            let response = try await PinnedRequest(certFp: target.certFp).run(request, timeout: Self.connectTimeout)
            guard response.status == 200,
                  let object = try? JSONSerialization.jsonObject(with: response.body) as? [String: Any],
                  let pc = object["pc"] as? String else { return false }
            return pc.lowercased() == Hex.encode(target.pcId)
        } catch {
            return false
        }
    }

    func upload(file: URL, offer: Offer, target: LANTarget, progress: (@Sendable (Int64, Int64) -> Void)?) async throws {
        guard let host = await reachableHost(target) else { throw LANError.unreachable }
        let query = [
            URLQueryItem(name: "kind", value: offer.kind.rawValue),
            URLQueryItem(name: "name", value: offer.name),
            URLQueryItem(name: "sha256", value: Base64URL.encode(offer.sha256))
        ]
        guard let url = target.url(host: host, path: "/v2/blob/\(offer.id.hex)", query: query) else { throw LANError.badResponse }
        var request = URLRequest(url: url)
        request.httpMethod = "PUT"
        request.setValue(target.authorization, forHTTPHeaderField: "Authorization")
        request.setValue(String(offer.size), forHTTPHeaderField: "Content-Length")
        request.setValue(offer.mime, forHTTPHeaderField: "Content-Type")
        do {
            let response = try await PinnedRequest(certFp: target.certFp, progress: progress)
                .run(request, body: .file(file), timeout: Self.transferIdleTimeout)
            guard response.status == 201 || response.status == 200 else { throw LANError.status(response.status) }
        } catch {
            preferredHost[target.pcId] = nil
            throw error
        }
    }

    func download(id: BlobID, target: LANTarget, to destination: URL, progress: (@Sendable (Int64, Int64) -> Void)?) async throws -> DownloadedBlob {
        guard let host = await reachableHost(target) else { throw LANError.unreachable }
        guard let url = target.url(host: host, path: "/v2/blob/\(id.hex)") else { throw LANError.badResponse }
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.setValue(target.authorization, forHTTPHeaderField: "Authorization")
        do {
            let response = try await PinnedRequest(certFp: target.certFp, destination: destination, progress: progress)
                .run(request, timeout: Self.transferIdleTimeout)
            guard response.status == 200 else {
                try? FileManager.default.removeItem(at: destination)
                throw LANError.status(response.status)
            }
            return DownloadedBlob(
                url: destination,
                kind: response.headers["x-cd-kind"].flatMap(OfferKind.init(rawValue:)),
                name: response.headers["x-cd-name"]?.removingPercentEncoding,
                mime: response.headers["content-type"]
            )
        } catch {
            preferredHost[target.pcId] = nil
            throw error
        }
    }
}
