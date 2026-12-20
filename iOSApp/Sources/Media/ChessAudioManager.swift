import Foundation
import AVFoundation

final class ChessAudioManager {
    private var players: [String: AVAudioPlayer] = [:]

    init() {
        try? AVAudioSession.sharedInstance().setCategory(.ambient, mode: .default, options: [.mixWithOthers])
        try? AVAudioSession.sharedInstance().setActive(true)
        for name in ["move", "capture", "select", "check", "victory"] {
            if let url = Bundle.main.url(forResource: name, withExtension: "wav"),
               let player = try? AVAudioPlayer(contentsOf: url) {
                player.prepareToPlay()
                players[name] = player
            }
        }
    }

    func playMove() { play("move", volume: 0.9) }
    func playCapture() { play("capture", volume: 1.0) }
    func playSelect() { play("select", volume: 0.65) }
    func playCheck() { play("check", volume: 0.95) }
    func playVictory() { play("victory", volume: 1.0) }

    private func play(_ name: String, volume: Float) {
        guard let p = players[name] else { return }
        p.volume = volume
        p.currentTime = 0
        p.play()
    }
}
