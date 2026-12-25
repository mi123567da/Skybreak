import math
import os
import random
import struct
import wave

SR = 44100


class Biquad:
    """Standard RBJ biquad filter (bp, lp, hp, peak)."""

    def __init__(self, mode, freq, q=0.707, gain_db=0.0):
        freq = max(20.0, min(SR * 0.45, freq))
        w0 = 2.0 * math.pi * freq / SR
        cos_w0 = math.cos(w0)
        sin_w0 = math.sin(w0)
        alpha = sin_w0 / (2.0 * max(0.1, q))

        if mode == "bp":
            b0, b1, b2 = alpha, 0.0, -alpha
            a0, a1, a2 = 1.0 + alpha, -2.0 * cos_w0, 1.0 - alpha
        elif mode == "lp":
            b0 = (1.0 - cos_w0) * 0.5
            b1 = 1.0 - cos_w0
            b2 = (1.0 - cos_w0) * 0.5
            a0, a1, a2 = 1.0 + alpha, -2.0 * cos_w0, 1.0 - alpha
        elif mode == "hp":
            b0 = (1.0 + cos_w0) * 0.5
            b1 = -(1.0 + cos_w0)
            b2 = (1.0 + cos_w0) * 0.5
            a0, a1, a2 = 1.0 + alpha, -2.0 * cos_w0, 1.0 - alpha
        elif mode == "peak":
            A = 10.0 ** (gain_db / 40.0)
            b0 = 1.0 + alpha * A
            b1 = -2.0 * cos_w0
            b2 = 1.0 - alpha * A
            a0 = 1.0 + alpha / A
            a1 = -2.0 * cos_w0
            a2 = 1.0 - alpha / A
        else:
            raise ValueError(mode)

        inv_a0 = 1.0 / a0
        self.b0, self.b1, self.b2 = b0 * inv_a0, b1 * inv_a0, b2 * inv_a0
        self.a1, self.a2 = a1 * inv_a0, a2 * inv_a0
        self.x1 = self.x2 = self.y1 = self.y2 = 0.0

    def process_buf(self, buf):
        b0, b1, b2, a1, a2 = self.b0, self.b1, self.b2, self.a1, self.a2
        x1, x2, y1, y2 = self.x1, self.x2, self.y1, self.y2
        out = [0.0] * len(buf)
        for i, x0 in enumerate(buf):
            y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
            out[i] = y0
            x2, x1 = x1, x0
            y2, y1 = y1, y0
        self.x1, self.x2, self.y1, self.y2 = x1, x2, y1, y2
        return out


def comb_steel(buf, delay_ms, fb=0.52, damp=0.35):
    """Short damped feedback comb filter simulating hollow machined steel receiver."""
    d = max(4, int(delay_ms * 0.001 * SR))
    n = len(buf)
    out = [0.0] * n
    lp_state = 0.0
    for i in range(n):
        delayed = out[i - d] if i >= d else 0.0
        lp_state = lp_state * damp + delayed * (1.0 - damp)
        out[i] = buf[i] + lp_state * fb
    return out


def mix_into(dst, src, start_sec, gain=1.0):
    i0 = int(start_sec * SR)
    n_dst = len(dst)
    for i, s in enumerate(src):
        idx = i0 + i
        if 0 <= idx < n_dst:
            dst[idx] += s * gain


def steel_clack(rng, weight=1.0, brightness=1.0, decay_scale=1.0,
                body_hz=195.0, metallic=1.0, cavity_ms=0.72):
    """
    Hard, crisp, high-crest steel-on-steel firearm impact.
    Combines sub-ms hard contact transient, dual steel waveguide combs,
    inharmonic damped steel modes, and damped low-mid receiver mass thump.
    """
    dur = max(0.06, 0.095 * decay_scale)
    n = int(dur * SR)

    exc = [0.0] * n
    exc[0] = 1.0
    if n > 2:
        exc[1] = -0.75
        exc[2] = 0.55
    for k in range(3, min(int(0.0020 * SR), n)):
        exc[k] = rng.uniform(-1.0, 1.0) * math.exp(-k / (0.00045 * SR)) * 0.85

    for tap_ms, tap_g in [(1.9, 0.42), (4.4, 0.22)]:
        idx = int(tap_ms * 0.001 * SR)
        if idx + 12 < n:
            for k in range(12):
                exc[idx + k] += rng.uniform(-1.0, 1.0) * tap_g * math.exp(-k / 4.0)

    c1 = comb_steel(exc, cavity_ms / brightness, fb=0.56 * metallic, damp=0.28)
    c2 = comb_steel(exc, (cavity_ms * 1.37) / brightness, fb=0.48 * metallic, damp=0.36)
    c_mix = [(c1[i] * 0.62 + c2[i] * 0.52) for i in range(n)]
    c_mix = Biquad("hp", 750.0 * brightness, 0.75).process_buf(c_mix)
    c_mix = Biquad("lp", min(11500.0, 9200.0 * brightness), 0.75).process_buf(c_mix)

    c_dec = 0.013 * decay_scale * SR
    out = [0.0] * n
    for i in range(n):
        out[i] += c_mix[i] * math.exp(-i / c_dec) * (0.95 + 0.35 * metallic)

    m1 = Biquad("bp", 2350.0 * brightness, 6.5).process_buf(exc)
    m2 = Biquad("bp", 4550.0 * brightness, 7.5).process_buf(exc)
    m_dec = 0.011 * decay_scale * SR
    for i in range(n):
        env = math.exp(-i / m_dec)
        out[i] += (m1[i] * 1.45 + m2[i] * 1.15) * env * metallic

    exc_b = [0.0] * n
    for i in range(min(int(0.005 * SR), n)):
        exc_b[i] = (1.0 if i < 6 else rng.uniform(-1.0, 1.0)) * math.exp(-i / (0.0018 * SR))
    b_lo = Biquad("bp", body_hz, 1.9).process_buf(exc_b)
    b_mid = Biquad("bp", body_hz * 2.15, 2.2).process_buf(exc_b)
    b_dec = 0.022 * decay_scale * SR
    for i in range(n):
        env = math.exp(-i / b_dec)
        out[i] += (b_lo[i] * 2.8 + b_mid[i] * 1.25) * weight * env

    return out


def polymer_thud(rng, weight=1.0, body_hz=155.0):
    """Hollow dense polymer/metal magazine thump (for magwell slap & seat)."""
    dur = 0.075
    n = int(dur * SR)
    exc = [0.0] * n
    for i in range(min(int(0.006 * SR), n)):
        exc[i] = (0.9 if i < 8 else rng.uniform(-1.0, 1.0)) * math.exp(-i / (0.0022 * SR))
    b1 = Biquad("bp", body_hz, 2.1).process_buf(exc)
    b2 = Biquad("bp", body_hz * 2.6, 2.4).process_buf(exc)
    b3 = Biquad("bp", 1250.0, 2.8).process_buf(exc)
    out = [0.0] * n
    for i in range(n):
        e1 = math.exp(-i / (0.024 * SR))
        e2 = math.exp(-i / (0.010 * SR))
        out[i] = (b1[i] * 3.4 * e1 + b2[i] * 1.8 * e1 + b3[i] * 0.9 * e2) * weight
    return out


def metal_slide(rng, dur, cavity_ms=0.68, f_center=2900.0, body_hz=520.0,
                ticks_per_sec=420.0, vel_curve="flat", metallic=1.0):
    """Tight, dry, non-hissy steel-on-steel or polymer-on-metal sliding texture."""
    n = int(dur * SR)
    exc = [0.0] * n
    p_base = ticks_per_sec / SR
    fade_n = max(1, int(0.005 * SR))

    for i in range(n):
        u = i / max(1, n - 1)
        if vel_curve == "accel":
            vel = 0.35 + 0.85 * (u ** 0.75)
        elif vel_curve == "decel":
            vel = 1.15 - 0.75 * (u ** 1.05)
        elif vel_curve == "arch":
            vel = math.sin(math.pi * u) ** 0.7
        else:
            vel = 0.9

        edge = 1.0
        if i < fade_n:
            edge = i / fade_n
        elif i > n - fade_n:
            edge = (n - i) / fade_n

        if rng.random() < p_base * vel:
            exc[i] += rng.uniform(-1.0, 1.0) * (0.55 + 0.65 * rng.random()) * vel * edge
        exc[i] += rng.uniform(-1.0, 1.0) * 0.032 * vel * edge

    c = comb_steel(exc, cavity_ms, fb=0.52 * metallic, damp=0.32)
    hi = Biquad("bp", f_center, 3.6).process_buf(c)
    hi2 = Biquad("bp", min(8500.0, f_center * 1.65), 4.2).process_buf(c)
    lo = Biquad("bp", body_hz, 2.2).process_buf(exc)

    out = [0.0] * n
    for i in range(n):
        out[i] = (hi[i] * 1.15 + hi2[i] * 0.65 * metallic) + lo[i] * 1.4
    return out


def add_room(buf, wet=0.11):
    """Short, tight close-mic tactical room reflections."""
    n = len(buf)
    taps = [
        (0.0038, 0.30), (0.0071, -0.24), (0.0112, 0.19),
        (0.0158, -0.14), (0.0215, 0.10), (0.0280, -0.07),
    ]
    ref = [0.0] * n
    for delay_s, g in taps:
        d = int(delay_s * SR)
        for i in range(d, n):
            ref[i] += buf[i - d] * g
    ref = Biquad("lp", 2900.0, 0.707).process_buf(ref)
    ref = Biquad("hp", 160.0, 0.707).process_buf(ref)
    return [buf[i] + ref[i] * wet for i in range(n)]


def finalize_and_save(buf, path, target_peak=0.90, drive=2.15):
    buf = Biquad("hp", 50.0, 0.707).process_buf(buf)
    buf = Biquad("peak", 210.0, 1.0, 2.5).process_buf(buf)
    buf = Biquad("peak", 2800.0, 1.3, 1.5).process_buf(buf)
    buf = Biquad("lp", 11000.0, 0.707).process_buf(buf)

    peak = max((abs(x) for x in buf), default=1e-6)
    norm = drive / max(peak, 1e-6)
    sat = [math.tanh(x * norm) for x in buf]
    sat_peak = max((abs(x) for x in sat), default=1.0)
    scale = target_peak / sat_peak

    fade_n = int(0.005 * SR)
    n = len(sat)
    for i in range(fade_n):
        idx = n - 1 - i
        if idx >= 0:
            sat[idx] *= i / fade_n

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        frames = bytearray()
        for x in sat:
            v = int(max(-32767, min(32767, round(x * scale * 32767.0))))
            frames += struct.pack("<h", v)
        wf.writeframes(frames)


def build_bolt():
    """SR-9 Bolt-Action Cycle (0.86s, 0.10s lead-in after sniper shot)."""
    rng = random.Random(2026122511)
    buf = [0.0] * int(0.86 * SR)

    mix_into(buf, steel_clack(rng, weight=0.60, brightness=1.18, decay_scale=0.75, body_hz=260, metallic=1.1, cavity_ms=0.62), 0.100, 0.85)
    mix_into(buf, steel_clack(rng, weight=0.35, brightness=1.35, decay_scale=0.55, body_hz=350, metallic=1.15, cavity_ms=0.48), 0.118, 0.52)
    mix_into(buf, metal_slide(rng, 0.130, cavity_ms=0.66, f_center=2600, body_hz=500, ticks_per_sec=440, vel_curve="accel", metallic=1.05), 0.150, 0.34)
    mix_into(buf, steel_clack(rng, weight=1.15, brightness=0.96, decay_scale=1.05, body_hz=185, metallic=1.05, cavity_ms=0.76), 0.276, 1.05)
    mix_into(buf, steel_clack(rng, weight=0.45, brightness=1.25, decay_scale=0.65, body_hz=290, metallic=1.1, cavity_ms=0.54), 0.295, 0.44)
    mix_into(buf, metal_slide(rng, 0.128, cavity_ms=0.60, f_center=3100, body_hz=560, ticks_per_sec=480, vel_curve="arch", metallic=1.1), 0.455, 0.36)
    mix_into(buf, steel_clack(rng, weight=1.45, brightness=0.92, decay_scale=1.15, body_hz=160, metallic=1.08, cavity_ms=0.80), 0.578, 1.25)
    mix_into(buf, polymer_thud(rng, weight=0.85, body_hz=145), 0.578, 0.72)
    mix_into(buf, steel_clack(rng, weight=0.80, brightness=1.15, decay_scale=0.85, body_hz=230, metallic=1.15, cavity_ms=0.58), 0.654, 0.95)
    mix_into(buf, steel_clack(rng, weight=0.40, brightness=1.38, decay_scale=0.60, body_hz=340, metallic=1.15, cavity_ms=0.46), 0.672, 0.50)

    return add_room(buf, wet=0.11)


def build_reload():
    """Tactical Magazine Swap (0.98s)."""
    rng = random.Random(2026122522)
    buf = [0.0] * int(0.98 * SR)

    mix_into(buf, steel_clack(rng, weight=0.42, brightness=1.32, decay_scale=0.60, body_hz=310, metallic=1.05, cavity_ms=0.50), 0.015, 0.72)
    mix_into(buf, steel_clack(rng, weight=0.28, brightness=1.45, decay_scale=0.48, body_hz=390, metallic=1.0, cavity_ms=0.42), 0.030, 0.42)
    mix_into(buf, metal_slide(rng, 0.145, cavity_ms=0.88, f_center=1750, body_hz=360, ticks_per_sec=320, vel_curve="decel", metallic=0.65), 0.055, 0.42)
    mix_into(buf, polymer_thud(rng, weight=0.75, body_hz=175), 0.195, 0.55)
    mix_into(buf, steel_clack(rng, weight=0.40, brightness=0.82, decay_scale=0.65, body_hz=230, metallic=0.72, cavity_ms=0.78), 0.196, 0.45)
    mix_into(buf, polymer_thud(rng, weight=0.65, body_hz=195), 0.455, 0.58)
    mix_into(buf, steel_clack(rng, weight=0.45, brightness=0.88, decay_scale=0.68, body_hz=250, metallic=0.75, cavity_ms=0.72), 0.456, 0.48)
    mix_into(buf, metal_slide(rng, 0.140, cavity_ms=0.78, f_center=2150, body_hz=420, ticks_per_sec=380, vel_curve="accel", metallic=0.78), 0.500, 0.45)
    mix_into(buf, polymer_thud(rng, weight=1.45, body_hz=148), 0.640, 1.15)
    mix_into(buf, steel_clack(rng, weight=1.10, brightness=0.95, decay_scale=1.00, body_hz=185, metallic=0.95, cavity_ms=0.70), 0.642, 1.05)
    mix_into(buf, steel_clack(rng, weight=0.65, brightness=1.30, decay_scale=0.72, body_hz=290, metallic=1.15, cavity_ms=0.52), 0.664, 0.92)
    mix_into(buf, steel_clack(rng, weight=0.30, brightness=1.45, decay_scale=0.50, body_hz=380, metallic=1.1, cavity_ms=0.44), 0.682, 0.42)

    return add_room(buf, wet=0.11)


def build_reload_done():
    """Chamber Round / Bolt Release Finish (0.44s)."""
    rng = random.Random(2026122533)
    buf = [0.0] * int(0.44 * SR)

    mix_into(buf, steel_clack(rng, weight=0.58, brightness=1.18, decay_scale=0.62, body_hz=260, metallic=1.1, cavity_ms=0.58), 0.012, 0.78)
    mix_into(buf, metal_slide(rng, 0.082, cavity_ms=0.62, f_center=3000, body_hz=540, ticks_per_sec=520, vel_curve="accel", metallic=1.15), 0.022, 0.38)
    mix_into(buf, steel_clack(rng, weight=0.80, brightness=1.22, decay_scale=0.72, body_hz=230, metallic=1.15, cavity_ms=0.54), 0.102, 0.92)
    mix_into(buf, metal_slide(rng, 0.044, cavity_ms=0.56, f_center=3400, body_hz=620, ticks_per_sec=600, vel_curve="accel", metallic=1.2), 0.142, 0.34)
    mix_into(buf, polymer_thud(rng, weight=1.15, body_hz=155), 0.184, 0.95)
    mix_into(buf, steel_clack(rng, weight=1.45, brightness=1.02, decay_scale=1.12, body_hz=175, metallic=1.15, cavity_ms=0.72), 0.184, 1.28)
    mix_into(buf, steel_clack(rng, weight=0.68, brightness=1.34, decay_scale=0.74, body_hz=300, metallic=1.18, cavity_ms=0.50), 0.203, 0.72)

    return add_room(buf, wet=0.11)


def main(out_dir):
    finalize_and_save(build_bolt(), os.path.join(out_dir, "bolt.wav"))
    finalize_and_save(build_reload(), os.path.join(out_dir, "reload.wav"))
    finalize_and_save(build_reload_done(), os.path.join(out_dir, "reload_done.wav"))
    print("Generated bolt.wav, reload.wav, reload_done.wav in", out_dir)


if __name__ == "__main__":
    import sys
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
