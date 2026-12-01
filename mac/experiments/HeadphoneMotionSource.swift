// Independent local experiment, intentionally not added to the menu-bar package.
// Use in a macOS app bundle with NSMotionUsageDescription. No automatic start,
// sensor storage, network transmission, global input, or pairing changes.
import CoreMotion
import Dispatch
import Foundation

struct HeadphonePose {
    let timestamp: TimeInterval // Core Motion monotonic timestamp, not wall clock
    let yawDegrees: Double
    let pitchDegrees: Double
}

final class HeadphoneMotionSource: NSObject, CMHeadphoneMotionManagerDelegate {
    private var manager: CMHeadphoneMotionManager?
    private var watchdog: DispatchSourceTimer?
    private var lastCallback: DispatchTime?
    private var openedAt = DispatchTime.now()
    private var generation = 0
    private var active = false
    private var observer: ((HeadphonePose) -> Void)?
    private var ended: ((String) -> Void)?

    // All calls and callbacks must run on the main queue.
    func start(onPose: @escaping (HeadphonePose) -> Void,
               onEnd: @escaping (String) -> Void) -> Bool {
        dispatchPrecondition(condition: .onQueue(.main))
        stop()
        guard let usage = Bundle.main.object(forInfoDictionaryKey: "NSMotionUsageDescription") as? String,
              !usage.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            onEnd("Missing motion permission usage description")
            return false
        }
        let permission = CMHeadphoneMotionManager.authorizationStatus()
        guard permission != .denied && permission != .restricted else {
            onEnd("Headphone motion permission unavailable")
            return false
        }
        let manager = CMHeadphoneMotionManager()
        guard manager.isDeviceMotionAvailable else {
            onEnd("Headphone motion unavailable")
            return false
        }
        self.manager = manager
        manager.delegate = self
        active = true
        observer = onPose
        ended = onEnd
        openedAt = .now()
        lastCallback = nil
        let opened = generation
        manager.startDeviceMotionUpdates(to: .main) { [weak self] motion, error in
            guard let self = self, self.active, self.generation == opened else { return }
            guard error == nil, let sample = motion else {
                self.finish("Headphone motion stopped or unavailable")
                return
            }
            let yaw = sample.attitude.yaw * 180 / .pi
            let pitch = sample.attitude.pitch * 180 / .pi
            guard sample.timestamp.isFinite, yaw.isFinite, pitch.isFinite,
                  (-180...180).contains(yaw), (-90...90).contains(pitch) else {
                self.finish("Invalid headphone motion sample")
                return
            }
            self.lastCallback = .now()
            self.observer?(HeadphonePose(timestamp: sample.timestamp,
                                         yawDegrees: yaw, pitchDegrees: pitch))
        }
        let timer = DispatchSource.makeTimerSource(queue: .main)
        timer.schedule(deadline: .now() + .milliseconds(100), repeating: .milliseconds(100))
        timer.setEventHandler { [weak self] in
            guard let self = self, self.active, self.generation == opened else { return }
            let reference = self.lastCallback ?? self.openedAt
            let current = DispatchTime.now().uptimeNanoseconds
            guard current >= reference.uptimeNanoseconds else {
                self.finish("Headphone motion clock changed")
                return
            }
            let elapsed = current - reference.uptimeNanoseconds
            let limit: UInt64 = self.lastCallback == nil ? 10_000_000_000 : 250_000_000
            if elapsed > limit { self.finish("Headphone motion samples stopped") }
        }
        watchdog = timer
        timer.resume()
        return true
    }

    func stop() {
        dispatchPrecondition(condition: .onQueue(.main))
        generation += 1
        watchdog?.cancel()
        watchdog = nil
        if active { manager?.stopDeviceMotionUpdates() }
        active = false
        observer = nil
        ended = nil
        manager?.delegate = nil
        manager = nil
        lastCallback = nil
    }

    private func finish(_ reason: String) {
        let callback = ended
        stop()
        callback?(reason)
    }

    func headphoneMotionManagerDidDisconnect(_ manager: CMHeadphoneMotionManager) {
        DispatchQueue.main.async { [weak self] in
            // Delayed disconnect is conservatively allowed to stop, never start,
            // a session. Do not read state off the main queue.
            guard let self = self, self.active, self.manager === manager else { return }
            self.finish("Headphones disconnected")
        }
    }

    deinit {
        watchdog?.cancel()
        manager?.stopDeviceMotionUpdates()
    }
}
