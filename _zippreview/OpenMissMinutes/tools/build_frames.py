#!/usr/bin/env python3
"""Build the Miss Minutes animation frames.

Output: 192x208 BGRA .bin frames in assets/frames_new (25 fps, 40 ms per frame).
Source art: tools/frames_src.zip (the original hand-painted frame set).

Frame map (see src/MissMinuteMascot/MascotPatch.cs)
---------------------------------------------------
  300-324   idle loop                  (25 frames, original art, re-framed)
  330-348   working                    (original art)
  350-373   thinking                   (original art)
  380-391   happy                      (original art)
  400-435   error / sad                (original art)
  440-479   warning / attentive        (original art)
  490-534   sweet dark                 (original art)
  540-583   wave quirk                 (rebuilt: cut-out arm swing, 25 fps)
  660-715   file inspection            (all 56 original drawer poses, in order)
  720-765   side-eye                   (original art)
  770       sleepy                     (original art)
  800-839   ta-da (new app opened)     (rebuilt: both arms up + hop)
  840-883   shy giggle                 (rebuilt: sway with down-cast eyes)
  1200-1265 tea                        (original hand-drawn sip poses, refined timing)
  1300-1379 gaze follow                (new: occasional eye-follow skit, 80 frames)
  1380-1429 jealous huff               (new: theatrical "hmph", 50 frames)
  1440-1464 speaking                   (new: individually rendered mouth shapes)
  1470-1494 listening                  (new: attentive gaze and natural nods)
  1500-1599 TVA computer work            (new: Miss Minutes at a retro TVA console)
  1600-1749 Sacred Timeline check       (new: idle skit; she inspects the display)

What changed vs. the original set
---------------------------------
* Every frame is re-framed at 0.88 scale anchored at the feet. That gives
  head room and side room, so raised hands and wide poses are never cut off.
* Wave is a cut-out rig built from clean pilot drawings. Tea uses the original
  individually illustrated cup/hand poses, with a fresh breathing/sway render per step.
* File inspection plays all 56 original drawer-opening, sorting, and closing poses in
  order. Tea timing follows the original illustrated lift, eyes-closed sip, lower, and
  savor poses. Wide speech shapes include a small upper-tooth highlight.
* Speaking and listening are separately rendered 25-frame loops. TVA console scenes
  use individually rendered frames with a hand-drawn CRT, branching timeline, side speaker,
  tuning dial, dark keyboard, changing telemetry, and Miss Minutes' original illustrated
  laptop poses. All sequences play on a 40 ms cadence (25 fps).
* The old tea frames (590-655) and the old live eye-tracking frames (900-1124)
  are no longer produced. Eye-follow is now one occasional skit (1300-1379).

Re-run this script to rebuild everything. Originals are never modified.
"""
from __future__ import annotations

import argparse
import math
import os
import zipfile
from collections import deque

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H = 192, 208
FRAME_BYTES = W * H * 4

# Frame index ranges (kept in sync with MascotPatch.cs)
IDLE_START, IDLE_COUNT = 300, 25
WAVE_START, WAVE_COUNT = 540, 44
TADA_START, TADA_COUNT = 800, 40
GIGGLE_START, GIGGLE_COUNT = 840, 44
SNOOP_COUNT = 56
TEA_START, TEA_COUNT = 1200, 66
GAZE_START, GAZE_COUNT = 1300, 80
JEALOUS_START, JEALOUS_COUNT = 1380, 50
SPEAK_START, SPEAK_COUNT = 1440, 25
LISTEN_START, LISTEN_COUNT = 1470, 25
TVA_WORK_START, TVA_WORK_COUNT = 1500, 100
TIMELINE_START, TIMELINE_COUNT = 1600, 150

# Original ranges that are simply re-framed and kept.
KEEP_ORIGINAL = (
    list(range(300, 325)) + list(range(330, 349)) + list(range(350, 374)) +
    list(range(380, 392)) + list(range(400, 436)) + list(range(440, 480)) +
    list(range(490, 535)) + list(range(720, 766)) + [770]
)

# Shared framing: 0.88 scale about the feet keeps room for wide gestures.
REF_SCALE = 0.88
REF_CX = 96.0
REF_BOTTOM = 203.0

# Body ellipse of the raised-arm pilot drawing (frames: wave / ta-da / jealous).
BODY_CX, BODY_CY, BODY_RX, BODY_RY = 96.5, 64.0, 56.5, 57.0
ARM_PIVOT_L = (44.0, 74.0)
ARM_PIVOT_R = (148.0, 74.0)

# Tea pilot drawing (frame 590) geometry.
TEA_CX, TEA_CY, TEA_RX, TEA_RY = 94.5, 72.0, 59.0, 62.0
TEA_PIVOT = (151.0, 89.0)          # shoulder pivot for the cup arm
TEA_SIP_DEG = 49.0                 # cup at the mouth
TEA_MIRROR = 200                   # mirror axis for rebuilding the hidden rim


# --------------------------------------------------------------------------
# small numeric helpers
# --------------------------------------------------------------------------
def to_premul(a: np.ndarray) -> np.ndarray:
    f = a.astype(np.float32) / 255.0
    f[:, :, :3] *= f[:, :, 3:4]
    return f


def from_premul(f: np.ndarray) -> np.ndarray:
    out = np.zeros_like(f)
    al = np.clip(f[:, :, 3], 0.0, 1.0)
    nz = al > 1e-6
    out[:, :, :3][nz] = np.clip(f[:, :, :3][nz] / al[nz][:, None], 0.0, 1.0)
    out[:, :, 3] = al
    return (np.clip(out, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8)


def affine(sample: np.ndarray, a: float, b: float, c: float, d: float, e: float, f: float) -> np.ndarray:
    """Resample RGBA with an affine map: out(x, y) = in(a*x + b*y + c, d*x + e*y + f)."""
    pre = to_premul(sample)
    chans = [
        Image.fromarray(pre[:, :, k], mode="F").transform((W, H), Image.AFFINE, (a, b, c, d, e, f), resample=Image.BICUBIC)
        for k in range(4)
    ]
    out = np.stack([np.asarray(ch) for ch in chans], axis=2).astype(np.float32)
    out[:, :, 3] = np.clip(out[:, :, 3], 0.0, 1.0)
    return from_premul(out)


def rotate(sample: np.ndarray, pivot: tuple[float, float], deg: float) -> np.ndarray:
    """Rotate clockwise (screen coords) around pivot."""
    th = math.radians(deg)
    c, s = math.cos(th), math.sin(th)
    px, py = pivot
    return affine(sample, c, s, px - c * px - s * py, -s, c, py + s * px - c * py)


def scale_about(sample: np.ndarray, sx: float, sy: float, cx: float, cy: float) -> np.ndarray:
    return affine(sample, 1.0 / sx, 0.0, cx - cx / sx, 0.0, 1.0 / sy, cy - cy / sy)


def translate(sample: np.ndarray, dx: float, dy: float) -> np.ndarray:
    return affine(sample, 1.0, 0.0, -dx, 0.0, 1.0, -dy)


def mirror_x(sample: np.ndarray) -> np.ndarray:
    return sample[:, ::-1, :].copy()


def over(base: np.ndarray, top: np.ndarray) -> np.ndarray:
    """Normal alpha composite of top over base."""
    b = base.astype(np.float32) / 255.0
    t = top.astype(np.float32) / 255.0
    ta = t[:, :, 3:4]
    ba = b[:, :, 3:4]
    oa = ta + ba * (1.0 - ta)
    oc = (t[:, :, :3] * ta + b[:, :, :3] * ba * (1.0 - ta)) / np.maximum(oa, 1e-6)
    return (np.clip(np.concatenate([oc, oa], axis=2), 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8)


def add_life(frame: np.ndarray, k: int, period: float, sway: float = 1.0, bob: float = 0.5) -> np.ndarray:
    """Give a static original pose a little fume/shake life so no two frames are identical."""
    feet = (REF_CX, REF_BOTTOM + 1.0)
    c = rotate(frame, feet, sway * math.sin(2.0 * math.pi * k / period))
    c = translate(c, 0.0, -abs(bob * math.sin(2.0 * math.pi * k / (period / 2.0))))
    return c


def reframe(a: np.ndarray) -> np.ndarray:
    """Shared final framing: 0.88 scale, feet stay at y = 203, centred on x = 96."""
    s = REF_SCALE
    return affine(a, 1.0 / s, 0.0, REF_CX - REF_CX / s, 0.0, 1.0 / s, REF_BOTTOM - REF_BOTTOM / s)


def ease_out_cubic(t: float) -> float:
    t = min(1.0, max(0.0, t))
    return 1.0 - (1.0 - t) ** 3


def ease_in_out(t: float) -> float:
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def ease_out_back(t: float, s: float = 1.4) -> float:
    t = min(1.0, max(0.0, t)) - 1.0
    return 1.0 + (s + 1.0) * t ** 3 + s * t * t


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


# --------------------------------------------------------------------------
# source frames
# --------------------------------------------------------------------------
class Source:
    def __init__(self, zip_path: str | None, dir_path: str | None = None):
        self.frames: dict[int, np.ndarray] = {}
        if zip_path and os.path.exists(zip_path):
            with zipfile.ZipFile(zip_path) as z:
                for name in z.namelist():
                    if not name.lower().endswith(".bin"):
                        continue
                    key = int(os.path.splitext(os.path.basename(name))[0].split("_")[1])
                    self.frames[key] = self._decode(z.read(name))
        elif dir_path:
            for name in sorted(os.listdir(dir_path)):
                if name.startswith("f_") and name.endswith(".bin"):
                    key = int(name[2:-4])
                    with open(os.path.join(dir_path, name), "rb") as fh:
                        self.frames[key] = self._decode(fh.read())
        else:
            raise SystemExit("No source frames found (use --src-zip or --src-dir).")

    @staticmethod
    def _decode(data: bytes) -> np.ndarray:
        if len(data) != FRAME_BYTES:
            raise ValueError("bad frame size %d" % len(data))
        a = np.frombuffer(data, dtype=np.uint8).reshape(H, W, 4)
        return a[:, :, [2, 1, 0, 3]].copy()  # BGRA -> RGBA

    def __getitem__(self, i: int) -> np.ndarray:
        return self.frames[i]


def encode_bgra(a: np.ndarray) -> bytes:
    return np.ascontiguousarray(a[:, :, [2, 1, 0, 3]]).astype(np.uint8).tobytes()


# --------------------------------------------------------------------------
# arm cut-out rig (from the clean raised-hand pilot frame 550)
# --------------------------------------------------------------------------
def flood(mask: np.ndarray, seed: tuple[int, int]) -> np.ndarray:
    out = np.zeros_like(mask)
    x0, y0 = seed
    if not mask[y0, x0]:
        return out
    out[y0, x0] = True
    q = deque([(x0, y0)])
    while q:
        x, y = q.popleft()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < W and 0 <= ny < H and mask[ny, nx] and not out[ny, nx]:
                out[ny, nx] = True
                q.append((nx, ny))
    return out


def cut_arm(pilot: np.ndarray, side: str) -> np.ndarray:
    yy, xx = np.mgrid[0:H, 0:W]
    inside = (((xx + 0.5 - BODY_CX) / BODY_RX) ** 2 + ((yy + 0.5 - BODY_CY) / BODY_RY) ** 2) <= 1.0
    opaque = pilot[:, :, 3] > 8
    if side == "L":
        cand = opaque & (~inside) & (xx < 62) & (yy < 100)
        mask = flood(cand, (20, 25))
    else:
        cand = opaque & (~inside) & (xx > 132) & (yy > 60) & (yy < 152)
        mask = flood(cand, (160, 124))
    if mask.sum() < 200:
        raise RuntimeError("could not cut the %s arm from the pilot frame" % side)
    layer = pilot.copy()
    layer[~mask] = 0
    return layer


def remove_arm(pilot: np.ndarray, arm: np.ndarray) -> np.ndarray:
    body = pilot.copy()
    body[arm[:, :, 3] > 0] = 0
    return body


def find_rest_angle(pilot: np.ndarray, arm: np.ndarray, body: np.ndarray, idle: np.ndarray) -> float:
    best, best_err = -145.0, 1e18
    region = (slice(72, 150), slice(0, 58))
    for deg in np.arange(-160.0, -125.0, 1.0):
        pose = over(rotate(arm, ARM_PIVOT_L, float(deg)), body)
        err = float(np.abs(pose[region].astype(np.int16) - idle[region].astype(np.int16)).mean())
        if err < best_err:
            best, best_err = float(deg), err
    return best


# --------------------------------------------------------------------------
# eye tracking (pupil shift) helpers
# --------------------------------------------------------------------------
EYE_BOXES = {"L": (69, 40, 98, 80), "R": (105, 40, 137, 80)}


def _fill_holes(mask: np.ndarray) -> np.ndarray:
    h, w = mask.shape
    notm = ~mask
    ext = np.zeros_like(mask)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            if notm[y, x] and not ext[y, x]:
                ext[y, x] = True
                q.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            if notm[y, x] and not ext[y, x]:
                ext[y, x] = True
                q.append((x, y))
    while q:
        x, y = q.popleft()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < w and 0 <= ny < h and notm[ny, nx] and not ext[ny, nx]:
                ext[ny, nx] = True
                q.append((nx, ny))
    return ~ext


def analyse_eye(frame: np.ndarray, box: tuple[int, int, int, int]):
    x0, y0, x1, y1 = box
    sub = frame[y0:y1, x0:x1].astype(np.float32)
    r, g, b, al = sub[:, :, 0], sub[:, :, 1], sub[:, :, 2], sub[:, :, 3]
    lum = 0.299 * r + 0.587 * g + 0.114 * b
    cream = (al > 120) & (np.minimum(np.minimum(r, g), b) > 165) & ((r - b) < 75)
    hh, ww = cream.shape
    best, best_n = None, 0
    seen = np.zeros_like(cream)
    for yy in range(hh):
        for xx in range(ww):
            if cream[yy, xx] and not seen[yy, xx]:
                comp = []
                q = deque([(xx, yy)])
                seen[yy, xx] = True
                while q:
                    cx, cy = q.popleft()
                    comp.append((cx, cy))
                    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                        nx, ny = cx + dx, cy + dy
                        if 0 <= nx < ww and 0 <= ny < hh and cream[ny, nx] and not seen[ny, nx]:
                            seen[ny, nx] = True
                            q.append((nx, ny))
                if len(comp) > best_n:
                    best_n, best = len(comp), comp
    if best is None or best_n < 120:
        return None
    cmask = np.zeros_like(cream)
    for cx, cy in best:
        cmask[cy, cx] = True
    interior = _fill_holes(cmask)
    pupil = _fill_holes(interior & (lum < 150)) & interior
    if int(pupil.sum()) < 170:  # blinking / half-closed eye: leave it alone
        return None
    return {"box": box, "sub": sub, "interior": interior, "pupil": pupil, "cream": cmask}


def shift_pupils(frame: np.ndarray, dx: int, dy: int) -> np.ndarray:
    """Return a copy of the frame with both open pupils moved by (dx, dy) pixels."""
    if dx == 0 and dy == 0:
        return frame
    out = frame.copy()
    for box in EYE_BOXES.values():
        info = analyse_eye(frame, box)
        if info is None:
            continue
        x0, y0, x1, y1 = box
        hh, ww = info["interior"].shape
        interior, pupil, cream, sub = info["interior"], info["pupil"], info["cream"], info["sub"]
        plate = sub[:, :, :3].copy()
        last = np.array([246.0, 236.0, 205.0], dtype=np.float32)
        for yy in range(hh):
            row = sub[yy][cream[yy]]
            if len(row) > 0:
                last = row[:, :3].mean(axis=0)
            plate[yy][interior[yy]] = last
        pm = Image.fromarray((pupil * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(0.6))
        palpha = np.clip(np.asarray(pm).astype(np.float32) / 255.0 * 1.2, 0.0, 1.0)
        clip = np.asarray(
            Image.fromarray((interior * 255).astype(np.uint8), "L").filter(ImageFilter.MaxFilter(3))
        ) > 0
        res = sub[:, :, :3].copy()
        res[interior] = plate[interior]
        for yy in range(hh):
            for xx in range(ww):
                if not clip[yy, xx]:
                    continue
                sx, sy = xx - dx, yy - dy
                if 0 <= sx < ww and 0 <= sy < hh:
                    a = palpha[sy, sx]
                    if a > 0:
                        res[yy, xx] = res[yy, xx] * (1.0 - a) + sub[sy, sx, :3] * a
        region = out[y0:y1, x0:x1, :3]
        region[clip] = (np.clip(res[clip] + 0.5, 0.0, 255.0)).astype(np.uint8)
    return out


# --------------------------------------------------------------------------
# WAVE (540-583) - cut-out arm swing: up, 2.5 waves, down
# --------------------------------------------------------------------------
def build_wave(src: Source, arm_l: np.ndarray, body: np.ndarray, rest: float) -> list[np.ndarray]:
    idle = src[IDLE_START]
    frames: list[np.ndarray] = []
    feet = (REF_CX, REF_BOTTOM)

    def pose(deg: float, sway: float = 0.0) -> np.ndarray:
        c = over(rotate(arm_l, ARM_PIVOT_L, deg), body)
        if sway:
            c = rotate(c, feet, sway)
        return c

    frames.append(idle)  # 1: rest

    # raise: 7 frames, ease out with a playful overshoot
    raise_n = 7
    for k in range(1, raise_n + 1):
        t = k / raise_n
        deg = lerp(rest, 0.0, ease_out_cubic(t))
        if k == raise_n - 1:
            deg = 7.0
        frames.append(pose(deg, sway=0.6 * math.sin(math.pi * t)))

    # wave: 30 frames, period 12 frames (0.4 s), arm swings +/-18 deg, body sways a little
    wave_n = 30
    for k in range(1, wave_n + 1):
        ph = 2.0 * math.pi * k / 12.0
        frames.append(pose(18.0 * math.sin(ph), sway=1.3 * math.sin(ph + 0.5)))

    # lower: 6 frames
    lower_n = 6
    start_deg = 18.0 * math.sin(2.0 * math.pi * wave_n / 12.0)
    for k in range(1, lower_n + 1):
        t = k / lower_n
        deg = lerp(start_deg, rest, ease_in_out(t))
        frames.append(pose(deg, sway=0.9 * math.sin(math.pi * t) * (1.0 - t)))

    return frames[:WAVE_COUNT]


# --------------------------------------------------------------------------
# TA-DA (800-839) - both arms fly up when a new app opens
# --------------------------------------------------------------------------
def build_tada(src: Source, arm_l: np.ndarray, body: np.ndarray, rest: float) -> list[np.ndarray]:
    idle = src[IDLE_START]
    frames: list[np.ndarray] = []
    feet = (REF_CX, REF_BOTTOM)

    def char(deg_l: float, deg_r: float, hop: float = 0.0, squash: float = 1.0) -> np.ndarray:
        a_l = rotate(arm_l, ARM_PIVOT_L, deg_l)
        a_r = mirror_x(rotate(arm_l, ARM_PIVOT_L, deg_r))
        c = over(over(a_l, a_r), body)
        if squash != 1.0:
            c = scale_about(c, 1.0 / math.sqrt(squash), squash, feet[0], feet[1])
        if hop:
            c = translate(c, 0.0, -hop)
        return c

    top = -30.0  # arms up in a wide V
    frames.append(idle)

    # anticipation: dip down, arms tuck back
    for k in range(3):
        t = (k + 1) / 3.0
        frames.append(char(rest * (1.0 + 0.08 * t), rest * (1.0 + 0.08 * t), hop=0.0, squash=1.0 - 0.04 * math.sin(math.pi * t)))

    # arms fly up with a hop
    up_n = 7
    for k in range(1, up_n + 1):
        t = k / up_n
        p = ease_out_back(t, 1.3)
        deg = lerp(rest * 1.08, top, p)
        hop = 8.0 * math.sin(math.pi * min(1.0, t * 1.15))
        stretch = 1.0 + 0.035 * math.sin(math.pi * t)
        frames.append(char(deg, deg, hop=hop, squash=stretch))

    # hold with happy bounces + arm jiggle
    hold_n = 20
    for k in range(hold_n):
        ph = 2.0 * math.pi * k / 9.4
        deg = top - 6.0 * abs(math.sin(ph)) - 0.9 * math.sin(k * 1.7)
        hop = 3.6 * abs(math.sin(ph)) + 0.6 * math.sin(k * 2.3)
        squash = 1.0 - 0.02 * abs(math.cos(ph))
        frames.append(char(deg, deg, hop=hop, squash=squash))

    # arms come back down
    down_n = 9
    start_deg = top - 6.0 * abs(math.sin(2.0 * math.pi * (hold_n - 1) / 9.4)) - 0.9 * math.sin((hold_n - 1) * 1.7)
    for k in range(1, down_n + 1):
        t = k / down_n
        deg = lerp(start_deg, rest, ease_in_out(t))
        frames.append(char(deg, deg))

    return frames[:TADA_COUNT]


# --------------------------------------------------------------------------
# SHY GIGGLE (840-883) - bashful sway with down-cast eyes
# --------------------------------------------------------------------------
def build_thinking(src: Source) -> list[np.ndarray]:
    """Give the existing hand-on-chin thinking pose a small, readable thought cycle."""
    base = src[350]
    frames: list[np.ndarray] = []
    gaze = [(-2, 0), (-2, -1), (-1, -2), (0, -2), (1, -2), (2, -1),
            (2, 0), (1, 1), (0, 1), (-1, 1), (-2, 0), (-1, -1)]
    for k in range(24):
        dx, dy = gaze[(k // 2) % len(gaze)]
        face = shift_pupils(base, dx, dy)
        lean = 0.38 * math.sin(2.0 * math.pi * k / 24.0)
        bob = -0.35 * (0.5 - 0.5 * math.cos(2.0 * math.pi * k / 24.0))
        frame = rotate(face, (REF_CX, REF_BOTTOM), lean)
        frames.append(translate(frame, 0.0, bob))
    return frames


def build_giggle(src: Source) -> list[np.ndarray]:
    frames: list[np.ndarray] = []
    feet = (REF_CX, REF_BOTTOM + 1.0)
    base = src[IDLE_START]

    down_l = shift_pupils(base, -3, 3)
    down_c = shift_pupils(base, 0, 3)
    down_r = shift_pupils(base, 3, 3)
    up_c = shift_pupils(base, 0, -3)

    def lean(frame: np.ndarray, deg: float, dx: float, dy: float = 0.0) -> np.ndarray:
        c = rotate(frame, feet, deg)
        if dx or dy:
            c = translate(c, dx, dy)
        return c

    frames.append(base)

    for k in range(1, 10):
        t = ease_in_out(k / 9.0)
        frames.append(lean(down_l, lerp(0.0, 4.6, t), lerp(0.0, -3.6, t)))

    for k in range(1, 10):
        t = ease_in_out(k / 9.0)
        frames.append(lean(down_r, lerp(4.6, -4.6, t), lerp(-3.6, 3.6, t)))

    for k in range(1, 7):
        t = ease_in_out(k / 6.0)
        frames.append(lean(down_c, lerp(-4.6, 0.0, t), lerp(3.6, 0.0, t)))

    for k in range(1, 8):
        hop = 5.5 * math.sin(math.pi * k / 8.0)
        frames.append(lean(up_c if k <= 4 else base, 0.0, 0.0, -hop))

    for k in range(1, 13):
        t = k / 12.0
        damp = 1.0 - t
        deg = 1.8 * math.sin(2.0 * math.pi * t) * damp
        dx = 2.2 * math.sin(2.0 * math.pi * t) * damp
        frames.append(lean(base, deg, dx))

    return frames[:GIGGLE_COUNT]


# --------------------------------------------------------------------------
# TEA (1200-1265) - the original artist-drawn cup/hand poses, refined at 25 fps
# --------------------------------------------------------------------------
def build_tea(src: Source) -> list[np.ndarray]:
    """Retimed hand-drawn tea poses: offer, lift, sip, lower, and savor."""
    frames: list[np.ndarray] = []
    feet = (REF_CX, REF_BOTTOM)

    def source_at(k: int) -> int:
        # Keep the artist's actual action order. Hold the opening cup pose briefly,
        # ease the lift, linger on the eyes-closed sip, then lower and savor.
        if k < 8:
            return 590 + k
        if k < 25:
            t = ease_in_out((k - 7) / 17.0)
            return int(round(598 + 20 * t))
        if k < 45:
            return 619 + (k - 25)
        if k < 60:
            t = (k - 45) / 15.0
            return int(round(639 + 13 * t))
        t = (k - 60) / 5.0
        return int(round(653 + 2 * t))

    for k in range(TEA_COUNT):
        pose = src[source_at(k)].copy()
        # Keep the artist-drawn cup/hand anatomy intact while adding a legible,
        # slower head settle and a little breathing motion around the sip.
        phase = 2.0 * math.pi * k / TEA_COUNT
        sip_weight = math.sin(math.pi * min(1.0, max(0.0, (k - 8) / 52.0)))
        sway = 0.34 * math.sin(phase * 2.0) + 0.30 * sip_weight
        bob = -0.65 * (0.5 - 0.5 * math.cos(phase * 2.0)) - 0.55 * sip_weight
        pose = rotate(pose, feet, sway)
        pose = translate(pose, 0.0, bob)
        frames.append(pose)
    return frames


def build_snoop(src: Source) -> list[np.ndarray]:
    """Browse the open file drawer without letting the papers cover her face."""
    frames: list[np.ndarray] = []
    feet = (REF_CX, REF_BOTTOM + 1.0)
    for k in range(SNOOP_COUNT):
        # These 56 original drawings are one continuous drawer-inspection action:
        # drawer opens, she sorts the cards, then closes it and looks up. Keep every
        # individual pose in order instead of repeating a small subset of frames.
        pose = src[660 + k].copy()
        phase = 2.0 * math.pi * k / SNOOP_COUNT
        pose = rotate(pose, feet, 0.12 * math.sin(phase))
        frames.append(translate(pose, 0.0, -0.16 * (1.0 - math.cos(phase))))
    return frames


# --------------------------------------------------------------------------
# legacy tea-rig helpers (kept for reproducible experiments)
# --------------------------------------------------------------------------
def _tea_layers(a590: np.ndarray):
    """Cut the cup+arm layer out of the pilot and rebuild the body behind it."""
    yy, xx = np.mgrid[0:H, 0:W]
    inside = (((xx + 0.5 - TEA_CX) / TEA_RX) ** 2 + ((yy + 0.5 - TEA_CY) / TEA_RY) ** 2) <= 1.0
    opaque = a590[:, :, 3] > 8
    cand = opaque & (
        ((xx >= 110) & (xx <= 154) & (yy >= 117) & (yy <= 160)) |
        ((xx >= 124) & (xx <= 158) & (yy >= 86) & (yy <= 122) & (~inside))
    )
    grow = flood(cand, (120, 132))
    for _ in range(2):
        im = Image.fromarray((grow * 255).astype(np.uint8), "L").filter(ImageFilter.MaxFilter(3))
        grow = (np.asarray(im) > 0) & cand
    if grow.sum() < 500:
        raise RuntimeError("tea cup layer extraction failed")
    cup_layer = a590.copy()
    cup_layer[~grow] = 0
    body = a590.copy()
    body[grow] = 0

    # remove the original static steam wisps (they get animated steam instead)
    r, g, b, al = [body[:, :, k].astype(np.float32) for k in range(4)]
    steam = (al > 80) & (r > 175) & (b > 22) & (g > 90) & (xx >= 98) & (xx <= 148) & (yy >= 86) & (yy <= 124) & (~grow)
    fill = steam.copy()
    for _ in range(40):
        if not fill.any():
            break
        ys, xs = np.where(fill)
        done = []
        for y, x in zip(ys, xs):
            nb = []
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < W and 0 <= ny < H and not fill[ny, nx] and al[ny, nx] > 200:
                        nb.append(body[ny, nx])
            if len(nb) >= 3:
                body[y, x] = np.mean(nb, axis=0).astype(np.uint8)
                done.append((y, x))
        for y, x in done:
            fill[y, x] = False

    # rebuild the body where the mug and arm were: mirror the clean left side
    def right_edge(y: int) -> int:
        xs = [x for x in range(90, 162) if a590[y, x, 3] > 8]
        return max(xs) if xs else 0

    left_edge = {y: TEA_MIRROR - right_edge(y) for y in range(80, 130)}
    ys, xs = np.where(grow)
    for y, x in zip(ys, xs):
        if inside[y, x] or (106 <= x <= 120 and y >= 130):
            mx = TEA_MIRROR - x
            if left_edge.get(y, 0) <= mx <= 112 and not grow[y, mx] and a590[y, mx, 3] > 8:
                body[y, x] = a590[y, mx]
    for y in range(84, 127):
        r_edge = right_edge(y)
        for x in range(132, 162):
            if x <= r_edge:
                mx = TEA_MIRROR - x
                if mx >= left_edge.get(y, 0) and inside[y, mx] and a590[y, mx, 3] > 8 and not grow[y, mx]:
                    body[y, x] = a590[y, mx]
            else:
                body[y, x] = 0
    return cup_layer, body


def _closed_eyes(body: np.ndarray) -> np.ndarray:
    """Same face with her eyes closed (oval lids + bottom lashes, like the idle blink)."""
    out = body.copy()
    eyes = [(66, 42, 101, 95), (104, 42, 137, 95)]
    r, g, b, al = [out[:, :, k].astype(np.float32) for k in range(4)]
    orange = (al > 200) & (r > 195) & (g > 85) & (g < 185) & (b < 28)
    for (x0, y0, x1, y1) in eyes:
        for y in range(y0, y1):
            samples = [out[y, x] for x in range(48, 152) if orange[y, x] and not any(e[0] <= x < e[2] for e in eyes)]
            if not samples:
                samples = [out[y, x] for x in range(48, 152) if orange[y, x]]
            col = np.median(np.array(samples), axis=0).astype(np.uint8) if samples else np.array([250, 120, 8, 255], dtype=np.uint8)
            out[y, x0:x1] = col
    s = 4
    lay = Image.new("RGBA", (W * s, H * s), (0, 0, 0, 0))
    d = ImageDraw.Draw(lay)
    ink = (46, 22, 7, 255)
    for (cx, cy, rx, ry) in [(83.5, 68.5, 13.0, 21.0), (120.0, 68.5, 12.5, 21.0)]:
        d.ellipse([(cx - rx) * s, (cy - ry) * s, (cx + rx) * s, (cy + ry) * s], outline=ink, width=int(2.6 * s))
        for k in range(5):
            ang = math.radians(62 + k * 14)
            px = cx + (rx - 0.5) * math.cos(ang)
            py = cy + (ry - 0.5) * math.sin(ang)
            qx = cx + (rx + 5.0) * math.cos(ang)
            qy = cy + (ry + 5.0) * math.sin(ang)
            d.line([(px * s, py * s), (qx * s, qy * s)], fill=ink, width=int(2.2 * s))
    lay = lay.resize((W, H), Image.LANCZOS)
    return over(out, np.asarray(lay))


def _steam_layer(rim_x: float, rim_y: float, phase: float, strength: float) -> np.ndarray:
    """Soft rising steam wisps drawn above the cup rim (returns RGBA overlay)."""
    if strength <= 0.01:
        return np.zeros((H, W, 4), dtype=np.uint8)
    s = 4
    lay = Image.new("RGBA", (W * s, H * s), (0, 0, 0, 0))
    d = ImageDraw.Draw(lay)
    for i in range(3):
        bx = rim_x - 7.0 + i * 7.0
        hgt = 13.0 + 2.5 * i
        for step in range(0, int(hgt * 2)):
            dy = step * 0.5
            y = rim_y - 2.0 - dy
            x = bx + 2.2 * math.sin(dy * 0.42 + phase + i * 2.1) * (0.35 + dy / hgt)
            fade = (1.0 - dy / hgt)
            alpha = int(120 * strength * fade * (0.75 + 0.25 * math.sin(phase * 2 + i)))
            if alpha <= 4:
                continue
            d.ellipse([(x - 0.8) * s, (y - 0.8) * s, (x + 0.8) * s, (y + 0.8) * s], fill=(255, 250, 244, alpha))
    return np.asarray(lay.resize((W, H), Image.LANCZOS))


def _rot_point(p: tuple[float, float], pivot: tuple[float, float], deg: float) -> tuple[float, float]:
    th = math.radians(deg)
    c, s = math.cos(th), math.sin(th)
    x, y = p[0] - pivot[0], p[1] - pivot[1]
    return pivot[0] + x * c - y * s, pivot[1] + x * s + y * c


def _build_tea_cutout_legacy(src: Source) -> list[np.ndarray]:
    a590 = src[590]
    cup_layer, body_open = _tea_layers(a590)
    body_closed = _closed_eyes(body_open)
    feet = (REF_CX, REF_BOTTOM)
    rim_rest = (124.0, 121.0)

    def frame(deg: float, eyes_closed: bool, tilt: float = 0.0, bob: float = 0.0, steam: float = 0.0, phase: float = 0.0) -> np.ndarray:
        body = body_closed if eyes_closed else body_open
        c = over(body, rotate(cup_layer, TEA_PIVOT, deg))
        if bob:
            c = translate(c, 0.0, bob)
        if tilt:
            c = rotate(c, feet, tilt)
        if steam > 0.01:
            rx, ry = _rot_point(rim_rest, TEA_PIVOT, deg)
            c = over(c, _steam_layer(rx, ry, phase, steam))
        return c

    frames: list[np.ndarray] = []
    breath = lambda k: -0.36 + 0.36 * math.sin(k * 0.35)  # small upward breathing bob

    # 1) holding the mug at her side (8 frames), steam curling, tiny breathing bob
    for k in range(0, 8):
        frames.append(frame(0.0, False, bob=breath(k), steam=1.0, phase=k * 0.5))

    # 2) raise the cup to her mouth (12 frames), steam fades, eyes close as it arrives
    raise_n = 12
    for k in range(1, raise_n + 1):
        t = k / raise_n
        deg = TEA_SIP_DEG * ease_in_out(t)
        steam = max(0.0, 1.0 - t * 1.7)
        closed = k >= 8
        frames.append(frame(deg, closed, tilt=-0.6 * t, bob=breath(8 + k), steam=steam, phase=(8 + k) * 0.5))

    # 3) sip (28 frames): eyes closed, head tipped back a touch, little tip-sips
    sip_n = 28
    for k in range(sip_n):
        sips = 1.5 * math.sin(2.0 * math.pi * k / 14.0)
        tilt = lerp(-0.6, -2.6, ease_in_out(min(1.0, k / 8.0)))
        frames.append(frame(TEA_SIP_DEG + sips, True, tilt=tilt, bob=breath(20 + k) * 0.7, steam=0.0))

    # 4) lower the cup (10 frames), eyes open again on the way down
    lower_n = 10
    for k in range(1, lower_n + 1):
        t = k / lower_n
        deg = TEA_SIP_DEG * (1.0 - ease_in_out(t)) + 1.5 * math.sin(math.pi * t) * (1.0 - t)
        tilt = lerp(-2.6, 0.0, ease_in_out(t))
        closed = k <= 3
        steam = min(1.0, max(0.0, (t - 0.45) * 1.8))
        frames.append(frame(deg, closed, tilt=tilt, bob=breath(48 + k), steam=steam, phase=(48 + k) * 0.5))

    # 5) satisfied little sway (10 frames) with the mug back at her side
    for k in range(1, 11):
        t = k / 10.0
        hop = -2.2 * math.sin(math.pi * t)
        c = frame(0.0, False, bob=breath(58 + k), steam=1.0, phase=(58 + k) * 0.5)
        c = rotate(c, feet, 0.9 * math.sin(math.pi * t))
        frames.append(translate(c, 0.0, hop))

    # 6) settle back to rest (12 frames)
    for k in range(1, 13):
        t = k / 12.0
        frames.append(frame(0.0, False, bob=breath(68 + k) * (1.0 - t * 0.5), steam=1.0, phase=(68 + k) * 0.5))

    return frames[:TEA_COUNT]


# --------------------------------------------------------------------------
# GAZE FOLLOW (1300-1379) - occasional eye-follow skit
# --------------------------------------------------------------------------
def _mouth_base(frame: np.ndarray) -> np.ndarray:
    """Softly remove the painted smile so a clean, expressive mouth can be drawn."""
    out = frame.copy()
    x0, x1, y0, y1 = 85, 115, 82, 92
    base = out.copy()
    # The source pose is still unframed here: repaint only the original smile's
    # dark-pixel bounds, interpolating clock-face color between both sides by row.
    for y in range(y0, y1):
        left = out[y, x0 - 5:x0 - 1, :3].astype(np.float32).mean(axis=0)
        right = out[y, x1 + 1:x1 + 5, :3].astype(np.float32).mean(axis=0)
        for x in range(x0, x1):
            t = (x - x0) / max(1, x1 - x0 - 1)
            base[y, x, :3] = np.clip(left * (1.0 - t) + right * t + 0.5, 0, 255).astype(np.uint8)
    return base


def _draw_talk_mouth(frame: np.ndarray, openness: float, smile: float = 0.0, shape: str = "auto") -> np.ndarray:
    """Draw one antialiased, clock-ink phoneme shape at 4x supersampling."""
    out = _mouth_base(frame)
    scale = 4
    overlay = Image.new("RGBA", (W * scale, H * scale), (0, 0, 0, 0))
    d = ImageDraw.Draw(overlay)
    ink = (39, 20, 8, 255)
    tongue = (198, 72, 45, 255)
    cx, cy = 99.5, 86.5
    open_amount = max(0.0, min(1.0, openness))
    if open_amount < 0.12:
        lift = 1.2 * smile
        d.arc(((cx - 8) * scale, (cy - 4 + lift) * scale,
               (cx + 8) * scale, (cy + 4 + lift) * scale),
              start=15, end=165, fill=ink, width=2 * scale)
    else:
        if shape == "auto":
            shape = "round" if open_amount > 0.72 else "wide" if open_amount > 0.38 else "small"
        if shape == "wide":
            rx, ry = 6.4 + 1.6 * open_amount, 2.4 + 1.5 * open_amount
        elif shape == "round":
            rx, ry = 3.8 + 1.4 * open_amount, 4.0 + 2.1 * open_amount
        else:
            rx, ry = 3.6 + 2.0 * open_amount, 2.1 + 2.7 * open_amount
        box = ((cx - rx) * scale, (cy - ry * 0.48) * scale,
               (cx + rx) * scale, (cy + ry) * scale)
        d.ellipse(box, fill=ink)
        inner = ((cx - rx + 1.0) * scale, (cy - ry * 0.48 + 1.0) * scale,
                 (cx + rx - 1.0) * scale, (cy + ry - 1.0) * scale)
        d.ellipse(inner, fill=(104, 34, 24, 255))
        if shape == "wide":
            # A small upper tooth highlight gives open syllables a readable,
            # friendly expression rather than a flat dark oval.
            tooth_box = ((cx - rx + 2.0) * scale, (cy - ry * 0.24) * scale,
                         (cx + rx - 2.0) * scale, (cy + 0.65) * scale)
            d.rounded_rectangle(tooth_box, radius=1.2 * scale, fill=(250, 239, 207, 255))
        if open_amount > 0.42 and shape != "round":
            d.arc(((cx - rx + 1.4) * scale, (cy + 0.2) * scale,
                   (cx + rx - 1.4) * scale, (cy + ry - 0.8) * scale),
                  start=8, end=172, fill=tongue, width=max(2, scale))
    overlay = overlay.resize((W, H), Image.Resampling.LANCZOS)
    return np.asarray(Image.alpha_composite(Image.fromarray(out, "RGBA"), overlay))


def build_speaking(src: Source) -> list[np.ndarray]:
    """A seamless 1-second, 25-frame loop with varied syllables, glances, and blinks."""
    frames: list[np.ndarray] = []
    mouth = [
        (0.02, "closed"), (0.22, "small"), (0.64, "wide"), (0.36, "small"),
        (0.05, "closed"), (0.76, "round"), (1.00, "round"), (0.42, "wide"),
        (0.16, "small"), (0.56, "wide"), (0.88, "round"), (0.30, "small"),
        (0.02, "closed"), (0.48, "wide"), (0.94, "round"), (0.52, "wide"),
        (0.18, "small"), (0.70, "wide"), (0.36, "small"), (0.06, "closed"),
        (0.62, "wide"), (0.98, "round"), (0.44, "wide"), (0.20, "small"),
        (0.02, "closed"),
    ]
    for k, (amount, shape) in enumerate(mouth):
        # Natural quick blink once per loop; otherwise let her glance between the
        # listener and the room instead of holding a fixed stare while talking.
        base = src[305] if k in (11, 12) else src[IDLE_START]
        dx = 1 if k % 9 in (2, 3, 4) else -1 if k % 13 in (8, 9) else 0
        face = shift_pupils(base, dx, 0) if base is not src[305] else base
        pose = _draw_talk_mouth(face, amount, smile=0.22 * math.sin(2.0 * math.pi * k / 25.0), shape=shape)
        pose = rotate(pose, (REF_CX, REF_BOTTOM), 0.18 * math.sin(2.0 * math.pi * k / 25.0))
        pose = translate(pose, 0.0, -0.34 * (0.5 - 0.5 * math.cos(2.0 * math.pi * k / 25.0)))
        frames.append(pose)
    return frames


def build_listening(src: Source) -> list[np.ndarray]:
    """A warm attentive loop: settle gaze, two gentle nods, and a return to center."""
    frames: list[np.ndarray] = []
    base = src[IDLE_START]
    for k in range(25):
        if k < 6:
            dx, dy = (1, 0) if k < 3 else (2, 0)
        elif k < 13:
            dx, dy = 2, 0
        elif k < 18:
            dx, dy = 1, 1
        else:
            dx, dy = (1, 0) if k < 22 else (0, 0)
        nod = (0.8 * math.sin(2.0 * math.pi * k / 12.0) if 6 <= k < 19 else 0.0) + \
              0.24 * math.sin(2.0 * math.pi * k / 25.0)
        bob = -0.45 * max(0.0, math.sin(2.0 * math.pi * (k - 6) / 12.0)) if 6 <= k < 19 else 0.0
        bob -= 0.22 * (0.5 - 0.5 * math.cos(2.0 * math.pi * k / 25.0))
        face = shift_pupils(base, dx, dy)
        frames.append(translate(rotate(face, (REF_CX, REF_BOTTOM), nod), 0.0, bob))
    return frames


def _tva_terminal(k: int, phase: float, review: bool = False) -> np.ndarray:
    """Render a reference-inspired TVA television workstation, one frame at a time."""
    s = 3
    canvas = Image.new("RGBA", (W * s, H * s), (0, 0, 0, 0))
    d = ImageDraw.Draw(canvas)
    q = lambda n: int(round(n * s))
    # Compact red television with a wide CRT on the left and speaker/tuner on right.
    d.rounded_rectangle((q(12), q(12), q(190), q(157)), radius=q(12), fill=(25, 20, 20, 180))
    d.rounded_rectangle((q(8), q(8), q(186), q(153)), radius=q(11), fill=(145, 43, 34, 255), outline=(35, 25, 24, 255), width=q(2))
    d.rounded_rectangle((q(12), q(11), q(181), q(20)), radius=q(4), fill=(178, 63, 49, 255))
    # Bezel and dark indigo CRT glass.
    d.rounded_rectangle((q(15), q(18), q(135), q(141)), radius=q(6), fill=(60, 25, 25, 255), outline=(45, 29, 27, 255), width=q(2))
    d.rounded_rectangle((q(20), q(23), q(130), q(136)), radius=q(3), fill=(7, 18, 34, 255), outline=(213, 174, 95, 255), width=q(1))
    # TV scan/glass tint and TVA broadcast header.
    d.rectangle((q(23), q(26), q(127), q(36)), fill=(21, 39, 55, 255))
    cream, amber = (224, 209, 165, 255), (241, 201, 112, 255)
    d.text((q(25), q(27)), "TIME VARIANCE AUTHORITY", fill=cream)
    d.text((q(102), q(27)), "TVA", fill=amber)
    d.line((q(23), q(38), q(127), q(38)), fill=(113, 99, 70, 255), width=q(1))
    d.text((q(25), q(40)), "SACRED TIMELINE   LIVE", fill=amber)
    # Graph: a luminous trunk and several gently branching timelines.
    x0, y0 = 27, 59
    for dy in (0, 9, 18, 27, 36):
        d.line((q(x0), q(y0 + dy), q(82), q(y0 + dy)), fill=(31, 49, 65, 255), width=q(1))
    for dx in (0, 13, 26, 39, 52):
        d.line((q(x0 + dx), q(y0), q(x0 + dx), q(y0 + 36)), fill=(27, 43, 59, 255), width=q(1))
    trunk = [(28, 91), (37, 84), (46, 80), (54, 68), (64, 65), (73, 55), (82, 51)]
    branch1 = [(47, 79), (56, 87), (66, 91), (81, 92)]
    branch2 = [(56, 68), (65, 61), (73, 60), (82, 55)]
    branch3 = [(64, 65), (70, 74), (79, 78), (82, 78)]
    d.line([(q(x), q(y)) for x, y in trunk], fill=amber, width=q(2), joint="curve")
    d.line([(q(x), q(y)) for x, y in branch1], fill=(204, 111, 92, 255) if review else (181, 165, 111, 255), width=q(1))
    d.line([(q(x), q(y)) for x, y in branch2], fill=(235, 200, 119, 255), width=q(1))
    d.line([(q(x), q(y)) for x, y in branch3], fill=(173, 157, 105, 255), width=q(1))
    # Moving locator, timeline markers, and the narrow telemetry strip.
    px = 29 + (k * 7 // 5) % 50
    py = int(89 - 35 * abs(math.sin((k + 5) * 0.105)))
    d.ellipse((q(px - 1.4), q(py - 1.4), q(px + 1.4), q(py + 1.4)), fill=(255, 230, 155, 255))
    d.rectangle((q(86), q(54), q(126), q(99)), fill=(10, 24, 41, 255), outline=(93, 83, 63, 255), width=q(1))
    d.text((q(88), q(56)), "VARIANCE", fill=cream)
    d.text((q(88), q(64)), "%03d" % (42 + (k // 4) % 37), fill=amber)
    d.line((q(88), q(74), q(124), q(74)), fill=(75, 82, 80, 255), width=q(1))
    d.text((q(88), q(76)), "BRANCH", fill=cream)
    d.text((q(88), q(84)), "REVIEW" if review and k % 10 < 7 else "STABLE", fill=(235, 169, 112, 255) if review and k % 10 < 7 else amber)
    d.line((q(23), q(101), q(127), q(101)), fill=(113, 99, 70, 255), width=q(1))
    status = "BRANCH DEVIATION" if review else "BRANCH CHECK  OK"
    d.text((q(25), q(104)), status, fill=(238, 166, 115, 255) if review else (157, 182, 160, 255))
    d.text((q(25), q(112)), "TEMPORAL DRIFT   " + ("WATCH" if review else "LOW"), fill=amber if review else (160, 177, 163, 255))
    d.text((q(25), q(120)), "ARCHIVE NODE 18-%02d" % ((k * 3) % 99), fill=(148, 164, 162, 255))
    # Wide speaker cloth with perforations, large tuning dial, indicator lamps.
    d.rounded_rectangle((q(139), q(22), q(178), q(103)), radius=q(5), fill=(188, 177, 147, 255), outline=(69, 42, 35, 255), width=q(1))
    d.rounded_rectangle((q(142), q(25), q(175), q(100)), radius=q(4), fill=(204, 194, 164, 255), outline=(227, 205, 151, 255), width=q(1))
    for row in range(12):
        for col in range(5):
            xx, yy = 145 + col * 6, 29 + row * 6
            d.ellipse((q(xx), q(yy), q(xx + 2), q(yy + 2)), fill=(71, 56, 46, 255))
            d.ellipse((q(xx), q(yy), q(xx + 0.7), q(yy + 0.7)), fill=(235, 220, 184, 255))
    d.ellipse((q(145), q(108), q(176), q(139)), fill=(55, 38, 33, 255), outline=(212, 174, 105, 255), width=q(2))
    d.ellipse((q(149), q(112), q(172), q(135)), fill=(22, 27, 30, 255), outline=(100, 78, 56, 255), width=q(1))
    d.ellipse((q(155), q(118), q(166), q(129)), fill=(39, 36, 31, 255), outline=(119, 99, 68, 255), width=q(1))
    dial_angle = -2.5 + 5.0 * ((k % 50) / 49.0)
    dial_x, dial_y = 160 + 8 * math.sin(dial_angle), 123 - 8 * math.cos(dial_angle)
    d.line((q(160), q(123), q(dial_x), q(dial_y)), fill=(243, 211, 143, 255), width=q(1))
    d.ellipse((q(174), q(142), q(177), q(145)), fill=(235, 197, 112, 255) if k % 14 < 10 else (94, 134, 89, 255))
    # Red enamel lower lip and angled television feet.
    d.rectangle((q(23), q(143), q(127), q(150)), fill=(108, 35, 30, 255))
    d.line((q(35), q(150), q(31), q(164)), fill=(63, 48, 39, 255), width=q(2))
    d.line((q(121), q(150), q(126), q(164)), fill=(63, 48, 39, 255), width=q(2))
    # Compact dark retro keyboard with distinct cream/orange keycaps.
    d.rounded_rectangle((q(2), q(157), q(190), q(203)), radius=q(4), fill=(27, 27, 27, 255), outline=(9, 11, 12, 255), width=q(2))
    d.rounded_rectangle((q(5), q(159), q(187), q(199)), radius=q(3), fill=(52, 48, 42, 255), outline=(105, 86, 64, 255), width=q(1))
    for row, count in enumerate((14, 14, 12)):
        yy = 162 + row * 10
        gap = 1.4
        kw = (174 - gap * (count - 1)) / count
        offset = 6 + (3 if row == 1 else 0)
        for col in range(count):
            xx = offset + col * (kw + gap)
            special = col in ((0, 13) if row == 0 else ((0, 12) if row == 1 else (0, 11)))
            color = (207, 90, 64, 255) if special and col == 0 else ((207, 190, 151, 255) if special else (91, 87, 78, 255))
            if col == (k // 3 + row * 3) % count and k % 6 < 2:
                color = (230, 173, 93, 255)
            d.rounded_rectangle((q(xx), q(yy), q(xx + kw), q(yy + 7)), radius=q(1), fill=color, outline=(26, 25, 24, 255), width=q(1))
    d.rounded_rectangle((q(57), q(192), q(125), q(197)), radius=q(1), fill=(184, 169, 137, 255), outline=(25, 24, 23, 255), width=q(1))
    # Screen scanline gently traverses the graph; no opaque character-sized glow cards.
    scan_y = 58 + (k * 3 // 4) % 35
    d.line((q(24), q(scan_y), q(126), q(scan_y)), fill=(216, 201, 156, 45), width=q(1))
    return np.asarray(canvas.resize((W, H), Image.Resampling.LANCZOS)).copy()


def _tva_character(src: Source, frame_no: int, k: int, width: int, height: int,
                   cx: float, bottom: float, lean: float = 0.0, hop: float = 0.0) -> tuple[np.ndarray, tuple[int, int, int, int]]:
    """Prepare one clock-character drawing for the little foreground stage."""
    face = src[IDLE_START + (frame_no % IDLE_COUNT)].copy()
    if k % 41 in (12, 13):
        face = src[305].copy()  # her familiar mid-typing blink
    elif k % 19 in (5, 6, 7):
        face = shift_pupils(face, 2, 0)  # glance toward the timeline display
    if lean:
        face = rotate(face, (REF_CX, REF_BOTTOM), lean)
    c = Image.fromarray(face, "RGBA").resize((width, height), Image.Resampling.LANCZOS)
    x = int(round(cx - width / 2.0))
    y = int(round(bottom - height - hop))
    # Compositing clips safely, so allow the boots to land directly on the keys.
    return np.asarray(c).copy(), (x, y, width, height)


def _tva_workstation_frame(src: Source, k: int, review: bool = False,
                           pose_frame: int | None = None) -> np.ndarray:
    """Layer the original illustrated laptop operator naturally in front of the console."""
    canvas = Image.fromarray(_tva_terminal(k, 2.0 * math.pi * k / 100.0, review), "RGBA")
    # Source frames contain her complete characteristic seated pose and laptop.
    # Keep the laptop intact; scale/position the drawing instead of cutting it up.
    if pose_frame is None:
        pose_frame = 330 + ((k * 19 // 100) % 19)
    operator = Image.fromarray(src[pose_frame], "RGBA").resize((88, 96), Image.Resampling.LANCZOS)
    canvas.alpha_composite(operator, (2, 108))
    return np.asarray(canvas).copy()


def build_tva_work(src: Source) -> list[np.ndarray]:
    """A four-second loop: Miss Minutes types at the TVA television workstation."""
    return [_tva_workstation_frame(src, k) for k in range(TVA_WORK_COUNT)]


def build_timeline_check(src: Source) -> list[np.ndarray]:
    """Six-second idle skit: she spots, studies, resolves, and logs a timeline variance."""
    frames: list[np.ndarray] = []
    pose_order = (330, 331, 337, 338, 341, 342, 344, 346, 347, 348)
    for k in range(TIMELINE_COUNT):
        # Alert state ramps in, remains readable while she studies the branch, then clears.
        review = 24 <= k < 112
        if k < 22:
            pose = 330 + (k * 8 // 22)
        elif k < 53:
            pose = pose_order[(k - 22) % len(pose_order)]
        elif k < 97:
            pose = pose_order[(k // 3) % len(pose_order)]
        elif k < 122:
            pose = pose_order[(k // 4) % len(pose_order)]
        else:
            pose = 330 + ((k - 122) * 8 // 28)
        frame = _tva_workstation_frame(src, k, review, pose)
        frames.append(frame)
    return frames


def build_gaze_follow(src: Source) -> list[np.ndarray]:
    """She watches something move across the room, then comes back to center."""
    # schedule: list of (dx, dy) per key, with saccade frames between holds
    keys = [(-4, 0), (-4, 3), (0, 3), (4, 3), (4, 0), (4, -3), (0, -3), (0, 0)]
    sched: list[tuple[int, int]] = []
    sched += [(0, 0)] * 6                    # rest at center
    for i, (dx, dy) in enumerate(keys):
        prev = (0, 0) if i == 0 else keys[i - 1]
        if (dx, dy) == prev:
            continue
        hold = 8 if (dx, dy) != (0, 0) else 8
        # 2-frame saccade: halfway, then target
        mid = (int(round((prev[0] + dx) / 2.0)), int(round((prev[1] + dy) / 2.0)))
        sched.append(mid)
        sched.append((dx, dy))
        sched += [(dx, dy)] * (hold - 2)
    while len(sched) < GAZE_COUNT:
        sched.append((0, 0))
    sched = sched[:GAZE_COUNT]

    frames: list[np.ndarray] = []
    for k, (dx, dy) in enumerate(sched):
        base = src[IDLE_START + (k % IDLE_COUNT)]
        tel = shift_pupils(base, dx, dy)
        # tiny lean toward the direction she is watching
        lean = 0.0
        if dx != 0:
            lean = 0.9 * (1 if dx > 0 else -1)
        if lean:
            tel = rotate(tel, (REF_CX, REF_BOTTOM), lean)
        frames.append(tel)
    return frames


# --------------------------------------------------------------------------
# JEALOUS HUFF (1380-1429) - theatrical "well, I see how it is"
# --------------------------------------------------------------------------
def build_jealous(src: Source, arm_l: np.ndarray, body: np.ndarray, rest: float) -> list[np.ndarray]:
    idle = src[IDLE_START]
    feet = (REF_CX, REF_BOTTOM + 1.0)
    frames: list[np.ndarray] = []

    eye_right = shift_pupils(idle, 4, 1)
    eye_left = shift_pupils(idle, -4, -1)
    eye_center = idle

    def pose(face: np.ndarray, arm_deg: float, turn: float, dx: float, dy: float = 0.0, squash: float = 1.0) -> np.ndarray:
        # body art matches the pilot body (same drawing); swap left arm and eyes
        arm = rotate(arm_l, ARM_PIVOT_L, arm_deg)
        c = over(arm, body)
        # put the chosen eyes onto the face (copy back the eye lens region)
        # note: eyes sit at fixed coordinates before rotation
        c = over(c, _tinted_eyes(face))
        if squash != 1.0:
            c = scale_about(c, 1.0 / math.sqrt(squash), squash, feet[0], feet[1])
        if turn:
            c = rotate(c, feet, turn)
        if dx or dy:
            c = translate(c, dx, dy)
        return c

    def _tinted_eyes(face: np.ndarray) -> np.ndarray:
        out = np.zeros((H, W, 4), dtype=np.uint8)
        for (x0, y0, x1, y1) in [(68, 38, 102, 84), (104, 38, 139, 84)]:
            out[y0:y1, x0:x1] = face[y0:y1, x0:x1]
        return out

    flick = -78.0  # arm out to the side, palm out: "well, excuse me!"

    frames.append(idle)  # 0

    # wind up (3 frames): rise a touch, arm starts to lift
    for k in range(1, 4):
        t = k / 3.0
        frames.append(pose(eye_center, lerp(rest, rest * 0.94, ease_out_cubic(t)), 1.2 * t, 1.5 * t, dy=-0.8 * t))

    # snap away: body turns, arm flicks up, eyes look off to the side (7 frames)
    snap_n = 7
    for k in range(1, snap_n + 1):
        t = k / snap_n
        p = ease_out_back(t, 1.2)
        frames.append(pose(eye_right, lerp(rest * 0.94, flick, p), lerp(1.2, 7.5, p), lerp(1.5, -4.5, p), squash=1.0 - 0.015 * math.sin(math.pi * t)))

    # offended hold (18 frames): little foot-tap bobs, arm flicks, side-eye glance back
    hold_n = 18
    for k in range(1, hold_n + 1):
        ph = 2.0 * math.pi * k / 9.0
        bobb = 1.6 * abs(math.sin(ph))
        arm = flick - 6.0 * abs(math.sin(ph)) - 1.2 * math.sin(k * 1.9)
        turn = 7.5 + 0.7 * math.sin(ph)
        face = eye_right if (k < 6 or k >= 14) else eye_left
        frames.append(pose(face, arm, turn, -4.5, dy=-bobb))

    # turn back to center (8 frames): arm drops, eyes return
    back_n = 8
    for k in range(1, back_n + 1):
        t = k / back_n
        p = ease_in_out(t)
        frames.append(pose(eye_center, lerp(flick, rest, p), lerp(7.5, -1.2, p), lerp(-4.5, 0.6, p), squash=1.0 - 0.01 * math.sin(math.pi * t)))

    # settle with a tiny "hmph" nod (remaining frames)
    for k in range(len(frames), JEALOUS_COUNT):
        t = (k - len(frames) + 1) / max(1.0, float(JEALOUS_COUNT - len(frames)))
        frames.append(pose(eye_center, rest, lerp(-1.2, 0.0, ease_out_cubic(t)), lerp(0.6, 0.0, ease_out_cubic(t)),
                           dy=-0.9 * math.sin(math.pi * t) * (1.0 - t), squash=1.0 - 0.012 * math.sin(math.pi * t) * (1.0 - t)))
    return frames[:JEALOUS_COUNT]


# --------------------------------------------------------------------------
# main
# --------------------------------------------------------------------------
def main() -> None:
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--src-zip", default=os.path.join(root, "tools", "frames_src.zip"))
    ap.add_argument("--src-dir", default=None)
    ap.add_argument("--out", default=os.path.join(root, "assets", "frames_new"))
    ap.add_argument("--only", default="", help="comma list: reframe,wave,tada,giggle,thinking,snoop,tea,speak,listen,tva,timeline,gaze,jealous")
    args = ap.parse_args()

    only = set(x.strip() for x in args.only.split(",") if x.strip())
    want = lambda name: not only or name in only

    src = Source(args.src_zip if not args.src_dir else None, args.src_dir)
    os.makedirs(args.out, exist_ok=True)

    pilot = src[550]
    arm_l = cut_arm(pilot, "L")
    arm_r = cut_arm(pilot, "R")
    body_l = remove_arm(pilot, arm_l)
    body_both = remove_arm(body_l, arm_r)
    rest = find_rest_angle(pilot, arm_l, body_l, src[IDLE_START])
    print("pilot: rest angle %.1f deg, arm %d px" % (rest, int((arm_l[:, :, 3] > 0).sum())))

    written: dict[int, np.ndarray] = {}

    if want("reframe"):
        for i in KEEP_ORIGINAL:
            frame = src[i]
            if 300 <= i <= 324:      # idle: breathing drift over the illustrated blink cycle
                frame = add_life(frame, i - 300, period=25.0, sway=0.20, bob=0.28)
            elif 330 <= i <= 348:    # working: focused micro-sway
                frame = add_life(frame, i - 330, period=19.0, sway=0.24, bob=0.34)
            elif 400 <= i <= 435:    # error / "sad": add a fuming shake (was 36 frozen frames)
                frame = add_life(frame, i - 400, period=12.0, sway=1.1, bob=0.6)
            elif 440 <= i <= 479:    # warning: keep the alert face alive between key poses
                frame = add_life(frame, i - 440, period=40.0, sway=0.24, bob=0.24)
            elif 490 <= i <= 534:    # sweet dark: add a slow creepy sway
                frame = add_life(frame, i - 490, period=15.0, sway=0.8, bob=0.0)
            elif 720 <= i <= 765:    # side-eye: restrained, suspicious shift
                frame = add_life(frame, i - 720, period=23.0, sway=0.28, bob=0.18)
            written[i] = reframe(frame)

    if want("wave"):
        for k, f in enumerate(build_wave(src, arm_l, body_l, rest)):
            written[WAVE_START + k] = reframe(f)

    if want("tada"):
        for k, f in enumerate(build_tada(src, arm_l, body_both, rest)):
            written[TADA_START + k] = reframe(f)

    if want("giggle"):
        for k, f in enumerate(build_giggle(src)):
            written[GIGGLE_START + k] = reframe(f)

    if want("thinking"):
        for k, f in enumerate(build_thinking(src)):
            written[350 + k] = reframe(f)

    if want("tea"):
        for k, f in enumerate(build_tea(src)):
            written[TEA_START + k] = reframe(f)

    if want("snoop"):
        for k, f in enumerate(build_snoop(src)):
            written[660 + k] = reframe(f)

    if want("speak"):
        for k, f in enumerate(build_speaking(src)):
            written[SPEAK_START + k] = reframe(f)

    if want("listen"):
        for k, f in enumerate(build_listening(src)):
            written[LISTEN_START + k] = reframe(f)

    if want("tva"):
        for k, f in enumerate(build_tva_work(src)):
            written[TVA_WORK_START + k] = reframe(f)

    if want("timeline"):
        for k, f in enumerate(build_timeline_check(src)):
            written[TIMELINE_START + k] = reframe(f)

    if want("gaze"):
        for k, f in enumerate(build_gaze_follow(src)):
            written[GAZE_START + k] = reframe(f)

    if want("jealous"):
        for k, f in enumerate(build_jealous(src, arm_l, body_l, rest)):
            written[JEALOUS_START + k] = reframe(f)

    # remove stale frames that are no longer part of the set
    if not only:
        for name in os.listdir(args.out):
            if name.startswith("f_") and name.endswith(".bin"):
                idx = int(name[2:-4])
                if idx not in written:
                    os.remove(os.path.join(args.out, name))

    for i in sorted(written):
        with open(os.path.join(args.out, "f_%03d.bin" % i), "wb") as fh:
            fh.write(encode_bgra(written[i]))
    print("wrote %d frames to %s" % (len(written), args.out))


if __name__ == "__main__":
    main()
