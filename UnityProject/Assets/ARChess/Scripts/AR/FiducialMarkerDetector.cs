using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARChess.AR
{
    /// <summary>
    /// Lightweight, zero-dependency pure-C# Fiducial AR Marker Detector & 3D Pose Estimator.
    /// Works on ANY Android 6.0+ and iOS camera without ARCore, ARKit, or Google Play Services!
    /// Detects the 8x8 pure black-and-white AR_Chess_Marker (1-cell solid black border + 6x6 code
    /// with 18/36 Hamming separation across all 4 rotations) and recovers exact 3D position & rotation.
    /// </summary>
    public class FiducialMarkerDetector
    {
        // Exact 6x6 inner pattern matching AR_Chess_Marker.png (1 = white, 0 = black)
        private static readonly int[,] InnerTemplate = new int[6, 6]
        {
            { 1, 1, 1, 0, 1, 0 },
            { 1, 0, 1, 0, 0, 1 },
            { 0, 1, 0, 1, 1, 0 },
            { 1, 0, 1, 0, 1, 1 },
            { 0, 0, 1, 1, 0, 0 },
            { 1, 0, 0, 0, 1, 1 }
        };

        private int _w;
        private int _h;
        private byte[] _gray;
        private int[] _integral;
        private byte[] _binary;
        private int[] _visited;
        private int _visitStamp;
        private int[] _queue;
        private readonly List<Vector2> _borderPts = new List<Vector2>(512);

        private readonly double[,] _matA = new double[8, 8];
        private readonly double[] _vecB = new double[8];
        private readonly double[] _hSol = new double[8];
        private readonly float[,] _cellVals = new float[8, 8];
        private readonly int[,] _cellBits = new int[8, 8];

        public FiducialMarkerDetector(int width, int height)
        {
            Resize(width, height);
        }

        public void Resize(int width, int height)
        {
            if (_w == width && _h == height && _gray != null) return;
            _w = Mathf.Max(32, width);
            _h = Mathf.Max(32, height);
            int n = _w * _h;
            _gray = new byte[n];
            _integral = new int[(_w + 1) * (_h + 1)];
            _binary = new byte[n];
            _visited = new int[n];
            _queue = new int[n];
            _visitStamp = 0;
        }

        public byte[] GrayBuffer => _gray;
        public int Width => _w;
        public int Height => _h;

        /// <summary>
        /// Samples a Unity WebCamTexture into the screen-aligned grayscale buffer so every pixel (gx, gy)
        /// matches the visible screen pixels 1-to-1 regardless of Android/iOS camera rotation or crop.
        /// </summary>
        public void FillGrayscaleFromWebCam(
            Color32[] pixels,
            int texW,
            int texH,
            float videoRotationAngle,
            bool verticallyMirrored,
            float screenW,
            float screenH,
            float rawDisplayW,
            float rawDisplayH)
        {
            if (pixels == null || pixels.Length < texW * texH) return;

            float rad = videoRotationAngle * Mathf.Deg2Rad;
            float cosA = Mathf.Cos(rad);
            float sinA = Mathf.Sin(rad);
            float invRawW = 1f / Mathf.Max(1f, rawDisplayW);
            float invRawH = 1f / Mathf.Max(1f, rawDisplayH);

            for (int gy = 0; gy < _h; gy++)
            {
                // Screen coord (+y UP)
                float sy = (0.5f - (gy + 0.5f) / _h) * screenH;
                int rowOff = gy * _w;

                for (int gx = 0; gx < _w; gx++)
                {
                    float sx = ((gx + 0.5f) / _w - 0.5f) * screenW;

                    // Inverse of RawImage rotation (-videoRotationAngle) -> rotate by +videoRotationAngle
                    float rx = sx * cosA - sy * sinA;
                    float ry = sx * sinA + sy * cosA;

                    float u = rx * invRawW + 0.5f;
                    float v = ry * invRawH + 0.5f;
                    if (verticallyMirrored) v = 1f - v;

                    int tx = Mathf.Clamp((int)(u * texW), 0, texW - 1);
                    int ty = Mathf.Clamp((int)(v * texH), 0, texH - 1);
                    Color32 c = pixels[ty * texW + tx];
                    // Fast luminance approximation
                    _gray[rowOff + gx] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);
                }
            }
        }

        /// <summary>
        /// Detects the 8x8 AR_Chess_Marker in the grayscale buffer and estimates its 3D pose in Unity world space.
        /// </summary>
        public bool TryDetectAndEstimatePose(
            Camera cam,
            float markerPhysicalSizeMeters,
            out Vector3 worldPos,
            out Quaternion worldRot,
            out Vector2[] detectedCorners)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;
            detectedCorners = null;

            if (cam == null || _gray == null) return false;

            BuildAdaptiveBinary(windowHalf: 10, bias: 10);

            _visitStamp++;
            if (_visitStamp > 1000000)
            {
                Array.Clear(_visited, 0, _visited.Length);
                _visitStamp = 1;
            }

            int minArea = Mathf.Max(100, (_w * _h) / 140);
            int maxArea = (_w * _h) * 3 / 4;
            int minDim = Mathf.Max(18, Mathf.Min(_w, _h) / 7);

            // Scan image with stride 2 to discover dark connected components quickly
            for (int sy = 2; sy < _h - 2; sy += 2)
            {
                int row = sy * _w;
                for (int sx = 2; sx < _w - 2; sx += 2)
                {
                    int idx = row + sx;
                    if (_binary[idx] == 0 || _visited[idx] == _visitStamp) continue;

                    // Flood fill dark connected component
                    int qHead = 0, qTail = 0;
                    _queue[qTail++] = idx;
                    _visited[idx] = _visitStamp;

                    int minX = sx, maxX = sx, minY = sy, maxY = sy;
                    int area = 0;
                    _borderPts.Clear();

                    while (qHead < qTail)
                    {
                        int cur = _queue[qHead++];
                        int cx = cur % _w;
                        int cy = cur / _w;
                        area++;

                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        bool isEdge = false;
                        // 4-neighbors
                        if (cx > 0)
                        {
                            int n = cur - 1;
                            if (_binary[n] != 0) { if (_visited[n] != _visitStamp) { _visited[n] = _visitStamp; _queue[qTail++] = n; } }
                            else isEdge = true;
                        }
                        else isEdge = true;

                        if (cx < _w - 1)
                        {
                            int n = cur + 1;
                            if (_binary[n] != 0) { if (_visited[n] != _visitStamp) { _visited[n] = _visitStamp; _queue[qTail++] = n; } }
                            else isEdge = true;
                        }
                        else isEdge = true;

                        if (cy > 0)
                        {
                            int n = cur - _w;
                            if (_binary[n] != 0) { if (_visited[n] != _visitStamp) { _visited[n] = _visitStamp; _queue[qTail++] = n; } }
                            else isEdge = true;
                        }
                        else isEdge = true;

                        if (cy < _h - 1)
                        {
                            int n = cur + _w;
                            if (_binary[n] != 0) { if (_visited[n] != _visitStamp) { _visited[n] = _visitStamp; _queue[qTail++] = n; } }
                            else isEdge = true;
                        }
                        else isEdge = true;

                        if (isEdge)
                        {
                            _borderPts.Add(new Vector2(cx, cy));
                        }
                    }

                    int bw = maxX - minX + 1;
                    int bh = maxY - minY + 1;
                    if (area < minArea || area > maxArea || bw < minDim || bh < minDim ||
                        bw > _w * 0.96f || bh > _h * 0.96f || _borderPts.Count < 20)
                    {
                        continue;
                    }

                    // Extract 4 outer corners of candidate quadrilateral
                    Vector2[] quad = ExtractQuadCorners(_borderPts);
                    if (quad == null) continue;

                    // Verify 8x8 fiducial pattern & find exact orientation (0..3)
                    if (VerifyAndOrientMarker(quad, out Vector2[] orderedQuad))
                    {
                        if (Estimate3DPose(cam, orderedQuad, markerPhysicalSizeMeters, out worldPos, out worldRot))
                        {
                            detectedCorners = orderedQuad;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private void BuildAdaptiveBinary(int windowHalf, int bias)
        {
            int iw = _w + 1;
            Array.Clear(_integral, 0, iw);

            for (int y = 0; y < _h; y++)
            {
                int rowSum = 0;
                int gOff = y * _w;
                int iCur = (y + 1) * iw;
                int iPrev = y * iw;
                _integral[iCur] = 0;

                for (int x = 0; x < _w; x++)
                {
                    rowSum += _gray[gOff + x];
                    _integral[iCur + x + 1] = _integral[iPrev + x + 1] + rowSum;
                }
            }

            for (int y = 0; y < _h; y++)
            {
                int y0 = Mathf.Max(0, y - windowHalf);
                int y1 = Mathf.Min(_h - 1, y + windowHalf);
                int i0 = y0 * iw;
                int i1 = (y1 + 1) * iw;
                int gOff = y * _w;

                for (int x = 0; x < _w; x++)
                {
                    int x0 = Mathf.Max(0, x - windowHalf);
                    int x1 = Mathf.Min(_w - 1, x + windowHalf);
                    int count = (x1 - x0 + 1) * (y1 - y0 + 1);
                    int sum = _integral[i1 + x1 + 1] - _integral[i0 + x1 + 1] - _integral[i1 + x0] + _integral[i0 + x0];
                    int mean = sum / count;
                    _binary[gOff + x] = _gray[gOff + x] < (mean - bias) ? (byte)1 : (byte)0;
                }
            }
        }

        private static Vector2[] ExtractQuadCorners(List<Vector2> pts)
        {
            int n = pts.Count;
            Vector2 center = Vector2.zero;
            for (int i = 0; i < n; i++) center += pts[i];
            center /= n;

            // 1. Farthest point from centroid -> p0
            Vector2 p0 = pts[0];
            float bestD = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = (pts[i] - center).sqrMagnitude;
                if (d > bestD) { bestD = d; p0 = pts[i]; }
            }

            // 2. Farthest point from p0 -> opposite corner p2
            Vector2 p2 = p0;
            bestD = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = (pts[i] - p0).sqrMagnitude;
                if (d > bestD) { bestD = d; p2 = pts[i]; }
            }
            if (bestD < 100f) return null;

            // 3. Extremes on both sides of diagonal (p0 -> p2) -> p1, p3
            Vector2 diag = p2 - p0;
            Vector2 p1 = p0, p3 = p0;
            float maxCross = float.MinValue, minCross = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Vector2 rel = pts[i] - p0;
                float cr = rel.x * diag.y - rel.y * diag.x;
                if (cr > maxCross) { maxCross = cr; p1 = pts[i]; }
                if (cr < minCross) { minCross = cr; p3 = pts[i]; }
            }

            // 4. Refinement pass along diagonal (p1 -> p3) -> re-pick sharp p0, p2
            Vector2 diag2 = p3 - p1;
            if (diag2.sqrMagnitude < 100f) return null;
            maxCross = float.MinValue;
            minCross = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Vector2 rel = pts[i] - p1;
                float cr = rel.x * diag2.y - rel.y * diag2.x;
                if (cr < minCross) { minCross = cr; p0 = pts[i]; }
                if (cr > maxCross) { maxCross = cr; p2 = pts[i]; }
            }

            // Ensure clockwise order in image coordinates (x right, y down): cross(p1-p0, p2-p1) > 0
            float winding = (p1.x - p0.x) * (p2.y - p1.y) - (p1.y - p0.y) * (p2.x - p1.x);
            if (Mathf.Abs(winding) < 80f) return null;

            if (winding < 0f)
                return new[] { p0, p3, p2, p1 };
            return new[] { p0, p1, p2, p3 };
        }

        private bool VerifyAndOrientMarker(Vector2[] quad, out Vector2[] orderedQuad)
        {
            orderedQuad = null;

            // Solve homography from 8x8 marker space [0..8]x[0..8] -> detected image quad
            Vector2[] src =
            {
                new Vector2(0f, 0f),
                new Vector2(8f, 0f),
                new Vector2(8f, 8f),
                new Vector2(0f, 8f)
            };

            if (!SolveHomography(src, quad, out double[] h)) return false;

            float minVal = 255f, maxVal = 0f;
            for (int r = 0; r < 8; r++)
            {
                for (int c = 0; c < 8; c++)
                {
                    double x = c + 0.5;
                    double y = r + 0.5;
                    double denom = h[6] * x + h[7] * y + 1.0;
                    if (Math.Abs(denom) < 1e-6) return false;
                    int ux = (int)Math.Round((h[0] * x + h[1] * y + h[2]) / denom);
                    int uy = (int)Math.Round((h[3] * x + h[4] * y + h[5]) / denom);
                    if (ux < 1 || ux >= _w - 1 || uy < 1 || uy >= _h - 1) return false;

                    // Average 3x3 patch around cell center for strong noise immunity
                    int sum =
                        _gray[(uy - 1) * _w + (ux - 1)] + _gray[(uy - 1) * _w + ux] + _gray[(uy - 1) * _w + (ux + 1)] +
                        _gray[uy * _w + (ux - 1)]       + _gray[uy * _w + ux]       + _gray[uy * _w + (ux + 1)] +
                        _gray[(uy + 1) * _w + (ux - 1)] + _gray[(uy + 1) * _w + ux] + _gray[(uy + 1) * _w + (ux + 1)];
                    float val = sum / 9f;
                    _cellVals[r, c] = val;
                    if (val < minVal) minVal = val;
                    if (val > maxVal) maxVal = val;
                }
            }

            // Require clear contrast between dark and light cells
            if (maxVal - minVal < 28f) return false;

            float thresh = 0.5f * (minVal + maxVal);
            for (int r = 0; r < 8; r++)
            {
                for (int c = 0; c < 8; c++)
                {
                    _cellBits[r, c] = _cellVals[r, c] > thresh ? 1 : 0;
                }
            }

            // Verify outer 1-cell border is solid black (at least 24 of 28 border cells dark)
            int borderDark = 0;
            for (int i = 0; i < 8; i++)
            {
                if (_cellBits[0, i] == 0) borderDark++;
                if (_cellBits[7, i] == 0) borderDark++;
            }
            for (int i = 1; i < 7; i++)
            {
                if (_cellBits[i, 0] == 0) borderDark++;
                if (_cellBits[i, 7] == 0) borderDark++;
            }
            if (borderDark < 24) return false;

            // Match 6x6 inner code across all 4 rotations (rotations have 18/36 Hamming distance!)
            int bestHam = 99;
            int bestRot = 0;
            for (int rot = 0; rot < 4; rot++)
            {
                int ham = 0;
                for (int r = 0; r < 6; r++)
                {
                    for (int c = 0; c < 6; c++)
                    {
                        int bit = _cellBits[r + 1, c + 1];
                        int expected = GetRotatedTemplateBit(r, c, rot);
                        if (bit != expected) ham++;
                    }
                }
                if (ham < bestHam)
                {
                    bestHam = ham;
                    bestRot = rot;
                }
            }

            // Allow up to 5 bit errors (out of 36) under harsh glare/tilt; wrong rotations differ by ~18 bits!
            if (bestHam > 5) return false;

            // Rotate corners so orderedQuad[0] = TL, [1] = TR, [2] = BR, [3] = BL of canonical marker!
            orderedQuad = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                orderedQuad[i] = quad[(i + bestRot) % 4];
            }
            return true;
        }

        private static int GetRotatedTemplateBit(int r, int c, int rotCW)
        {
            // rotCW = number of 90-deg clockwise rotations applied to the observed marker
            return rotCW switch
            {
                0 => InnerTemplate[r, c],
                1 => InnerTemplate[5 - c, r],
                2 => InnerTemplate[5 - r, 5 - c],
                _ => InnerTemplate[c, 5 - r]
            };
        }

        private bool Estimate3DPose(
            Camera cam,
            Vector2[] orderedQuad,
            float markerSizeMeters,
            out Vector3 worldPos,
            out Quaternion worldRot)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;

            float half = markerSizeMeters * 0.5f;
            float tanHalfFov = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float aspect = cam.aspect;

            // Marker plane local coordinates (X right, Z toward top of marker, Y normal out of paper)
            Vector2[] markerPlanePts =
            {
                new Vector2(-half,  half), // TL
                new Vector2( half,  half), // TR
                new Vector2( half, -half), // BR
                new Vector2(-half, -half)  // BL
            };

            // Convert screen buffer coords to Unity normalized camera plane (u = x/z right, v = y/z up)
            Vector2[] camNormPts = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                float nx = (2f * (orderedQuad[i].x / _w) - 1f) * tanHalfFov * aspect;
                float ny = (1f - 2f * (orderedQuad[i].y / _h)) * tanHalfFov;
                camNormPts[i] = new Vector2(nx, ny);
            }

            if (!SolveHomography(markerPlanePts, camNormPts, out double[] h)) return false;

            // Column 0 = scale * X_axis, Column 1 = scale * Z_axis, Column 2 = scale * T_cam
            Vector3 h1 = new Vector3((float)h[0], (float)h[3], (float)h[6]);
            Vector3 h2 = new Vector3((float)h[1], (float)h[4], (float)h[7]);
            Vector3 h3 = new Vector3((float)h[2], (float)h[5], 1.0f);

            // Ensure marker is in front of camera (+Z)
            if (h3.z < 0f)
            {
                h1 = -h1; h2 = -h2; h3 = -h3;
            }

            float len1 = h1.magnitude;
            float len2 = h2.magnitude;
            float scale = 0.5f * (len1 + len2);
            if (scale < 1e-4f || float.IsNaN(scale)) return false;

            Vector3 tCam = h3 / scale;
            if (tCam.z < 0.14f || tCam.z > 2.8f || float.IsNaN(tCam.x)) return false;

            Vector3 xAxis = h1 / len1;
            Vector3 zAxis = h2 / len2;
            // In Unity left-handed coords: Cross(Z, X) = +Y (pointing OUT of paper toward camera!)
            Vector3 yAxis = Vector3.Cross(zAxis, xAxis);
            if (yAxis.sqrMagnitude < 1e-5f) return false;
            yAxis.Normalize();
            // Re-orthogonalize Z so LookRotation is exact
            zAxis = Vector3.Cross(xAxis, yAxis).normalized;

            Quaternion camSpaceRot = Quaternion.LookRotation(zAxis, yAxis);
            worldPos = cam.transform.TransformPoint(tCam);
            worldRot = cam.transform.rotation * camSpaceRot;
            return true;
        }

        private bool SolveHomography(Vector2[] src, Vector2[] dst, out double[] h)
        {
            h = _hSol;
            for (int i = 0; i < 4; i++)
            {
                double x = src[i].x, y = src[i].y;
                double u = dst[i].x, v = dst[i].y;
                int r0 = 2 * i;
                int r1 = r0 + 1;

                _matA[r0, 0] = x; _matA[r0, 1] = y; _matA[r0, 2] = 1; _matA[r0, 3] = 0;
                _matA[r0, 4] = 0; _matA[r0, 5] = 0; _matA[r0, 6] = -u * x; _matA[r0, 7] = -u * y;
                _vecB[r0] = u;

                _matA[r1, 0] = 0; _matA[r1, 1] = 0; _matA[r1, 2] = 0; _matA[r1, 3] = x;
                _matA[r1, 4] = y; _matA[r1, 5] = 1; _matA[r1, 6] = -v * x; _matA[r1, 7] = -v * y;
                _vecB[r1] = v;
            }

            // Gaussian elimination with partial pivoting (8x8)
            for (int col = 0; col < 8; col++)
            {
                int pivot = col;
                double maxAbs = Math.Abs(_matA[col, col]);
                for (int r = col + 1; r < 8; r++)
                {
                    double a = Math.Abs(_matA[r, col]);
                    if (a > maxAbs) { maxAbs = a; pivot = r; }
                }
                if (maxAbs < 1e-10) return false;

                if (pivot != col)
                {
                    for (int k = col; k < 8; k++)
                    {
                        double tmp = _matA[col, k]; _matA[col, k] = _matA[pivot, k]; _matA[pivot, k] = tmp;
                    }
                    double tb = _vecB[col]; _vecB[col] = _vecB[pivot]; _vecB[pivot] = tb;
                }

                double diag = _matA[col, col];
                for (int r = col + 1; r < 8; r++)
                {
                    double factor = _matA[r, col] / diag;
                    for (int k = col; k < 8; k++) _matA[r, k] -= factor * _matA[col, k];
                    _vecB[r] -= factor * _vecB[col];
                }
            }

            for (int r = 7; r >= 0; r--)
            {
                double sum = _vecB[r];
                for (int k = r + 1; k < 8; k++) sum -= _matA[r, k] * _hSol[k];
                _hSol[r] = sum / _matA[r, r];
            }

            return true;
        }
    }
}
