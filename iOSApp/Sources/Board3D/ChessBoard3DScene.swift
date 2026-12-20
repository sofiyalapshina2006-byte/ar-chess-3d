import Foundation
import SceneKit
import AVFoundation
import UIKit
import simd

enum TileHighlightState {
    case normal, selected, legalMove, legalCapture, lastMove, kingInCheck
}

final class ChessPieceNode: SCNNode {
    var pieceKey: String = ""
}

final class ChessBoard3DScene {
    static let tileSize: Float = 0.030
    static let boardTopY: Float = 0.0130

    let scene = SCNScene()
    let cameraNode = SCNNode()
    let anchorNode = SCNNode()
    let boardRoot = SCNNode()

    private let piecesContainer = SCNNode()
    private var tileNodes: [[SCNNode]] = []
    private var highlightNodes: [[SCNNode]] = []
    private var pieceNodes: [[ChessPieceNode?]] = Array(repeating: Array(repeating: nil, count: 8), count: 8)
    private var pieceModels: [PieceType: SCNGeometry] = [:]

    private var turnOrbMat = SCNMaterial()
    private var whitePieceMat = SCNMaterial()
    private var blackPieceMat = SCNMaterial()
    private var goldMat = SCNMaterial()
    private var videoScreenMat: SCNMaterial?

    let videoPlayer: AVPlayer?
    private var videoLooperObserver: NSObjectProtocol?

    init() {
        // Dedicated looping AVPlayer for the 3D AR billboard
        if let url = Bundle.main.url(forResource: "ARChessIntro", withExtension: "mp4") {
            let item = AVPlayerItem(url: url)
            let player = AVPlayer(playerItem: item)
            player.isMuted = true
            player.actionAtItemEnd = .none
            self.videoPlayer = player
            self.videoLooperObserver = NotificationCenter.default.addObserver(
                forName: .AVPlayerItemDidPlayToEndTime,
                object: item,
                queue: .main
            ) { [weak player] _ in
                player?.seek(to: .zero)
                player?.play()
            }
        } else {
            self.videoPlayer = nil
        }

        setupCameraAndLights()
        createMaterials()
        loadPieceObjModels()
        buildBoardGeometry()
        build3DVideoPanel()
        buildTurnIndicator()

        anchorNode.addChildNode(boardRoot)
        anchorNode.isHidden = true
        scene.rootNode.addChildNode(anchorNode)
    }

    deinit {
        videoPlayer?.pause()
        videoScreenMat?.diffuse.contents = nil
        videoPlayer?.replaceCurrentItem(with: nil)
        if let obs = videoLooperObserver {
            NotificationCenter.default.removeObserver(obs)
        }
    }

    private func setupCameraAndLights() {
        let cam = SCNCamera()
        cam.fieldOfView = 56
        cam.zNear = 0.08
        cam.zFar = 26.0
        cameraNode.camera = cam
        cameraNode.position = SCNVector3(0, 0, 0)
        scene.rootNode.addChildNode(cameraNode)

        let keyLight = SCNNode()
        keyLight.light = SCNLight()
        keyLight.light?.type = .directional
        keyLight.light?.color = UIColor(red: 1.0, green: 0.97, blue: 0.92, alpha: 1.0)
        keyLight.light?.intensity = 1150
        keyLight.eulerAngles = SCNVector3(-Float.pi * 0.30, -Float.pi * 0.20, 0)
        scene.rootNode.addChildNode(keyLight)

        let fillLight = SCNNode()
        fillLight.light = SCNLight()
        fillLight.light?.type = .directional
        fillLight.light?.color = UIColor(red: 0.78, green: 0.86, blue: 1.0, alpha: 1.0)
        fillLight.light?.intensity = 450
        fillLight.eulerAngles = SCNVector3(-Float.pi * 0.20, Float.pi * 0.78, 0)
        scene.rootNode.addChildNode(fillLight)

        let ambient = SCNNode()
        ambient.light = SCNLight()
        ambient.light?.type = .ambient
        ambient.light?.color = UIColor(white: 0.45, alpha: 1.0)
        ambient.light?.intensity = 550
        scene.rootNode.addChildNode(ambient)
    }

    private func createMaterials() {
        whitePieceMat.lightingModel = .physicallyBased
        whitePieceMat.diffuse.contents = UIColor(red: 0.97, green: 0.94, blue: 0.86, alpha: 1.0)
        whitePieceMat.metalness.contents = 0.12
        whitePieceMat.roughness.contents = 0.26

        blackPieceMat.lightingModel = .physicallyBased
        blackPieceMat.diffuse.contents = UIColor(red: 0.14, green: 0.16, blue: 0.21, alpha: 1.0)
        blackPieceMat.metalness.contents = 0.42
        blackPieceMat.roughness.contents = 0.22

        goldMat.lightingModel = .physicallyBased
        goldMat.diffuse.contents = UIColor(red: 0.86, green: 0.68, blue: 0.28, alpha: 1.0)
        goldMat.metalness.contents = 0.85
        goldMat.roughness.contents = 0.22

        turnOrbMat.lightingModel = .physicallyBased
        turnOrbMat.diffuse.contents = UIColor(red: 0.98, green: 0.95, blue: 0.88, alpha: 1.0)
        turnOrbMat.emission.contents = UIColor(red: 0.85, green: 0.70, blue: 0.30, alpha: 1.0)
    }

    private func loadPieceObjModels() {
        let mapping: [(PieceType, String)] = [
            (.pawn, "Pawn"), (.rook, "Rook"), (.knight, "Knight"),
            (.bishop, "Bishop"), (.queen, "Queen"), (.king, "King")
        ]
        for (type, name) in mapping {
            if let url = Bundle.main.url(forResource: name, withExtension: "obj"),
               let geo = parseObjGeometry(url: url) {
                pieceModels[type] = geo
            }
        }
    }

    /// Pure-Swift Wavefront OBJ loader (zero ModelIO crashes, smooth area-weighted outward normals).
    private func parseObjGeometry(url: URL) -> SCNGeometry? {
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return nil }
        var verts: [SIMD3<Float>] = []
        var indices: [UInt32] = []
        verts.reserveCapacity(1024)
        indices.reserveCapacity(4096)

        text.enumerateLines { line, _ in
            if line.hasPrefix("v ") {
                let parts = line.split(separator: " ")
                if parts.count >= 4,
                   let x = Float(parts[1]),
                   let y = Float(parts[2]),
                   let z = Float(parts[3]) {
                    verts.append(SIMD3<Float>(x, y, z))
                }
            } else if line.hasPrefix("f ") {
                let parts = line.split(separator: " ")
                if parts.count < 4 { return }
                var faceIdx: [Int] = []
                faceIdx.reserveCapacity(parts.count - 1)
                for i in 1..<parts.count {
                    let token = parts[i].split(separator: "/").first ?? parts[i]
                    if let raw = Int(token) {
                        let resolved = raw > 0 ? (raw - 1) : (verts.count + raw)
                        if resolved >= 0 && resolved < verts.count {
                            faceIdx.append(resolved)
                        }
                    }
                }
                if faceIdx.count >= 3 {
                    let i0 = UInt32(faceIdx[0])
                    for k in 1..<(faceIdx.count - 1) {
                        indices.append(i0)
                        indices.append(UInt32(faceIdx[k]))
                        indices.append(UInt32(faceIdx[k + 1]))
                    }
                }
            }
        }

        guard !verts.isEmpty && indices.count >= 3 else { return nil }

        var accumNormals = Array(repeating: SIMD3<Float>(0, 0, 0), count: verts.count)
        for i in stride(from: 0, to: indices.count - 2, by: 3) {
            let a = Int(indices[i])
            let b = Int(indices[i + 1])
            let c = Int(indices[i + 2])
            let n = simd_cross(verts[b] - verts[a], verts[c] - verts[a])
            accumNormals[a] += n
            accumNormals[b] += n
            accumNormals[c] += n
        }

        var scnVerts: [SCNVector3] = []
        var scnNorms: [SCNVector3] = []
        scnVerts.reserveCapacity(verts.count)
        scnNorms.reserveCapacity(verts.count)
        for i in 0..<verts.count {
            let v = verts[i]
            scnVerts.append(SCNVector3(v.x, v.y, v.z))
            let n = accumNormals[i]
            let len = simd_length(n)
            let nn = len > 1e-6 ? (n / len) : SIMD3<Float>(0, 1, 0)
            scnNorms.append(SCNVector3(nn.x, nn.y, nn.z))
        }

        let vSrc = SCNGeometrySource(vertices: scnVerts)
        let nSrc = SCNGeometrySource(normals: scnNorms)
        let elem = SCNGeometryElement(indices: indices, primitiveType: .triangles)
        return SCNGeometry(sources: [vSrc, nSrc], elements: [elem])
    }

    private func buildBoardGeometry() {
        let woodMat = SCNMaterial()
        woodMat.lightingModel = .physicallyBased
        woodMat.diffuse.contents = UIColor(red: 0.24, green: 0.14, blue: 0.09, alpha: 1.0)
        woodMat.roughness.contents = 0.45

        let baseBox = SCNBox(width: 0.280, height: 0.0080, length: 0.280, chamferRadius: 0.001)
        baseBox.materials = [woodMat]
        let baseNode = SCNNode(geometry: baseBox)
        baseNode.position = SCNVector3(0, 0.0040, 0)
        boardRoot.addChildNode(baseNode)

        // Gold border trim
        let bOff: Float = 0.1235
        let bLen: CGFloat = 0.252
        let bars: [(SCNVector3, CGFloat, CGFloat)] = [
            (SCNVector3(0, 0.0096,  bOff), bLen, 0.005),
            (SCNVector3(0, 0.0096, -bOff), bLen, 0.005),
            (SCNVector3( bOff, 0.0096, 0), 0.005, bLen),
            (SCNVector3(-bOff, 0.0096, 0), 0.005, bLen)
        ]
        for (pos, w, l) in bars {
            let g = SCNBox(width: w, height: 0.0026, length: l, chamferRadius: 0)
            g.materials = [goldMat]
            let n = SCNNode(geometry: g)
            n.position = pos
            boardRoot.addChildNode(n)
        }

        let lightTileMat = SCNMaterial()
        lightTileMat.lightingModel = .physicallyBased
        lightTileMat.diffuse.contents = UIColor(red: 0.93, green: 0.89, blue: 0.81, alpha: 1.0)
        lightTileMat.roughness.contents = 0.35

        let darkTileMat = SCNMaterial()
        darkTileMat.lightingModel = .physicallyBased
        darkTileMat.diffuse.contents = UIColor(red: 0.18, green: 0.22, blue: 0.29, alpha: 1.0)
        darkTileMat.roughness.contents = 0.30

        tileNodes = Array(repeating: [], count: 8)
        highlightNodes = Array(repeating: [], count: 8)

        for f in 0..<8 {
            for r in 0..<8 {
                let isDark = (f + r) % 2 == 0
                let box = SCNBox(width: CGFloat(Self.tileSize * 0.99), height: 0.0038, length: CGFloat(Self.tileSize * 0.99), chamferRadius: 0)
                box.materials = [isDark ? darkTileMat : lightTileMat]
                let tNode = SCNNode(geometry: box)
                tNode.name = "TILE_\(f)_\(r)"
                tNode.position = squareToLocalPos(BoardCoord(file: f, rank: r), y: 0.0103)
                boardRoot.addChildNode(tNode)
                tileNodes[f].append(tNode)

                let hBox = SCNBox(width: CGFloat(Self.tileSize * 0.88), height: 0.0008, length: CGFloat(Self.tileSize * 0.88), chamferRadius: 0)
                let hMat = SCNMaterial()
                hMat.lightingModel = .constant
                hMat.diffuse.contents = UIColor.clear
                hBox.materials = [hMat]
                let hNode = SCNNode(geometry: hBox)
                hNode.position = squareToLocalPos(BoardCoord(file: f, rank: r), y: 0.0126)
                hNode.isHidden = true
                boardRoot.addChildNode(hNode)
                highlightNodes[f].append(hNode)
            }
        }

        boardRoot.addChildNode(piecesContainer)
    }

    private func build3DVideoPanel() {
        let holder = SCNNode()
        // Sit nicely behind Black's rank (-Z) facing White player (+Z)
        holder.position = SCNVector3(0, 0.072, -0.168)
        holder.eulerAngles = SCNVector3(-0.22, 0, 0)

        let frameMat = SCNMaterial()
        frameMat.lightingModel = .physicallyBased
        frameMat.diffuse.contents = UIColor(red: 0.08, green: 0.10, blue: 0.15, alpha: 1.0)
        frameMat.metalness.contents = 0.65
        frameMat.roughness.contents = 0.28

        let frameBox = SCNBox(width: 0.184, height: 0.108, length: 0.007, chamferRadius: 0.001)
        frameBox.materials = [frameMat]
        holder.addChildNode(SCNNode(geometry: frameBox))

        for yOff: Float in [0.055, -0.055] {
            let trim = SCNBox(width: 0.188, height: 0.004, length: 0.009, chamferRadius: 0)
            trim.materials = [goldMat]
            let tn = SCNNode(geometry: trim)
            tn.position = SCNVector3(0, yOff, 0)
            holder.addChildNode(tn)
        }

        let stand = SCNCylinder(radius: 0.006, height: 0.042)
        stand.materials = [goldMat]
        let sn = SCNNode(geometry: stand)
        sn.position = SCNVector3(0, -0.068, 0)
        holder.addChildNode(sn)

        // Live AVPlayer video texture on both front & back quads!
        let vidMat = SCNMaterial()
        vidMat.lightingModel = .constant
        if let player = videoPlayer {
            vidMat.diffuse.contents = player
        } else {
            vidMat.diffuse.contents = UIColor(red: 0.10, green: 0.14, blue: 0.22, alpha: 1.0)
        }
        vidMat.isDoubleSided = true
        self.videoScreenMat = vidMat

        let screenPlane = SCNPlane(width: 0.172, height: 0.096)
        screenPlane.materials = [vidMat]
        let frontQuad = SCNNode(geometry: screenPlane)
        frontQuad.position = SCNVector3(0, 0, 0.0042)
        holder.addChildNode(frontQuad)

        let backQuad = SCNNode(geometry: screenPlane)
        backQuad.position = SCNVector3(0, 0, -0.0042)
        backQuad.eulerAngles = SCNVector3(0, Float.pi, 0)
        holder.addChildNode(backQuad)

        boardRoot.addChildNode(holder)
    }

    private func buildTurnIndicator() {
        let holder = SCNNode()
        holder.position = SCNVector3(-0.158, 0.052, 0)

        let orb = SCNSphere(radius: 0.010)
        orb.materials = [turnOrbMat]
        holder.addChildNode(SCNNode(geometry: orb))

        let ring = SCNTorus(ringRadius: 0.016, pipeRadius: 0.0018)
        ring.materials = [goldMat]
        let ringNode = SCNNode(geometry: ring)
        ringNode.eulerAngles = SCNVector3(0.4, 0, 0.25)
        holder.addChildNode(ringNode)

        let spin = SCNAction.repeatForever(SCNAction.rotateBy(x: 0, y: CGFloat.pi * 2, z: 0, duration: 5.0))
        holder.runAction(spin)
        boardRoot.addChildNode(holder)
    }

    func squareToLocalPos(_ c: BoardCoord, y: Float = boardTopY) -> SCNVector3 {
        let x = (Float(c.file) - 3.5) * Self.tileSize
        let z = (3.5 - Float(c.rank)) * Self.tileSize // rank 0 (White) = +Z closest to player
        return SCNVector3(x, y, z)
    }

    func setOrientation(for playerColor: PieceColor) {
        boardRoot.eulerAngles = SCNVector3(0, playerColor == .black ? Float.pi : 0, 0)
    }

    func ensureVideoPlaying() {
        videoPlayer?.play()
    }

    func placeBoardInFrontOfCamera() {
        anchorNode.isHidden = false
        anchorNode.simdPosition = SIMD3<Float>(0, -0.04, -0.46)
        // Tilt board toward player (~48 deg) so every 3D square & piece is easy to see and tap!
        anchorNode.eulerAngles = SCNVector3(48.0 * Float.pi / 180.0, 0, 0)
        ensureVideoPlaying()
    }

    func applyTrackedPose(_ pose: simd_float4x4, smooth: Bool) {
        let targetPos = SIMD3<Float>(pose.columns.3.x, pose.columns.3.y, pose.columns.3.z)
        let targetRot = simd_quatf(pose)
        guard targetPos.x.isFinite && targetPos.y.isFinite && targetPos.z.isFinite &&
              targetRot.real.isFinite && targetRot.imag.x.isFinite else { return }

        anchorNode.isHidden = false
        ensureVideoPlaying()
        if !smooth {
            anchorNode.simdPosition = targetPos
            anchorNode.simdOrientation = targetRot
            return
        }
        anchorNode.simdPosition = simd_mix(anchorNode.simdPosition, targetPos, SIMD3<Float>(repeating: 0.35))
        anchorNode.simdOrientation = simd_slerp(anchorNode.simdOrientation, targetRot, 0.35)
    }

    func syncFullBoard(_ engine: ChessEngine, animateLastMove: Bool) {
        updateTurnIndicator(engine.currentTurn)

        var animated = false
        if animateLastMove && engine.lastMoveFrom.isValid && engine.lastMoveTo.isValid {
            let from = engine.lastMoveFrom
            let to = engine.lastMoveTo
            if let movingNode = pieceNodes[from.file][from.rank] {
                let destPiece = engine.getPiece(to)
                if !destPiece.isEmpty && engine.getPiece(from).isEmpty {
                    if let existing = pieceNodes[to.file][to.rank] {
                        existing.removeFromParentNode()
                        pieceNodes[to.file][to.rank] = nil
                    }
                    let expectedKey = "\(destPiece.color.rawValue)_\(destPiece.type.rawValue)"
                    if movingNode.pieceKey == expectedKey {
                        pieceNodes[from.file][from.rank] = nil
                        pieceNodes[to.file][to.rank] = movingNode
                        movingNode.name = "PIECE_\(to.file)_\(to.rank)"

                        let startPos = movingNode.position
                        let endPos = squareToLocalPos(to)
                        let midPos = SCNVector3(
                            (startPos.x + endPos.x) * 0.5,
                            Self.boardTopY + 0.024,
                            (startPos.z + endPos.z) * 0.5
                        )
                        let hopUp = SCNAction.move(to: midPos, duration: 0.14)
                        hopUp.timingMode = .easeOut
                        let hopDown = SCNAction.move(to: endPos, duration: 0.14)
                        hopDown.timingMode = .easeIn
                        movingNode.runAction(SCNAction.sequence([hopUp, hopDown]))
                        animated = true
                    }
                }
            }
        }

        for r in 0..<8 {
            for f in 0..<8 {
                let expected = engine.getPiece(file: f, rank: r)
                let current = pieceNodes[f][r]

                if expected.isEmpty {
                    current?.removeFromParentNode()
                    pieceNodes[f][r] = nil
                } else {
                    let key = "\(expected.color.rawValue)_\(expected.type.rawValue)"
                    let matches = current?.pieceKey == key
                    if !matches {
                        current?.removeFromParentNode()
                        let spawned = spawnPieceNode(expected, at: BoardCoord(file: f, rank: r))
                        piecesContainer.addChildNode(spawned)
                        pieceNodes[f][r] = spawned
                    } else if !animated {
                        current?.removeAllActions()
                        current?.position = squareToLocalPos(BoardCoord(file: f, rank: r))
                    }
                }
            }
        }
    }

    private func spawnPieceNode(_ piece: ChessPiece, at coord: BoardCoord) -> ChessPieceNode {
        let holder = ChessPieceNode()
        holder.name = "PIECE_\(coord.file)_\(coord.rank)"
        holder.pieceKey = "\(piece.color.rawValue)_\(piece.type.rawValue)"
        holder.position = squareToLocalPos(coord)

        let mat = (piece.color == .white) ? whitePieceMat : blackPieceMat
        if let baseGeo = pieceModels[piece.type]?.copy() as? SCNGeometry {
            baseGeo.materials = [mat]
            let meshNode = SCNNode(geometry: baseGeo)
            meshNode.name = holder.name
            let s: Float = 0.032
            meshNode.scale = SCNVector3(s, s, s)
            // OBJ knight faces +Z; in SceneKit White faces -Z (toward Black), Black faces +Z (toward White)
            meshNode.eulerAngles = SCNVector3(0, piece.color == .white ? Float.pi : 0, 0)
            holder.addChildNode(meshNode)
        } else {
            let cyl = SCNCylinder(radius: 0.009, height: 0.032)
            cyl.materials = [mat]
            let n = SCNNode(geometry: cyl)
            n.name = holder.name
            n.position = SCNVector3(0, 0.016, 0)
            holder.addChildNode(n)
        }
        return holder
    }

    func updateHighlights(engine: ChessEngine, selected: BoardCoord, legalMoves: [ChessMove]) {
        for f in 0..<8 {
            for r in 0..<8 {
                setTileHighlight(file: f, rank: r, state: .normal)
                if let pNode = pieceNodes[f][r] {
                    var pos = pNode.position
                    pos.y = Self.boardTopY
                    pNode.position = pos
                }
            }
        }

        if engine.lastMoveFrom.isValid {
            setTileHighlight(file: engine.lastMoveFrom.file, rank: engine.lastMoveFrom.rank, state: .lastMove)
        }
        if engine.lastMoveTo.isValid {
            setTileHighlight(file: engine.lastMoveTo.file, rank: engine.lastMoveTo.rank, state: .lastMove)
        }

        if engine.status == .check || engine.status == .checkmateWhiteWins || engine.status == .checkmateBlackWins {
            let kp = engine.findKing(engine.currentTurn)
            if kp.isValid {
                setTileHighlight(file: kp.file, rank: kp.rank, state: .kingInCheck)
            }
        }

        if selected.isValid {
            setTileHighlight(file: selected.file, rank: selected.rank, state: .selected)
            if let pNode = pieceNodes[selected.file][selected.rank] {
                var pos = pNode.position
                pos.y = Self.boardTopY + 0.008
                pNode.position = pos
            }
        }

        for m in legalMoves where m.to.isValid {
            setTileHighlight(file: m.to.file, rank: m.to.rank, state: m.isCapture ? .legalCapture : .legalMove)
        }
    }

    private func setTileHighlight(file: Int, rank: Int, state: TileHighlightState) {
        let node = highlightNodes[file][rank]
        if state == .normal {
            node.isHidden = true
            return
        }
        node.isHidden = false
        let mat = node.geometry?.firstMaterial
        switch state {
        case .selected:
            node.scale = SCNVector3(1.0, 1.0, 1.0)
            mat?.diffuse.contents = UIColor(red: 0.92, green: 0.74, blue: 0.24, alpha: 0.85)
        case .legalMove:
            node.scale = SCNVector3(0.45, 1.0, 0.45)
            mat?.diffuse.contents = UIColor(red: 0.22, green: 0.85, blue: 0.54, alpha: 0.90)
        case .legalCapture:
            node.scale = SCNVector3(1.0, 1.0, 1.0)
            mat?.diffuse.contents = UIColor(red: 0.90, green: 0.24, blue: 0.24, alpha: 0.90)
        case .lastMove:
            node.scale = SCNVector3(1.0, 1.0, 1.0)
            mat?.diffuse.contents = UIColor(red: 0.35, green: 0.62, blue: 0.92, alpha: 0.55)
        case .kingInCheck:
            node.scale = SCNVector3(1.04, 1.0, 1.04)
            mat?.diffuse.contents = UIColor(red: 0.98, green: 0.14, blue: 0.14, alpha: 0.95)
        case .normal:
            break
        }
    }

    private func updateTurnIndicator(_ turn: PieceColor) {
        if turn == .white {
            turnOrbMat.diffuse.contents = UIColor(red: 0.98, green: 0.95, blue: 0.88, alpha: 1.0)
            turnOrbMat.emission.contents = UIColor(red: 0.90, green: 0.82, blue: 0.58, alpha: 1.0)
        } else {
            turnOrbMat.diffuse.contents = UIColor(red: 0.16, green: 0.20, blue: 0.28, alpha: 1.0)
            turnOrbMat.emission.contents = UIColor(red: 0.84, green: 0.60, blue: 0.20, alpha: 1.0)
        }
    }

    func coordFromHitNode(_ node: SCNNode) -> BoardCoord? {
        var cur: SCNNode? = node
        while let n = cur {
            if let name = n.name, (name.hasPrefix("TILE_") || name.hasPrefix("PIECE_")) {
                let parts = name.split(separator: "_")
                if parts.count == 3, let f = Int(parts[1]), let r = Int(parts[2]) {
                    return BoardCoord(file: f, rank: r)
                }
            }
            cur = n.parent
        }
        return nil
    }
}
