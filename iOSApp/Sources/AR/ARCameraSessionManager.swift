import Foundation
import AVFoundation
import UIKit
import simd

final class ARCameraSessionManager: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate {
    private let session = AVCaptureSession()
    private let videoQueue = DispatchQueue(label: "com.archess.camera.queue", qos: .userInteractive)
    private let detector = FiducialMarkerDetector()

    private(set) var previewLayer: AVCaptureVideoPreviewLayer?
    private var frameCounter: Int = 0
    private var screenAspect: Float = 9.0 / 19.5
    private var fovDegrees: Float = 56.0

    var isTrackingEnabled: Bool = true
    var onPoseDetected: ((simd_float4x4) -> Void)?
    var onPermissionDenied: (() -> Void)?

    func configurePreview(in containerView: UIView, fovDegrees: Float) {
        self.fovDegrees = fovDegrees
        updateScreenAspect(containerView.bounds.size)

        let layer = AVCaptureVideoPreviewLayer(session: session)
        layer.videoGravity = .resizeAspectFill
        layer.frame = containerView.bounds
        containerView.layer.insertSublayer(layer, at: 0)
        self.previewLayer = layer

        checkPermissionAndStart()
    }

    func updateLayout(bounds: CGRect) {
        previewLayer?.frame = bounds
        updateScreenAspect(bounds.size)
    }

    private func updateScreenAspect(_ size: CGSize) {
        if size.width > 1 && size.height > 1 {
            screenAspect = Float(size.width / size.height)
        }
    }

    private func checkPermissionAndStart() {
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .authorized:
            setupCaptureSession()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .video) { [weak self] granted in
                if granted {
                    self?.setupCaptureSession()
                } else {
                    DispatchQueue.main.async { self?.onPermissionDenied?() }
                }
            }
        default:
            DispatchQueue.main.async { [weak self] in self?.onPermissionDenied?() }
        }
    }

    private func setupCaptureSession() {
        videoQueue.async { [weak self] in
            guard let self = self else { return }
            self.session.beginConfiguration()
            if self.session.canSetSessionPreset(.vga640x480) {
                self.session.sessionPreset = .vga640x480
            } else if self.session.canSetSessionPreset(.medium) {
                self.session.sessionPreset = .medium
            }

            guard let device = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back),
                  let input = try? AVCaptureDeviceInput(device: device),
                  self.session.canAddInput(input) else {
                self.session.commitConfiguration()
                return
            }
            self.session.addInput(input)

            let output = AVCaptureVideoDataOutput()
            output.videoSettings = [
                kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarFullRange
            ]
            output.alwaysDiscardsLateVideoFrames = true
            output.setSampleBufferDelegate(self, queue: self.videoQueue)

            if self.session.canAddOutput(output) {
                self.session.addOutput(output)
                if let conn = output.connection(with: .video), conn.isVideoOrientationSupported {
                    conn.videoOrientation = .portrait
                }
            }

            self.session.commitConfiguration()
            self.session.startRunning()
        }
    }

    func stop() {
        videoQueue.async { [weak self] in
            if self?.session.isRunning == true {
                self?.session.stopRunning()
            }
        }
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard isTrackingEnabled else { return }
        frameCounter += 1
        if frameCounter % 2 != 0 { return } // ~15 Hz detection -> silky smooth 60 FPS UI/SceneKit

        guard let pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        detector.fillGrayscale(from: pixelBuffer, screenAspect: screenAspect)
        if let pose = detector.detectPose(fovDegrees: fovDegrees, aspect: screenAspect, markerSizeMeters: 0.15) {
            DispatchQueue.main.async { [weak self] in
                self?.onPoseDetected?(pose)
            }
        }
    }
}
