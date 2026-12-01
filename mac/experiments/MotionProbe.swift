// Bounded, explicitly launched, foreground terminal observation. No input
// injection, network, device identifiers, or raw motion recording.
import Dispatch
import Foundation

@main
struct MotionProbe {
    static func main() {
        guard Array(CommandLine.arguments.dropFirst()) == ["--observe"] else {
            print("Use --observe only after confirming the connected headphones.")
            return
        }

        let source = HeadphoneMotionSource()
        var ending: String?
        var samples = 0
        var first: HeadphonePose?
        var previousTimestamp: Double?
        var maxGap = 0.0
        var minYaw = 0.0, maxYaw = 0.0
        var minPitch = 0.0, maxPitch = 0.0
        let deadline = DispatchTime.now() + .seconds(15)

        _ = source.start(onPose: { pose in
            if let previous = previousTimestamp {
                guard pose.timestamp > previous else {
                    ending = "non-monotonic samples"
                    source.stop()
                    return
                }
                maxGap = max(maxGap, pose.timestamp - previous)
            }
            previousTimestamp = pose.timestamp
            if first == nil { first = pose }
            guard let baseline = first else { return }
            let yaw = ((pose.yawDegrees - baseline.yawDegrees + 540)
                .truncatingRemainder(dividingBy: 360)) - 180
            let pitch = pose.pitchDegrees - baseline.pitchDegrees
            minYaw = min(minYaw, yaw)
            maxYaw = max(maxYaw, yaw)
            minPitch = min(minPitch, pitch)
            maxPitch = max(maxPitch, pitch)
            samples += 1
        }, onEnd: { ending = $0 })

        while ending == nil && DispatchTime.now() < deadline {
            RunLoop.main.run(until: Date(timeIntervalSinceNow: 0.05))
        }
        source.stop()
        let result: [String: Any] = [
            "sampleCount": samples,
            "callbackObserved": samples > 0,
            "endReason": ending ?? "observation window ended",
            "maxSampleGapSeconds": samples > 1 ? maxGap as Any : NSNull(),
            "relativeYawSpanDegrees": samples > 0 ? (maxYaw - minYaw) as Any : NSNull(),
            "relativePitchSpanDegrees": samples > 0 ? (maxPitch - minPitch) as Any : NSNull(),
            "physicalIdentityVerified": false,
            "inputInjected": false
        ]
        if let data = try? JSONSerialization.data(withJSONObject: result, options: [.sortedKeys]),
           let json = String(data: data, encoding: .utf8) {
            print(json)
        }
    }
}
