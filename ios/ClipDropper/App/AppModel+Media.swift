import SwiftUI
import PhotosUI
import CoreTransferable
import UniformTypeIdentifiers
import ClipKit

struct PickedMedia: Transferable, Sendable {
    let url: URL
    let isImage: Bool

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .image) { received in
            PickedMedia(url: try PickedMedia.copy(received.file), isImage: true)
        }
        FileRepresentation(importedContentType: .movie) { received in
            PickedMedia(url: try PickedMedia.copy(received.file), isImage: false)
        }
    }

    static func copy(_ source: URL) throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let destination = folder.appendingPathComponent(source.lastPathComponent)
        try FileManager.default.copyItem(at: source, to: destination)
        return destination
    }
}

extension AppModel {
    func sendPhotos(_ items: [PhotosPickerItem]) async {
        guard !pairedPCs.isEmpty else {
            showPairSheet = true
            return
        }
        var files: [OutgoingFile] = []
        for item in items {
            guard let media = try? await item.loadTransferable(type: PickedMedia.self) else { continue }
            let name = media.url.lastPathComponent
            files.append(OutgoingFile(url: media.url, name: name, kind: media.isImage ? .image : .file, mime: DirectSender.mime(for: name, fallback: media.isImage ? "image/jpeg" : "video/mp4")))
        }
        if files.isEmpty {
            report(.failed(String(localized: "Couldn't load the selected items.")))
            return
        }
        await sendFiles(files, cleanup: true)
    }

    func sendPickedFiles(_ urls: [URL]) async {
        guard !pairedPCs.isEmpty else {
            showPairSheet = true
            return
        }
        var scoped: [URL] = []
        var files: [OutgoingFile] = []
        for url in urls {
            if url.startAccessingSecurityScopedResource() {
                scoped.append(url)
            }
            let name = url.lastPathComponent
            files.append(OutgoingFile(url: url, name: name, kind: .file, mime: DirectSender.mime(for: name)))
        }
        await sendFiles(files, cleanup: false)
        for url in scoped {
            url.stopAccessingSecurityScopedResource()
        }
    }
}
