import AVFoundation
import CoreMedia
import Foundation

/// Tek kare okuyarak aygıt kaydının yanında gerçekten görüntü verdiğini doğrular.
final class VirtualCameraProbe: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
    private let queue = DispatchQueue(label: "gozcu.sanal-kamera.kare")
    private var session: AVCaptureSession?
    private var completion: (@Sendable (Bool) -> Void)?

    func check(deviceID: String, completion: @escaping @Sendable (Bool) -> Void) {
        queue.async {
            guard self.session == nil else { completion(false); return }
            let cameras = AVCaptureDevice.DiscoverySession(
                deviceTypes: [.external], mediaType: .video, position: .unspecified
            ).devices
            guard let device = cameras.first(where: { $0.uniqueID == deviceID }),
                  let input = try? AVCaptureDeviceInput(device: device) else { completion(false); return }
            let session = AVCaptureSession()
            let output = AVCaptureVideoDataOutput()
            session.beginConfiguration()
            guard session.canAddInput(input), session.canAddOutput(output) else {
                session.commitConfiguration()
                completion(false)
                return
            }
            session.addInput(input)
            session.addOutput(output)
            output.setSampleBufferDelegate(self, queue: self.queue)
            session.commitConfiguration()
            self.completion = completion
            self.session = session
            session.startRunning()
            self.queue.asyncAfter(deadline: .now() + 3) { [weak self, weak session] in
                guard let self, self.session === session else { return }
                self.finish(false)
            }
        }
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let buffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        let dimensions = (CVPixelBufferGetWidth(buffer), CVPixelBufferGetHeight(buffer))
        queue.async { self.finish(dimensions == (720, 1280)) }
    }

    private func finish(_ success: Bool) {
        let callback = completion
        completion = nil
        session?.stopRunning()
        session = nil
        callback?(success)
    }
}
