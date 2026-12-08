import SwiftUI
import AVFoundation

struct QRScannerView: UIViewRepresentable {
    let onCode: @MainActor (String) -> Bool

    func makeCoordinator() -> Coordinator {
        Coordinator(onCode: onCode)
    }

    func makeUIView(context: Context) -> PreviewView {
        let view = PreviewView()
        view.backgroundColor = .black
        context.coordinator.attach(to: view)
        return view
    }

    func updateUIView(_ uiView: PreviewView, context: Context) {}

    static func dismantleUIView(_ uiView: PreviewView, coordinator: Coordinator) {
        coordinator.stop()
    }

    final class PreviewView: UIView {
        override class var layerClass: AnyClass { AVCaptureVideoPreviewLayer.self }

        var previewLayer: AVCaptureVideoPreviewLayer? { layer as? AVCaptureVideoPreviewLayer }
    }

    final class Coordinator: NSObject, AVCaptureMetadataOutputObjectsDelegate, @unchecked Sendable {
        private let session = AVCaptureSession()
        private let queue = DispatchQueue(label: "com.emirhansonmez.clipdropper.scanner")
        private let onCode: @MainActor (String) -> Bool
        private var lastRejected: String?
        private var accepted = false

        init(onCode: @escaping @MainActor (String) -> Bool) {
            self.onCode = onCode
        }

        @MainActor
        func attach(to view: PreviewView) {
            view.previewLayer?.session = session
            view.previewLayer?.videoGravity = .resizeAspectFill
            queue.async { [self] in
                configure()
                session.startRunning()
            }
        }

        func stop() {
            queue.async { [self] in
                if session.isRunning {
                    session.stopRunning()
                }
            }
        }

        private func configure() {
            guard session.inputs.isEmpty,
                  let device = AVCaptureDevice.default(for: .video),
                  let input = try? AVCaptureDeviceInput(device: device),
                  session.canAddInput(input) else { return }
            session.beginConfiguration()
            session.addInput(input)
            let output = AVCaptureMetadataOutput()
            if session.canAddOutput(output) {
                session.addOutput(output)
                output.setMetadataObjectsDelegate(self, queue: .main)
                output.metadataObjectTypes = output.availableMetadataObjectTypes.contains(.qr) ? [.qr] : []
            }
            session.commitConfiguration()
        }

        func metadataOutput(_ output: AVCaptureMetadataOutput, didOutput metadataObjects: [AVMetadataObject], from connection: AVCaptureConnection) {
            guard let code = metadataObjects.compactMap({ ($0 as? AVMetadataMachineReadableCodeObject)?.stringValue }).first else { return }
            MainActor.assumeIsolated {
                guard !accepted, code != lastRejected else { return }
                if onCode(code) {
                    accepted = true
                    stop()
                } else {
                    lastRejected = code
                }
            }
        }
    }
}

enum CameraAccess {
    case granted
    case denied
    case undetermined
    case unavailable

    static var current: CameraAccess {
        guard AVCaptureDevice.default(for: .video) != nil else { return .unavailable }
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .authorized: return .granted
        case .notDetermined: return .undetermined
        default: return .denied
        }
    }

    static func request() async -> Bool {
        await AVCaptureDevice.requestAccess(for: .video)
    }
}
