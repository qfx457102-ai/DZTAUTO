import CoreMedia
import ReplayKit

final class SampleHandler: RPBroadcastSampleHandler {
    private let pipeline = VideoPipeline(configuration: .productionDefault)

    override func broadcastStarted(withSetupInfo setupInfo: [String: NSObject]?) {
        do {
            try pipeline.start()
        } catch {
            finishBroadcastWithError(error)
        }
    }

    override func broadcastPaused() {
        pipeline.setPaused(true)
    }

    override func broadcastResumed() {
        pipeline.setPaused(false)
    }

    override func broadcastFinished() {
        pipeline.stop()
    }

    override func processSampleBuffer(_ sampleBuffer: CMSampleBuffer, with sampleBufferType: RPSampleBufferType) {
        guard sampleBufferType == .video else { return }
        autoreleasepool {
            pipeline.consume(sampleBuffer)
        }
    }
}
