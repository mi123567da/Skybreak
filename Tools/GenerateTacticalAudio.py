import math
import os
import random
import struct
import wave

SR = 44100


class Biquad:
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

    def process(self, buf):
        b0, b1, b2, a1, a2 = self.b0, self.b1, self.b2, self.a1, self.a2
        x1 = x2 = y1 = y2 = 0.0
        out = [0.0] * len(buf)
        for i, x0 in enumerate(buf):
            y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
            out[i] = y0
            x2, x1 = x1, x0
            y2, y1 = y1, y0
        return out


def comb_steel(buf, delay_ms, fb=0.52, damp=0.30):
    d = max(4, int(delay_ms * 0.001 * SR))
    n = len(buf)
    out = [0.0] * n
    lp = 0.0
    for i in range(n):
        delayed = out[i - d] if i >= d else 0.0
        lp = lp * damp + delayed * (1.0 - damp)
        out[i] = buf[i] + lp * fb
    return out


def mix_into(dst, src, start_sec, gain=1.0):
    i0 = int(start_sec * SR)
    n_dst = len(dst)
    for i, s in enumerate(src):
        idx = i0 + i
        if 0 <= idx < n_dst:
            dst[idx] += s * gain


def steel_ping(rng, cavity_ms=0.44, brightness=1.25, decay_ms=16.0, body_hz=320.0, weight=0.5):
    dur = max(0.045, decay_ms * 0.0055)
    n = int(dur * SR)
    exc = [0.0] * n
    exc[0] = 1.0
    if n > 2:
        exc[1] = -0.8
        exc[2] = 0.5
    for i in range(3, min(int(0.0018 * SR), n)):
        exc[i] = rng.uniform(-1.0, 1.0) * math.exp(-i / (0.0004 * SR))
    c1 = comb_steel(exc, cavity_ms / brightness, fb=0.60, damp=0.22)
    c2 = comb_steel(exc, (cavity_ms * 1.41) / brightness, fb=0.52, damp=0.28)
    m = Biquad("hp", 1100.0 * brightness, 0.75).process([c1[i] * 0.6 + c2[i] * 0.5 for i in range(n)])
    b = Biquad("bp", body_hz, 2.0).process(exc)
    tau = decay_ms * 0.001 * SR
    return [m[i] * math.exp(-i / tau) + b[i] * weight * 1.8 * math.exp(-i / (0.015 * SR)) for i in range(n)]


def add_room(buf, wet=0.12):
    n = len(buf)
    taps = [(0.0041, 0.30), (0.0078, -0.23), (0.0124, 0.17), (0.0182, -0.12), (0.0255, 0.08)]
    ref = [0.0] * n
    for ds, g in taps:
        d = int(ds * SR)
        for i in range(d, n):
            ref[i] += buf[i - d] * g
    ref = Biquad("lp", 3200.0, 0.707).process(ref)
    ref = Biquad("hp", 150.0, 0.707).process(ref)
    return [buf[i] + ref[i] * wet for i in range(n)]


def finalize(buf, target_peak=0.88, drive=1.45, hp_hz=45.0):
    buf = Biquad("hp", hp_hz, 0.707).process(buf)
    peak = max((abs(x) for x in buf), default=1e-6)
    norm = drive / max(peak, 1e-6)
    sat = [math.tanh(x * norm) for x in buf]
    sp = max((abs(x) for x in sat), default=1.0)
    scale = target_peak / sp
    fade_n = min(len(sat) // 6, int(0.008 * SR))
    n = len(sat)
    for i in range(fade_n):
        idx = n - 1 - i
        if idx >= 0:
            sat[idx] *= i / fade_n
    return [x * scale for x in sat]


def save_wav(samples, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        frames = bytearray()
        for x in samples:
            v = int(max(-32767, min(32767, round(x * 32767.0))))
            frames += struct.pack("<h", v)
        wf.writeframes(frames)


def whoosh(rng, dur, f_lo=380.0, f_hi=1850.0, peak_u=0.45):
    n = int(dur * SR)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    lo = Biquad("bp", f_lo, 1.4).process(raw)
    mid = Biquad("bp", (f_lo + f_hi) * 0.5, 1.8).process(raw)
    hi = Biquad("bp", f_hi, 2.2).process(raw)
    out = [0.0] * n
    for i in range(n):
        u = i / max(1, n - 1)
        env = (u / peak_u) ** 1.4 if u < peak_u else ((1.0 - u) / (1.0 - peak_u)) ** 1.8
        w_hi = math.sin(math.pi * u) ** 1.6
        out[i] = (lo[i] * 0.9 + mid[i] * 1.15 * w_hi + hi[i] * 0.75 * (w_hi ** 1.5)) * env
    return out


def chime_note(freq, dur, gain=1.0, brightness=1.0):
    n = int(dur * SR)
    out = [0.0] * n
    ratios = [(1.0, 1.0, 1.0), (2.0, 0.34 * brightness, 0.62), (3.0, 0.12 * brightness, 0.38), (4.02, 0.06 * brightness, 0.25)]
    for r, amp, dec_mul in ratios:
        f = freq * r
        if f > SR * 0.44:
            continue
        tau = dur * 0.28 * dec_mul
        w = 2.0 * math.pi * f / SR
        for i in range(n):
            t = i / SR
            atk = min(1.0, t / 0.0025)
            out[i] += math.sin(w * i) * amp * atk * math.exp(-t / tau) * gain
    return out


def build_knife_draw():
    rng = random.Random(3001)
    buf = [0.0] * int(0.38 * SR)
    mix_into(buf, whoosh(rng, 0.14, 520, 2600, 0.5), 0.005, 0.25)
    mix_into(buf, steel_ping(rng, cavity_ms=0.38, brightness=1.35, decay_ms=16, body_hz=380, weight=0.35), 0.025, 0.80)
    mix_into(buf, steel_ping(rng, cavity_ms=0.45, brightness=1.22, decay_ms=18, body_hz=320, weight=0.45), 0.115, 0.92)
    mix_into(buf, whoosh(rng, 0.11, 680, 3200, 0.4), 0.130, 0.22)
    mix_into(buf, steel_ping(rng, cavity_ms=0.34, brightness=1.48, decay_ms=22, body_hz=300, weight=0.65), 0.215, 1.15)
    mix_into(buf, steel_ping(rng, cavity_ms=0.29, brightness=1.62, decay_ms=14, body_hz=420, weight=0.30), 0.230, 0.55)
    return finalize(add_room(buf, 0.13), target_peak=0.86, drive=1.5)


def build_knife_swing():
    rng = random.Random(3002)
    buf = [0.0] * int(0.22 * SR)
    mix_into(buf, whoosh(rng, 0.20, 420, 2400, 0.38), 0.005, 1.15)
    mix_into(buf, steel_ping(rng, cavity_ms=0.36, brightness=1.55, decay_ms=10, body_hz=520, weight=0.12), 0.012, 0.18)
    return finalize(add_room(buf, 0.10), target_peak=0.86, drive=1.35)


def build_knife_hit():
    rng = random.Random(3003)
    buf = [0.0] * int(0.26 * SR)
    mix_into(buf, steel_ping(rng, cavity_ms=0.42, brightness=1.30, decay_ms=15, body_hz=260, weight=0.75), 0.002, 0.95)
    n_th = int(0.11 * SR)
    exc = [rng.uniform(-1.0, 1.0) * math.exp(-i / (0.009 * SR)) for i in range(n_th)]
    lo = Biquad("bp", 135.0, 1.6).process(exc)
    mid = Biquad("bp", 520.0, 1.8).process(exc)
    th = [lo[i] * 2.8 * math.exp(-i / (0.032 * SR)) + mid[i] * 1.4 * math.exp(-i / (0.018 * SR)) for i in range(n_th)]
    mix_into(buf, th, 0.004, 1.15)
    mix_into(buf, whoosh(rng, 0.09, 900, 3800, 0.25), 0.008, 0.45)
    return finalize(add_room(buf, 0.12), target_peak=0.90, drive=1.7)


def build_nade_throw():
    rng = random.Random(3004)
    buf = [0.0] * int(0.36 * SR)
    mix_into(buf, steel_ping(rng, cavity_ms=0.32, brightness=1.55, decay_ms=14, body_hz=410, weight=0.30), 0.010, 0.78)
    mix_into(buf, steel_ping(rng, cavity_ms=0.46, brightness=1.25, decay_ms=16, body_hz=310, weight=0.42), 0.068, 0.65)
    mix_into(buf, whoosh(rng, 0.20, 320, 1450, 0.42), 0.125, 1.05)
    return finalize(add_room(buf, 0.12), target_peak=0.86, drive=1.45)


def build_slide():
    rng = random.Random(3005)
    dur = 0.58
    n = int(dur * SR)
    buf = [0.0] * n
    n_k = int(0.08 * SR)
    exc_k = [rng.uniform(-1.0, 1.0) * math.exp(-i / (0.004 * SR)) for i in range(n_k)]
    k_lo = Biquad("bp", 130.0, 1.8).process(exc_k)
    k_mid = Biquad("bp", 420.0, 2.0).process(exc_k)
    mix_into(buf, [k_lo[i] * 2.4 + k_mid[i] * 1.1 for i in range(n_k)], 0.010, 0.95)

    exc = [0.0] * n
    for i in range(n):
        t = i / SR
        env = t / 0.025 if t < 0.025 else math.exp(-(t - 0.025) / 0.22) * max(0.0, 1.0 - max(0.0, (t - 0.44) / 0.14))
        if rng.random() < (680.0 / SR) * (0.4 + 0.8 * env):
            exc[i] += rng.uniform(-1.0, 1.0) * 1.1 * env
        exc[i] += rng.uniform(-1.0, 1.0) * 0.22 * env

    g_lo = Biquad("bp", 340.0, 1.4).process(exc)
    g_mid = Biquad("bp", 1450.0, 1.8).process(exc)
    g_hi = Biquad("bp", 3600.0, 2.2).process(exc)
    for i in range(n):
        buf[i] += g_lo[i] * 1.35 + g_mid[i] * 1.05 + g_hi[i] * 0.65

    return finalize(add_room(buf, 0.10), target_peak=0.84, drive=1.45)


def build_step(seed, pitch_scale=1.0):
    rng = random.Random(seed)
    n = int(0.14 * SR)
    buf = [0.0] * n
    for t0, w, f_mul in [(0.004, 1.0, 1.0), (0.042, 0.48, 1.22)]:
        m = int(0.065 * SR)
        exc = [0.0] * m
        for i in range(int(0.007 * SR)):
            exc[i] = rng.uniform(-1.0, 1.0) * math.exp(-i / (0.0022 * SR))
        for _ in range(10):
            idx = rng.randint(0, int(0.018 * SR))
            exc[idx] += rng.uniform(-0.6, 0.6)
        lo = Biquad("bp", 135.0 * pitch_scale * f_mul, 1.6).process(exc)
        mid = Biquad("bp", 580.0 * pitch_scale * f_mul, 1.9).process(exc)
        hi = Biquad("bp", 2400.0 * pitch_scale * f_mul, 2.2).process(exc)
        seg = [
            (lo[i] * 2.5 * math.exp(-i / (0.020 * SR))
             + mid[i] * 1.15 * math.exp(-i / (0.012 * SR))
             + hi[i] * 0.55 * math.exp(-i / (0.008 * SR))) * w
            for i in range(m)
        ]
        mix_into(buf, seg, t0, 1.0)
    return finalize(add_room(buf, 0.08), target_peak=0.80, drive=1.35)


def build_low_ammo():
    rng = random.Random(3008)
    buf = [0.0] * int(0.11 * SR)
    mix_into(buf, steel_ping(rng, cavity_ms=0.28, brightness=1.70, decay_ms=14, body_hz=520, weight=0.22), 0.004, 0.95)
    mix_into(buf, steel_ping(rng, cavity_ms=0.23, brightness=1.90, decay_ms=11, body_hz=640, weight=0.15), 0.022, 0.55)
    return finalize(add_room(buf, 0.08), target_peak=0.82, drive=1.35, hp_hz=120.0)


def build_hit():
    rng = random.Random(3009)
    n = int(0.095 * SR)
    buf = [0.0] * n
    exc = [0.0] * n
    exc[0] = 1.0
    exc[1] = -0.85
    for i in range(2, int(0.0045 * SR)):
        exc[i] = rng.uniform(-1.0, 1.0) * math.exp(-i / (0.0012 * SR))
    snap = Biquad("bp", 2650.0, 1.6).process(exc)
    body = Biquad("bp", 380.0, 2.0).process(exc)
    for i in range(n):
        buf[i] = snap[i] * 1.65 * math.exp(-i / (0.010 * SR)) + body[i] * 1.45 * math.exp(-i / (0.016 * SR))
    return finalize(buf, target_peak=0.86, drive=1.55)


def build_head():
    rng = random.Random(3010)
    buf = [0.0] * int(0.24 * SR)
    mix_into(buf, steel_ping(rng, cavity_ms=0.40, brightness=1.42, decay_ms=20, body_hz=260, weight=0.85), 0.000, 1.10)
    mix_into(buf, steel_ping(rng, cavity_ms=0.27, brightness=1.78, decay_ms=16, body_hz=420, weight=0.45), 0.009, 0.85)
    mix_into(buf, chime_note(1567.98, 0.18, gain=0.42, brightness=1.1), 0.006, 1.0)
    mix_into(buf, chime_note(2349.32, 0.16, gain=0.28, brightness=0.9), 0.016, 1.0)
    return finalize(add_room(buf, 0.10), target_peak=0.90, drive=1.55)


def build_kill():
    rng = random.Random(3011)
    buf = [0.0] * int(0.36 * SR)
    n_t = int(0.09 * SR)
    exc = [rng.uniform(-1.0, 1.0) * math.exp(-i / (0.005 * SR)) for i in range(n_t)]
    th = Biquad("bp", 145.0, 1.8).process(exc)
    mix_into(buf, [th[i] * 2.6 * math.exp(-i / (0.028 * SR)) for i in range(n_t)], 0.000, 0.85)
    mix_into(buf, steel_ping(rng, cavity_ms=0.36, brightness=1.35, decay_ms=14, body_hz=320, weight=0.35), 0.002, 0.55)
    mix_into(buf, chime_note(587.33, 0.24, gain=0.52, brightness=0.85), 0.008, 1.0)
    mix_into(buf, chime_note(880.00, 0.28, gain=0.48, brightness=0.95), 0.068, 1.0)
    return finalize(add_room(buf, 0.14), target_peak=0.90, drive=1.40)


def build_streak_up():
    rng = random.Random(3012)
    buf = [0.0] * int(0.48 * SR)
    mix_into(buf, whoosh(rng, 0.18, 600, 3200, 0.65), 0.000, 0.35)
    mix_into(buf, chime_note(587.33, 0.32, gain=0.42, brightness=0.9), 0.020, 1.0)
    mix_into(buf, chime_note(880.00, 0.36, gain=0.46, brightness=1.0), 0.085, 1.0)
    mix_into(buf, chime_note(1174.66, 0.40, gain=0.42, brightness=1.1), 0.150, 1.0)
    return finalize(add_room(buf, 0.18), target_peak=0.88, drive=1.35)


def build_pierce_multi():
    rng = random.Random(3013)
    buf = [0.0] * int(0.54 * SR)
    mix_into(buf, steel_ping(rng, cavity_ms=0.42, brightness=1.45, decay_ms=22, body_hz=210, weight=0.95), 0.000, 1.05)
    mix_into(buf, steel_ping(rng, cavity_ms=0.32, brightness=1.65, decay_ms=20, body_hz=260, weight=0.80), 0.055, 1.00)
    mix_into(buf, chime_note(783.99, 0.36, gain=0.44, brightness=1.0), 0.018, 1.0)
    mix_into(buf, chime_note(1174.66, 0.40, gain=0.42, brightness=1.1), 0.072, 1.0)
    mix_into(buf, chime_note(1567.98, 0.42, gain=0.34, brightness=1.15), 0.125, 1.0)
    return finalize(add_room(buf, 0.18), target_peak=0.90, drive=1.45)


def main(out_dir):
    save_wav(build_knife_draw(), os.path.join(out_dir, "knife_draw.wav"))
    save_wav(build_knife_swing(), os.path.join(out_dir, "knife_swing.wav"))
    save_wav(build_knife_hit(), os.path.join(out_dir, "knife_hit.wav"))
    save_wav(build_nade_throw(), os.path.join(out_dir, "nade_throw.wav"))
    save_wav(build_slide(), os.path.join(out_dir, "slide.wav"))
    save_wav(build_step(3006, 0.96), os.path.join(out_dir, "step_0.wav"))
    save_wav(build_step(3007, 1.05), os.path.join(out_dir, "step_1.wav"))
    save_wav(build_low_ammo(), os.path.join(out_dir, "low_ammo.wav"))
    save_wav(build_hit(), os.path.join(out_dir, "hit.wav"))
    save_wav(build_head(), os.path.join(out_dir, "head.wav"))
    save_wav(build_kill(), os.path.join(out_dir, "kill.wav"))
    save_wav(build_streak_up(), os.path.join(out_dir, "streak_up.wav"))
    save_wav(build_pierce_multi(), os.path.join(out_dir, "pierce_multi.wav"))
    print("Generated remaining 13 tactical & feedback WAVs in", out_dir)


if __name__ == "__main__":
    import sys
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
