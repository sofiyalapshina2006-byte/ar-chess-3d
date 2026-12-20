import math
import os
import struct
import wave
import numpy as np
import cv2
from PIL import Image, ImageDraw, ImageFont

ROOT = r"c:\Users\New\Desktop\HACKATON"
MARKER_DIR = os.path.join(ROOT, "AR_Chess_Marker")
PROJ_DIR = os.path.join(ROOT, "AR_Chess_Project")
UNITY_ASSETS = os.path.join(PROJ_DIR, "UnityProject", "Assets", "ARChess")

for d in [
    MARKER_DIR,
    os.path.join(UNITY_ASSETS, "Markers"),
    os.path.join(UNITY_ASSETS, "Models"),
    os.path.join(UNITY_ASSETS, "Video"),
    os.path.join(UNITY_ASSETS, "Audio"),
    os.path.join(UNITY_ASSETS, "Textures"),
]:
    os.makedirs(d, exist_ok=True)


def get_font(size, bold=True):
    candidates = [
        r"C:\Windows\Fonts\segoeuib.ttf" if bold else r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\arialbd.ttf" if bold else r"C:\Windows\Fonts\arial.ttf",
        r"C:\Windows\Fonts\calibrib.ttf" if bold else r"C:\Windows\Fonts\calibri.ttf",
    ]
    for c in candidates:
        if os.path.exists(c):
            return ImageFont.truetype(c, size)
    return ImageFont.load_default()


# =====================================================================
# 1. PURE BLACK & WHITE FIDUCIAL AR MARKER (NO TEXT, A4 READY, UNIVERSAL)
#    Works on ANY Android 6+ / iOS camera without ARCore or ARKit!
# =====================================================================
FIDUCIAL_INNER_6x6 = [
    [1, 1, 1, 0, 1, 0],
    [1, 0, 1, 0, 0, 1],
    [0, 1, 0, 1, 1, 0],
    [1, 0, 1, 0, 1, 1],
    [0, 0, 1, 1, 0, 0],
    [1, 0, 0, 0, 1, 1],
]


def generate_ar_marker():
    W = 1024
    BLACK = (0, 0, 0)
    WHITE = (255, 255, 255)
    cell = W // 8  # 128px per cell -> razor sharp at any print size or distance!

    img = Image.new("RGB", (W, W), BLACK)
    draw = ImageDraw.Draw(img)

    # Outer 1-cell solid black border is already filled by background (cells 0 and 7).
    # Fill inner 6x6 fiducial code cells (1 = pure white, 0 = pure black).
    for r in range(6):
        for c in range(6):
            if FIDUCIAL_INNER_6x6[r][c] == 1:
                x0 = (c + 1) * cell
                y0 = (r + 1) * cell
                draw.rectangle([x0, y0, x0 + cell - 1, y0 + cell - 1], fill=WHITE)

    marker_path_1 = os.path.join(MARKER_DIR, "AR_Chess_Marker.png")
    marker_path_2 = os.path.join(UNITY_ASSETS, "Markers", "AR_Chess_Marker.png")
    img.save(marker_path_1, "PNG")
    img.save(marker_path_2, "PNG")

    # Clean A4 Printable Sheet (2480x3508 @ 300 DPI) — pure white paper, ZERO text,
    # centered 15cm x 15cm (1772x1772 px) pure black-and-white fiducial AR marker!
    a4 = Image.new("RGB", (2480, 3508), WHITE)
    marker_print = img.resize((1772, 1772), Image.Resampling.NEAREST)
    mx0 = (2480 - 1772) // 2
    my0 = (3508 - 1772) // 2
    a4.paste(marker_print, (mx0, my0))

    a4_path = os.path.join(MARKER_DIR, "AR_Chess_Marker_A4_Print.png")
    a4.save(a4_path, "PNG", dpi=(300, 300))
    print(f"[AR Marker Fiducial B&W] Saved 1024x1024 marker & text-free A4 sheet: {a4_path}")
    return img


# =====================================================================
# 2. SCULPTED 3D STAUNTON CHESS PIECES (.OBJ MESHES - VERIFIED OUTWARD NORMALS)
# =====================================================================
class ObjBuilder:
    def __init__(self):
        self.verts = []
        self.uvs = []
        self.faces = []

    def _add_oriented_tri(self, i0, i1, i2, ref_outward_dir):
        v0 = np.array(self.verts[i0 - 1], dtype=np.float64)
        v1 = np.array(self.verts[i1 - 1], dtype=np.float64)
        v2 = np.array(self.verts[i2 - 1], dtype=np.float64)
        n = np.cross(v1 - v0, v2 - v0)
        if np.dot(n, ref_outward_dir) >= 0.0:
            self.faces.append((i0, i1, i2))
        else:
            self.faces.append((i0, i2, i1))

    def add_lathe(self, profile, segs=32, y_offset=0.0):
        """profile: list of (radius, height), right-handed CCW outward normals"""
        base_v = len(self.verts) + 1
        rows = len(profile)
        max_h = max(p[1] for p in profile) if profile else 1.0
        for r_idx, (rad, h) in enumerate(profile):
            v_coord = h / max(max_h, 1e-4)
            for s in range(segs):
                ang = 2.0 * math.pi * s / segs
                x = rad * math.cos(ang)
                z = rad * math.sin(ang)
                self.verts.append((x, h + y_offset, z))
                self.uvs.append((s / segs, v_coord))

        for r_idx in range(rows - 1):
            for s in range(segs):
                sn = (s + 1) % segs
                a = base_v + r_idx * segs + s
                b = base_v + r_idx * segs + sn
                c = base_v + (r_idx + 1) * segs + sn
                d = base_v + (r_idx + 1) * segs + s
                # Outward CCW winding: (a, d, c) and (a, c, b)
                self.faces.append((a, d, c))
                self.faces.append((a, c, b))

        # Bottom cap (outward normal = -Y)
        center_b = len(self.verts) + 1
        self.verts.append((0.0, profile[0][1] + y_offset, 0.0))
        self.uvs.append((0.5, 0.0))
        for s in range(segs):
            sn = (s + 1) % segs
            self._add_oriented_tri(center_b, base_v + s, base_v + sn, np.array([0.0, -1.0, 0.0]))

        # Top cap (outward normal = +Y)
        center_t = len(self.verts) + 1
        self.verts.append((0.0, profile[-1][1] + y_offset, 0.0))
        self.uvs.append((0.5, 1.0))
        top_start = base_v + (rows - 1) * segs
        for s in range(segs):
            sn = (s + 1) % segs
            self._add_oriented_tri(center_t, top_start + sn, top_start + s, np.array([0.0, 1.0, 0.0]))

    def add_box(self, cx, cy, cz, sx, sy, sz, rot_y=0.0):
        hx, hy, hz = sx / 2.0, sy / 2.0, sz / 2.0
        local = [
            (-hx, -hy, -hz), (hx, -hy, -hz), (hx, hy, -hz), (-hx, hy, -hz),
            (-hx, -hy, hz),  (hx, -hy, hz),  (hx, hy, hz),  (-hx, hy, hz),
        ]
        ca, sa = math.cos(rot_y), math.sin(rot_y)
        base = len(self.verts) + 1
        center = np.array([cx, cy, cz], dtype=np.float64)
        for x, y, z in local:
            rx = x * ca - z * sa + cx
            rz = x * sa + z * ca + cz
            self.verts.append((rx, y + cy, rz))
            self.uvs.append((0.5, 0.5))
        quads = [
            (0, 3, 2, 1), (4, 5, 6, 7),
            (0, 1, 5, 4), (2, 3, 7, 6),
            (0, 4, 7, 3), (1, 2, 6, 5),
        ]
        for q0, q1, q2, q3 in quads:
            fc = (
                np.array(self.verts[base + q0 - 1]) +
                np.array(self.verts[base + q1 - 1]) +
                np.array(self.verts[base + q2 - 1]) +
                np.array(self.verts[base + q3 - 1])
            ) * 0.25
            out_dir = fc - center
            self._add_oriented_tri(base + q0, base + q1, base + q2, out_dir)
            self._add_oriented_tri(base + q0, base + q2, base + q3, out_dir)

    def add_extruded_profile(self, pts_2d, half_thick, y_offset=0.0, z_center=0.0):
        """Extrudes a closed 2D polygon in (y, z) along x in [-half_thick, +half_thick] with outward normals."""
        n = len(pts_2d)
        # Ensure consistent 2D polygon orientation in (y, z)
        signed_2d = 0.0
        for i in range(n):
            j = (i + 1) % n
            signed_2d += pts_2d[i][0] * pts_2d[j][1] - pts_2d[j][0] * pts_2d[i][1]
        if signed_2d < 0:
            pts_2d = list(reversed(pts_2d))

        cy = sum(p[0] for p in pts_2d) / n
        cz = sum(p[1] for p in pts_2d) / n
        layers = [
            (-half_thick, 0.72),
            (-half_thick * 0.62, 1.0),
            (half_thick * 0.62, 1.0),
            (half_thick, 0.72),
        ]
        ring_starts = []
        for lx, sc in layers:
            ring_starts.append(len(self.verts) + 1)
            for py, pz in pts_2d:
                ny = cy + (py - cy) * sc + y_offset
                nz = cz + (pz - cz) * sc + z_center
                self.verts.append((lx, ny, nz))
                self.uvs.append((0.5, ny))

        # Side quads: compute outward normal perpendicular to edge in (y, z) plane (and x taper)
        for l_idx in range(len(layers) - 1):
            r0 = ring_starts[l_idx]
            r1 = ring_starts[l_idx + 1]
            for i in range(n):
                inext = (i + 1) % n
                # Edge vector in (y, z) for CCW polygon -> outward normal in (y, z) is (dz, -dy)
                dy = pts_2d[inext][0] - pts_2d[i][0]
                dz = pts_2d[inext][1] - pts_2d[i][1]
                out_dir = np.array([0.0, dz, -dy], dtype=np.float64)
                self._add_oriented_tri(r0 + i, r0 + inext, r1 + inext, out_dir)
                self._add_oriented_tri(r0 + i, r1 + inext, r1 + i, out_dir)

        # Left cap (-X outward)
        cl = len(self.verts) + 1
        self.verts.append((-half_thick * 1.06, cy + y_offset, cz + z_center))
        self.uvs.append((0.5, 0.5))
        r0 = ring_starts[0]
        for i in range(n):
            inext = (i + 1) % n
            self._add_oriented_tri(cl, r0 + i, r0 + inext, np.array([-1.0, 0.0, 0.0]))

        # Right cap (+X outward)
        cr = len(self.verts) + 1
        self.verts.append((half_thick * 1.06, cy + y_offset, cz + z_center))
        self.uvs.append((0.5, 0.5))
        r_last = ring_starts[-1]
        for i in range(n):
            inext = (i + 1) % n
            self._add_oriented_tri(cr, r_last + i, r_last + inext, np.array([1.0, 0.0, 0.0]))

    def compute_signed_volume(self):
        vol = 0.0
        for a, b, c in self.faces:
            v0 = np.array(self.verts[a - 1], dtype=np.float64)
            v1 = np.array(self.verts[b - 1], dtype=np.float64)
            v2 = np.array(self.verts[c - 1], dtype=np.float64)
            vol += np.dot(v0, np.cross(v1, v2)) / 6.0
        return vol

    def save(self, path, name="Piece"):
        vol = self.compute_signed_volume()
        assert vol > 0.0, f"Mesh {name} has inverted normals! signed_volume={vol}"
        with open(path, "w", encoding="utf-8") as f:
            f.write(f"# Sculpted Staunton 3D Chess Piece: {name} (verified outward signed_vol={vol:.4f})\n")
            f.write(f"o {name}\n")
            for x, y, z in self.verts:
                f.write(f"v {x:.5f} {y:.5f} {z:.5f}\n")
            for u, v in self.uvs:
                f.write(f"vt {u:.4f} {v:.4f}\n")
            for a, b, c in self.faces:
                f.write(f"f {a}/{a} {b}/{b} {c}/{c}\n")
        print(f"  [OBJ OK] {name:6s}: {len(self.verts):4d} verts, {len(self.faces):4d} tris, signed_vol=+{vol:.4f}")


def generate_chess_models():
    models_dir = os.path.join(UNITY_ASSETS, "Models")

    # 1. PAWN (height ~1.05)
    pawn = ObjBuilder()
    p_prof = [
        (0.34, 0.00), (0.35, 0.05), (0.31, 0.11), (0.27, 0.16),
        (0.28, 0.21), (0.21, 0.27), (0.15, 0.44), (0.12, 0.58),
        (0.19, 0.63), (0.13, 0.68),
    ]
    # Spherical head
    for i in range(11):
        ang = -math.pi / 2.2 + (math.pi * 0.96) * (i / 10.0)
        p_prof.append((max(0.02, 0.19 * math.cos(ang)), 0.85 + 0.19 * math.sin(ang)))
    pawn.add_lathe(p_prof, segs=28)
    pawn.save(os.path.join(models_dir, "Pawn.obj"), "Pawn")

    # 2. ROOK (height ~1.22)
    rook = ObjBuilder()
    r_prof = [
        (0.37, 0.00), (0.38, 0.06), (0.34, 0.13), (0.29, 0.18),
        (0.30, 0.24), (0.23, 0.30), (0.20, 0.55), (0.18, 0.82),
        (0.25, 0.90), (0.28, 0.96), (0.28, 1.07), (0.19, 1.07), (0.19, 1.00),
    ]
    rook.add_lathe(r_prof, segs=32)
    # 6 crenellation battlements around the top!
    for i in range(6):
        ang = 2.0 * math.pi * i / 6.0
        bx = 0.235 * math.cos(ang)
        bz = 0.235 * math.sin(ang)
        rook.add_box(bx, 1.13, bz, 0.10, 0.14, 0.15, rot_y=-ang)
    rook.save(os.path.join(models_dir, "Rook.obj"), "Rook")

    # 3. KNIGHT (height ~1.35)
    knight = ObjBuilder()
    k_base = [
        (0.37, 0.00), (0.38, 0.06), (0.34, 0.13), (0.29, 0.19),
        (0.30, 0.25), (0.24, 0.32), (0.25, 0.38), (0.21, 0.42),
    ]
    knight.add_lathe(k_base, segs=28)
    # Sculpted Staunton horse silhouette in (y, z) facing +Z
    horse_pts = [
        (0.38, -0.17), (0.52, -0.23), (0.72, -0.25), (0.94, -0.21),
        (1.14, -0.14), (1.30, -0.05), (1.37, 0.02),  (1.26, 0.08),
        (1.18, 0.16),  (1.06, 0.27),  (0.95, 0.33),  (0.86, 0.29),
        (0.85, 0.18),  (0.92, 0.10),  (0.78, 0.08),  (0.60, 0.17),
        (0.42, 0.19),  (0.38, 0.12),
    ]
    knight.add_extruded_profile(horse_pts, half_thick=0.145, y_offset=0.0, z_center=0.0)
    # Sculpted ears
    knight.add_box(-0.07, 1.32, -0.02, 0.05, 0.13, 0.07, rot_y=0.1)
    knight.add_box(0.07, 1.32, -0.02, 0.05, 0.13, 0.07, rot_y=-0.1)
    knight.save(os.path.join(models_dir, "Knight.obj"), "Knight")

    # 4. BISHOP (height ~1.48)
    bishop = ObjBuilder()
    b_prof = [
        (0.37, 0.00), (0.38, 0.06), (0.34, 0.13), (0.29, 0.19),
        (0.30, 0.25), (0.22, 0.32), (0.16, 0.56), (0.14, 0.78),
        (0.22, 0.84), (0.16, 0.90), (0.22, 1.00), (0.23, 1.12),
        (0.19, 1.24), (0.11, 1.34), (0.04, 1.38),
        (0.08, 1.43), (0.07, 1.48), (0.02, 1.51),
    ]
    bishop.add_lathe(b_prof, segs=32)
    bishop.save(os.path.join(models_dir, "Bishop.obj"), "Bishop")

    # 5. QUEEN (height ~1.68)
    queen = ObjBuilder()
    q_prof = [
        (0.39, 0.00), (0.40, 0.07), (0.36, 0.14), (0.30, 0.20),
        (0.32, 0.27), (0.23, 0.34), (0.17, 0.64), (0.15, 0.96),
        (0.24, 1.03), (0.26, 1.08), (0.18, 1.14),
        (0.22, 1.26), (0.29, 1.42), (0.25, 1.46),
        (0.18, 1.44), (0.16, 1.50), (0.08, 1.56),
        (0.10, 1.63), (0.08, 1.69), (0.02, 1.72),
    ]
    queen.add_lathe(q_prof, segs=32)
    # 8 crown points around coronet
    for i in range(8):
        ang = 2.0 * math.pi * i / 8.0
        qx = 0.265 * math.cos(ang)
        qz = 0.265 * math.sin(ang)
        queen.add_box(qx, 1.50, qz, 0.055, 0.12, 0.055, rot_y=-ang)
    queen.save(os.path.join(models_dir, "Queen.obj"), "Queen")

    # 6. KING (height ~1.90)
    king = ObjBuilder()
    ki_prof = [
        (0.41, 0.00), (0.42, 0.07), (0.38, 0.15), (0.32, 0.22),
        (0.34, 0.29), (0.24, 0.36), (0.18, 0.70), (0.16, 1.06),
        (0.26, 1.13), (0.28, 1.19), (0.19, 1.25),
        (0.24, 1.38), (0.30, 1.54), (0.26, 1.60),
        (0.16, 1.64), (0.07, 1.66),
    ]
    king.add_lathe(ki_prof, segs=32)
    # Royal 3D Cross on top!
    king.add_box(0.0, 1.79, 0.0, 0.075, 0.28, 0.075)
    king.add_box(0.0, 1.82, 0.0, 0.22, 0.075, 0.075)
    king.save(os.path.join(models_dir, "King.obj"), "King")
    print("[3D Models] Generated all 6 sculpted Staunton .obj chess piece models!")


# =====================================================================
# 3. ANIMATED MP4 TUTORIAL / PROMO VIDEO (FOR UI & 3D AR SCREEN)
# =====================================================================
def generate_promo_video(marker_pil):
    video_path = os.path.join(UNITY_ASSETS, "Video", "ARChessIntro.mp4")
    W, H = 960, 540
    fps = 24
    total_frames = fps * 10  # 10 crisp seconds loopable

    fourcc = cv2.VideoWriter_fourcc(*"mp4v")
    writer = cv2.VideoWriter(video_path, fourcc, fps, (W, H))
    assert writer.isOpened(), "Failed to open VideoWriter"

    f_big = get_font(54, bold=True)
    f_med = get_font(32, bold=True)
    f_sm = get_font(22, bold=False)
    f_badge = get_font(20, bold=True)
    marker_thumb = marker_pil.resize((250, 250), Image.Resampling.LANCZOS)

    for fi in range(total_frames):
        t = fi / fps
        frame = Image.new("RGB", (W, H), (14, 18, 28))
        draw = ImageDraw.Draw(frame)

        # Animated luxury gradient bands & subtle grid
        for y in range(0, H, 18):
            shade = int(14 + 14 * math.sin(y / 140.0 + t * 1.4))
            draw.line([(0, y), (W, y)], fill=(shade, shade + 6, shade + 18), width=2)
        for x in range(0, W, 60):
            draw.line([(x, 0), (x, H)], fill=(22, 28, 42), width=1)

        # Top glowing progress bar & header
        draw.rectangle([0, 0, W, 56], fill=(10, 13, 22))
        draw.rectangle([0, 54, int(W * (fi / total_frames)), 58], fill=(224, 178, 72))
        draw.text((28, 28), "AR CHESS • FIREBASE MULTIPLAYER", fill=(235, 196, 98), font=f_badge, anchor="lm")
        draw.text((W - 28, 28), "ANDROID APK  •  iOS IPA", fill=(150, 175, 210), font=f_badge, anchor="rm")

        if t < 3.0:
            # CHAPTER 1: Title & Animated 3D-style Chessboard
            p = t / 3.0
            cx, cy = W // 2, 330
            # Draw perspective chessboard preview
            for r in range(6):
                for c in range(6):
                    s = 36 + r * 6
                    ox = cx + (c - 3) * s
                    oy = 230 + r * 36
                    col = (232, 224, 206) if (r + c) % 2 == 0 else (38, 46, 62)
                    if r == 3 and c == 3:
                        col = (72, 196, 136)
                    draw.rectangle([ox, oy, ox + s - 2, oy + 34], fill=col)
            # Animated golden crown bounce
            bob = int(math.sin(t * 5.0) * 10)
            draw.text((W // 2, 118 + bob), "AR ШАХМАТЫ 3D", fill=(252, 248, 238), font=f_big, anchor="mm")
            draw.text((W // 2, 176), "Живая 3D партия на AR-метке через Firebase", fill=(224, 182, 82), font=f_med, anchor="mm")

        elif t < 6.5:
            # CHAPTER 2: Scan Marker -> Board Appears
            lt = (t - 3.0) / 3.5
            draw.text((W // 2, 102), "ШАГ 1: НАВЕДИТЕ КАМЕРУ НА МЕТКУ", fill=(250, 246, 236), font=f_med, anchor="mm")
            mx, my = 140, 165
            frame.paste(marker_thumb, (mx, my))
            # Animated AR scanning laser line over marker
            ly = my + int(((math.sin(t * 5.5) + 1) * 0.5) * 246)
            draw.line([(mx - 10, ly), (mx + 260, ly)], fill=(60, 235, 165), width=5)
            # Corner brackets
            for bx, by, dx, dy in [(mx, my, 1, 1), (mx + 250, my, -1, 1), (mx, my + 250, 1, -1), (mx + 250, my + 250, -1, -1)]:
                draw.line([(bx, by), (bx + dx * 32, by)], fill=(235, 190, 74), width=5)
                draw.line([(bx, by), (bx, by + dy * 32)], fill=(235, 190, 74), width=5)

            # Right panel: Status readout
            rx = 460
            draw.rounded_rectangle([rx, 165, W - 60, 415], radius=18, fill=(22, 29, 44), outline=(72, 196, 136), width=3)
            draw.text((rx + 28, 210), "ARCore + ARKit Tracking", fill=(92, 230, 168), font=f_med, anchor="lm")
            draw.text((rx + 28, 265), "• Метка распознана мгновенно", fill=(235, 238, 245), font=f_sm, anchor="lm")
            draw.text((rx + 28, 305), "• 3D фигуры появляются на доске", fill=(235, 238, 245), font=f_sm, anchor="lm")
            draw.text((rx + 28, 345), "• Нажимайте на фигуру и клетку", fill=(235, 238, 245), font=f_sm, anchor="lm")
            pct = int(min(100, lt * 125))
            draw.rectangle([rx + 28, 378, rx + 28 + int(3.8 * pct), 394], fill=(72, 196, 136))

        else:
            # CHAPTER 3: Firebase 2-Player Sync (White vs Black)
            lt = (t - 6.5) / 3.5
            draw.text((W // 2, 102), "ШАГ 2: ИГРАЙТЕ ВДВОЕМ ЧЕРЕЗ FIREBASE", fill=(250, 246, 236), font=f_med, anchor="mm")
            # Left Phone (White - Android)
            draw.rounded_rectangle([90, 160, 340, 430], radius=24, fill=(28, 35, 52), outline=(238, 234, 224), width=4)
            draw.text((215, 205), "ИГРОК 1", fill=(180, 195, 220), font=f_badge, anchor="mm")
            draw.text((215, 248), "БЕЛЫЕ", fill=(255, 255, 255), font=f_med, anchor="mm")
            draw.text((215, 310), "Android APK", fill=(102, 226, 152), font=f_sm, anchor="mm")
            draw.rounded_rectangle([135, 355, 295, 400], radius=10, fill=(240, 235, 222))
            draw.text((215, 378), "Ход: e2 -> e4", fill=(20, 24, 34), font=f_badge, anchor="mm")

            # Right Phone (Black - iOS)
            draw.rounded_rectangle([W - 340, 160, W - 90, 430], radius=24, fill=(28, 35, 52), outline=(224, 178, 72), width=4)
            draw.text((W - 215, 205), "ИГРОК 2", fill=(180, 195, 220), font=f_badge, anchor="mm")
            draw.text((W - 215, 248), "ЧЕРНЫЕ", fill=(235, 194, 92), font=f_med, anchor="mm")
            draw.text((W - 215, 310), "iPhone / Android", fill=(112, 188, 255), font=f_sm, anchor="mm")
            draw.rounded_rectangle([W - 295, 355, W - 135, 400], radius=10, fill=(224, 178, 72))
            draw.text((W - 215, 378), "Ответ: e7 -> e5", fill=(18, 22, 32), font=f_badge, anchor="mm")

            # Center Firebase Sync Pulse
            pulse = 48 + int(10 * math.sin(t * 8.0))
            draw.ellipse([W // 2 - pulse, 295 - pulse, W // 2 + pulse, 295 + pulse], outline=(255, 168, 45), width=4)
            draw.ellipse([W // 2 - 42, 295 - 42, W // 2 + 42, 295 + 42], fill=(240, 146, 36))
            draw.text((W // 2, 295), "RTDB", fill=(18, 22, 32), font=f_badge, anchor="mm")
            # Moving data packets
            px1 = 350 + int(((t * 1.4) % 1.0) * (W - 700))
            draw.ellipse([px1 - 8, 287, px1 + 8, 303], fill=(92, 240, 170))
            draw.text((W // 2, 470), "Синхронизация позиции фигур в реальном времени!", fill=(230, 236, 245), font=f_sm, anchor="mm")

        bgr = cv2.cvtColor(np.array(frame), cv2.COLOR_RGB2BGR)
        writer.write(bgr)

    writer.release()
    print(f"[Video] Generated animated tutorial video: {video_path} ({os.path.getsize(video_path)} bytes)")


# =====================================================================
# 4. PROCEDURAL CHESS AUDIO EFFECTS (.WAV)
# =====================================================================
def write_wav(path, samples, sr=22050):
    samples = np.clip(samples, -1.0, 1.0)
    pcm = (samples * 32767.0).astype(np.int16)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def generate_audio():
    sr = 22050
    audio_dir = os.path.join(UNITY_ASSETS, "Audio")

    # Move: crisp wooden tap
    t = np.linspace(0, 0.14, int(sr * 0.14), endpoint=False)
    move = (0.65 * np.sin(2 * np.pi * 185 * t) + 0.35 * np.sin(2 * np.pi * 410 * t)) * np.exp(-32 * t)
    write_wav(os.path.join(audio_dir, "move.wav"), move, sr)

    # Capture: double resonant wood knock
    t = np.linspace(0, 0.22, int(sr * 0.22), endpoint=False)
    cap1 = np.sin(2 * np.pi * 240 * t) * np.exp(-38 * t)
    t2 = np.maximum(0, t - 0.055)
    cap2 = np.where(t >= 0.055, (0.8 * np.sin(2 * np.pi * 150 * t2) + 0.4 * np.sin(2 * np.pi * 520 * t2)) * np.exp(-26 * t2), 0.0)
    write_wav(os.path.join(audio_dir, "capture.wav"), 0.7 * cap1 + 0.85 * cap2, sr)

    # Select: light crystalline tick
    t = np.linspace(0, 0.08, int(sr * 0.08), endpoint=False)
    sel = np.sin(2 * np.pi * 780 * t) * np.exp(-55 * t) * 0.5
    write_wav(os.path.join(audio_dir, "select.wav"), sel, sr)

    # Check: urgent two-tone chime
    t = np.linspace(0, 0.38, int(sr * 0.38), endpoint=False)
    c1 = np.sin(2 * np.pi * 587.3 * t) * np.exp(-10 * t)
    t2 = np.maximum(0, t - 0.14)
    c2 = np.where(t >= 0.14, np.sin(2 * np.pi * 880.0 * t2) * np.exp(-9 * t2), 0.0)
    write_wav(os.path.join(audio_dir, "check.wav"), 0.55 * c1 + 0.65 * c2, sr)

    # Victory: warm triumphant arpeggio
    t = np.linspace(0, 0.9, int(sr * 0.9), endpoint=False)
    notes = [(0.0, 523.25), (0.14, 659.25), (0.28, 783.99), (0.42, 1046.5)]
    vic = np.zeros_like(t)
    for start, freq in notes:
        dt = np.maximum(0, t - start)
        vic += np.where(t >= start, 0.35 * np.sin(2 * np.pi * freq * dt) * np.exp(-4.5 * dt), 0.0)
    write_wav(os.path.join(audio_dir, "victory.wav"), vic, sr)
    print("[Audio] Generated 5 procedural chess WAV effects!")


if __name__ == "__main__":
    marker_img = generate_ar_marker()
    generate_chess_models()
    generate_promo_video(marker_img)
    generate_audio()
    print("=== ALL ASSETS GENERATED SUCCESSFULLY ===")
