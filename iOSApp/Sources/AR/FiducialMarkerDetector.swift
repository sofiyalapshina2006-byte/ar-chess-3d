import Foundation
import simd
import CoreVideo

/// Zero-dependency pure-Swift Fiducial AR Marker Detector & SceneKit 3D Pose Estimator.
/// Tracks the exact same 8x8 pure B&W AR_Chess_Marker on ANY iPhone (iOS 14+) using the
/// native camera Y-plane directly (no ARKit/LiDAR required!).
final class FiducialMarkerDetector {
    private static let innerTemplate: [[Int]] = [
        [1, 1, 1, 0, 1, 0],
        [1, 0, 1, 0, 0, 1],
        [0, 1, 0, 1, 1, 0],
        [1, 0, 1, 0, 1, 1],
        [0, 0, 1, 1, 0, 0],
        [1, 0, 0, 0, 1, 1]
    ]

    private var w: Int = 120
    private var h: Int = 160
    private var gray: [UInt8] = []
    private var integral: [Int] = []
    private var binary: [UInt8] = []
    private var visited: [Int] = []
    private var visitStamp: Int = 0
    private var queue: [Int] = []

    init(width: Int = 120, height: Int = 160) {
        resize(width: width, height: height)
    }

    func resize(width: Int, height: Int) {
        if w == width && h == height && gray.count == w * h { return }
        w = max(32, width)
        h = max(32, height)
        let n = w * h
        gray = Array(repeating: 0, count: n)
        integral = Array(repeating: 0, count: (w + 1) * (h + 1))
        binary = Array(repeating: 0, count: n)
        visited = Array(repeating: 0, count: n)
        queue = Array(repeating: 0, count: n)
        visitStamp = 0
    }

    /// Reads the Y (luminance) plane directly from a portrait-oriented iPhone AVCapture CVPixelBuffer.
    func fillGrayscale(from pixelBuffer: CVPixelBuffer, screenAspect: Float) {
        CVPixelBufferLockBaseAddress(pixelBuffer, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(pixelBuffer, .readOnly) }

        guard CVPixelBufferIsPlanar(pixelBuffer),
              let base = CVPixelBufferGetBaseAddressOfPlane(pixelBuffer, 0) else { return }
        let srcW = CVPixelBufferGetWidthOfPlane(pixelBuffer, 0)
        let srcH = CVPixelBufferGetHeightOfPlane(pixelBuffer, 0)
        let bytesPerRow = CVPixelBufferGetBytesPerRowOfPlane(pixelBuffer, 0)
        guard srcW > 16 && srcH > 16 else { return }

        let targetW = 120
        let targetH = max(96, min(200, Int(round(Float(targetW) / max(0.35, screenAspect)))))
        resize(width: targetW, height: targetH)

        // Aspect-fill crop matching AVCaptureVideoPreviewLayer (.resizeAspectFill)
        let srcAspect = Float(srcW) / Float(srcH)
        var cropW = Float(srcW)
        var cropH = Float(srcH)
        var offX: Float = 0
        var offY: Float = 0

        if srcAspect > screenAspect {
            cropW = Float(srcH) * screenAspect
            offX = (Float(srcW) - cropW) * 0.5
        } else {
            cropH = Float(srcW) / screenAspect
            offY = (Float(srcH) - cropH) * 0.5
        }

        let ptr = base.assumingMemoryBound(to: UInt8.self)
        for gy in 0..<h {
            let sy = min(srcH - 1, max(0, Int(offY + (Float(gy) + 0.5) / Float(h) * cropH)))
            let rowPtr = ptr.advanced(by: sy * bytesPerRow)
            let dstRow = gy * w
            for gx in 0..<w {
                let sx = min(srcW - 1, max(0, Int(offX + (Float(gx) + 0.5) / Float(w) * cropW)))
                gray[dstRow + gx] = rowPtr[sx]
            }
        }
    }

    /// Detects the 8x8 marker and returns its exact 3D camera-space SceneKit transform (right-handed).
    func detectPose(fovDegrees: Float, aspect: Float, markerSizeMeters: Float = 0.15) -> simd_float4x4? {
        guard gray.count == w * h else { return nil }

        buildAdaptiveBinary(windowHalf: 10, bias: 10)

        visitStamp += 1
        if visitStamp > 1_000_000 {
            visited = Array(repeating: 0, count: w * h)
            visitStamp = 1
        }

        let minArea = max(100, (w * h) / 140)
        let maxArea = (w * h) * 3 / 4
        let minDim = max(18, min(w, h) / 7)
        var borderPts: [SIMD2<Float>] = []
        borderPts.reserveCapacity(512)

        for sy in stride(from: 2, to: h - 2, by: 2) {
            let row = sy * w
            for sx in stride(from: 2, to: w - 2, by: 2) {
                let idx = row + sx
                if binary[idx] == 0 || visited[idx] == visitStamp { continue }

                var qHead = 0
                var qTail = 0
                queue[qTail] = idx; qTail += 1
                visited[idx] = visitStamp

                var minX = sx, maxX = sx, minY = sy, maxY = sy
                var area = 0
                borderPts.removeAll(keepingCapacity: true)

                while qHead < qTail {
                    let cur = queue[qHead]; qHead += 1
                    let cx = cur % w
                    let cy = cur / w
                    area += 1
                    if cx < minX { minX = cx }
                    if cx > maxX { maxX = cx }
                    if cy < minY { minY = cy }
                    if cy > maxY { maxY = cy }

                    var isEdge = false
                    if cx > 0 {
                        let n = cur - 1
                        if binary[n] != 0 { if visited[n] != visitStamp { visited[n] = visitStamp; queue[qTail] = n; qTail += 1 } }
                        else { isEdge = true }
                    } else { isEdge = true }

                    if cx < w - 1 {
                        let n = cur + 1
                        if binary[n] != 0 { if visited[n] != visitStamp { visited[n] = visitStamp; queue[qTail] = n; qTail += 1 } }
                        else { isEdge = true }
                    } else { isEdge = true }

                    if cy > 0 {
                        let n = cur - w
                        if binary[n] != 0 { if visited[n] != visitStamp { visited[n] = visitStamp; queue[qTail] = n; qTail += 1 } }
                        else { isEdge = true }
                    } else { isEdge = true }

                    if cy < h - 1 {
                        let n = cur + w
                        if binary[n] != 0 { if visited[n] != visitStamp { visited[n] = visitStamp; queue[qTail] = n; qTail += 1 } }
                        else { isEdge = true }
                    } else { isEdge = true }

                    if isEdge {
                        borderPts.append(SIMD2<Float>(Float(cx), Float(cy)))
                    }
                }

                let bw = maxX - minX + 1
                let bh = maxY - minY + 1
                if area < minArea || area > maxArea || bw < minDim || bh < minDim ||
                    Float(bw) > Float(w) * 0.96 || Float(bh) > Float(h) * 0.96 || borderPts.count < 20 {
                    continue
                }

                guard let quad = extractQuadCorners(borderPts),
                      let ordered = verifyAndOrientMarker(quad),
                      let pose = estimateSceneKitPose(orderedQuad: ordered, fovDegrees: fovDegrees, aspect: aspect, markerSize: markerSizeMeters) else {
                    continue
                }
                return pose
            }
        }
        return nil
    }

    private func buildAdaptiveBinary(windowHalf: Int, bias: Int) {
        let iw = w + 1
        for x in 0..<iw { integral[x] = 0 }

        for y in 0..<h {
            var rowSum = 0
            let gOff = y * w
            let iCur = (y + 1) * iw
            let iPrev = y * iw
            integral[iCur] = 0
            for x in 0..<w {
                rowSum += Int(gray[gOff + x])
                integral[iCur + x + 1] = integral[iPrev + x + 1] + rowSum
            }
        }

        for y in 0..<h {
            let y0 = max(0, y - windowHalf)
            let y1 = min(h - 1, y + windowHalf)
            let i0 = y0 * iw
            let i1 = (y1 + 1) * iw
            let gOff = y * w
            for x in 0..<w {
                let x0 = max(0, x - windowHalf)
                let x1 = min(w - 1, x + windowHalf)
                let count = (x1 - x0 + 1) * (y1 - y0 + 1)
                let sum = integral[i1 + x1 + 1] - integral[i0 + x1 + 1] - integral[i1 + x0] + integral[i0 + x0]
                let mean = sum / count
                binary[gOff + x] = Int(gray[gOff + x]) < (mean - bias) ? 1 : 0
            }
        }
    }

    private func extractQuadCorners(_ pts: [SIMD2<Float>]) -> [SIMD2<Float>]? {
        let n = pts.count
        var center = SIMD2<Float>(0, 0)
        for p in pts { center += p }
        center /= Float(n)

        var p0 = pts[0], bestD: Float = -1
        for p in pts {
            let d = simd_length_squared(p - center)
            if d > bestD { bestD = d; p0 = p }
        }
        var p2 = p0; bestD = -1
        for p in pts {
            let d = simd_length_squared(p - p0)
            if d > bestD { bestD = d; p2 = p }
        }
        if bestD < 100 { return nil }

        let diag = p2 - p0
        var p1 = p0, p3 = p0
        var maxCr: Float = -.greatestFiniteMagnitude
        var minCr: Float = .greatestFiniteMagnitude
        for p in pts {
            let rel = p - p0
            let cr = rel.x * diag.y - rel.y * diag.x
            if cr > maxCr { maxCr = cr; p1 = p }
            if cr < minCr { minCr = cr; p3 = p }
        }

        let diag2 = p3 - p1
        if simd_length_squared(diag2) < 100 { return nil }
        maxCr = -.greatestFiniteMagnitude
        minCr = .greatestFiniteMagnitude
        for p in pts {
            let rel = p - p1
            let cr = rel.x * diag2.y - rel.y * diag2.x
            if cr < minCr { minCr = cr; p0 = p }
            if cr > maxCr { maxCr = cr; p2 = p }
        }

        let winding = (p1.x - p0.x) * (p2.y - p1.y) - (p1.y - p0.y) * (p2.x - p1.x)
        if abs(winding) < 80 { return nil }
        return winding < 0 ? [p0, p3, p2, p1] : [p0, p1, p2, p3]
    }

    private func verifyAndOrientMarker(_ quad: [SIMD2<Float>]) -> [SIMD2<Float>]? {
        let src: [SIMD2<Float>] = [SIMD2(0, 0), SIMD2(8, 0), SIMD2(8, 8), SIMD2(0, 8)]
        guard let hm = solveHomography(src: src, dst: quad) else { return nil }

        var vals = Array(repeating: Array(repeating: Float(0), count: 8), count: 8)
        var minVal: Float = 255, maxVal: Float = 0

        for r in 0..<8 {
            for c in 0..<8 {
                let x = Double(c) + 0.5
                let y = Double(r) + 0.5
                let denom = hm[6] * x + hm[7] * y + 1.0
                if abs(denom) < 1e-6 { return nil }
                let ux = Int(round((hm[0] * x + hm[1] * y + hm[2]) / denom))
                let uy = Int(round((hm[3] * x + hm[4] * y + hm[5]) / denom))
                if ux < 1 || ux >= w - 1 || uy < 1 || uy >= h - 1 { return nil }

                var sum = 0
                for dy in -1...1 {
                    let rowOff = (uy + dy) * w
                    sum += Int(gray[rowOff + ux - 1]) + Int(gray[rowOff + ux]) + Int(gray[rowOff + ux + 1])
                }
                let val = Float(sum) / 9.0
                vals[r][c] = val
                if val < minVal { minVal = val }
                if val > maxVal { maxVal = val }
            }
        }

        if maxVal - minVal < 28 { return nil }
        let thresh = 0.5 * (minVal + maxVal)

        var bits = Array(repeating: Array(repeating: 0, count: 8), count: 8)
        for r in 0..<8 {
            for c in 0..<8 {
                bits[r][c] = vals[r][c] > thresh ? 1 : 0
            }
        }

        var borderDark = 0
        for i in 0..<8 {
            if bits[0][i] == 0 { borderDark += 1 }
            if bits[7][i] == 0 { borderDark += 1 }
        }
        for i in 1..<7 {
            if bits[i][0] == 0 { borderDark += 1 }
            if bits[i][7] == 0 { borderDark += 1 }
        }
        if borderDark < 24 { return nil }

        var bestHam = 99
        var bestRot = 0
        for rot in 0..<4 {
            var ham = 0
            for r in 0..<6 {
                for c in 0..<6 {
                    let expected: Int
                    switch rot {
                    case 0: expected = FiducialMarkerDetector.innerTemplate[r][c]
                    case 1: expected = FiducialMarkerDetector.innerTemplate[5 - c][r]
                    case 2: expected = FiducialMarkerDetector.innerTemplate[5 - r][5 - c]
                    default: expected = FiducialMarkerDetector.innerTemplate[c][5 - r]
                    }
                    if bits[r + 1][c + 1] != expected { ham += 1 }
                }
            }
            if ham < bestHam { bestHam = ham; bestRot = rot }
        }

        if bestHam > 5 { return nil }
        return (0..<4).map { quad[($0 + bestRot) % 4] }
    }

    private func estimateSceneKitPose(orderedQuad: [SIMD2<Float>], fovDegrees: Float, aspect: Float, markerSize: Float) -> simd_float4x4? {
        let half = markerSize * 0.5
        let tanHalf = tan(fovDegrees * 0.5 * Float.pi / 180.0)

        // SceneKit right-handed board plane: +X right, +Y out of paper, -Z toward top of marker (Black), +Z toward bottom (White)
        let markerPts: [SIMD2<Float>] = [
            SIMD2(-half, -half), // TL
            SIMD2( half, -half), // TR
            SIMD2( half,  half), // BR
            SIMD2(-half,  half)  // BL
        ]

        let camPts: [SIMD2<Float>] = orderedQuad.map { pt in
            let nx = (2.0 * (pt.x / Float(w)) - 1.0) * tanHalf * aspect
            let ny = (1.0 - 2.0 * (pt.y / Float(h))) * tanHalf
            return SIMD2(nx, ny)
        }

        guard let hm = solveHomography(src: markerPts, dst: camPts) else { return nil }

        // Since SceneKit camera looks along -Z, u = x/(-z), v = y/(-z)
        var h1 = SIMD3<Float>(Float(hm[0]), Float(hm[3]), Float(-hm[6]))
        var h2 = SIMD3<Float>(Float(hm[1]), Float(hm[4]), Float(-hm[7]))
        var h3 = SIMD3<Float>(Float(hm[2]), Float(hm[5]), -1.0)

        // Ensure board is in front of camera (T.z < 0 -> h3.z < 0)
        if h3.z > 0 {
            h1 = -h1; h2 = -h2; h3 = -h3
        }

        let len1 = simd_length(h1)
        let len2 = simd_length(h2)
        let scale = 0.5 * (len1 + len2)
        guard scale > 1e-4 && scale.isFinite else { return nil }

        let tCam = h3 / scale
        guard tCam.z < -0.14 && tCam.z > -2.8 && tCam.x.isFinite else { return nil }

        let xAxis = h1 / len1
        var zAxis = h2 / len2
        var yAxis = simd_cross(zAxis, xAxis)
        guard simd_length_squared(yAxis) > 1e-5 else { return nil }
        yAxis = simd_normalize(yAxis)
        zAxis = simd_normalize(simd_cross(xAxis, yAxis))

        return simd_float4x4(columns: (
            SIMD4<Float>(xAxis.x, xAxis.y, xAxis.z, 0),
            SIMD4<Float>(yAxis.x, yAxis.y, yAxis.z, 0),
            SIMD4<Float>(zAxis.x, zAxis.y, zAxis.z, 0),
            SIMD4<Float>(tCam.x,  tCam.y,  tCam.z,  1)
        ))
    }

    private func solveHomography(src: [SIMD2<Float>], dst: [SIMD2<Float>]) -> [Double]? {
        var a = Array(repeating: Array(repeating: 0.0, count: 8), count: 8)
        var b = Array(repeating: 0.0, count: 8)

        for i in 0..<4 {
            let x = Double(src[i].x), y = Double(src[i].y)
            let u = Double(dst[i].x), v = Double(dst[i].y)
            let r0 = 2 * i, r1 = r0 + 1
            a[r0] = [x, y, 1, 0, 0, 0, -u * x, -u * y]; b[r0] = u
            a[r1] = [0, 0, 0, x, y, 1, -v * x, -v * y]; b[r1] = v
        }

        for col in 0..<8 {
            var pivot = col
            var maxAbs = abs(a[col][col])
            for r in (col + 1)..<8 {
                let v = abs(a[r][col])
                if v > maxAbs { maxAbs = v; pivot = r }
            }
            if maxAbs < 1e-10 { return nil }
            if pivot != col {
                a.swapAt(col, pivot)
                b.swapAt(col, pivot)
            }
            let diag = a[col][col]
            for r in (col + 1)..<8 {
                let factor = a[r][col] / diag
                for k in col..<8 { a[r][k] -= factor * a[col][k] }
                b[r] -= factor * b[col]
            }
        }

        var sol = Array(repeating: 0.0, count: 8)
        for r in stride(from: 7, through: 0, by: -1) {
            var sum = b[r]
            for k in (r + 1)..<8 { sum -= a[r][k] * sol[k] }
            sol[r] = sum / a[r][r]
        }
        return sol
    }
}
