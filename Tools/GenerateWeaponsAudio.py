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
        elif mode == "ls":
            A = 10.0 ** (gain_db / 40.0)
            sq = 2.0 * math.sqrt(A) * alpha
            b0 = A * ((A + 1) - (A - 1) * cos_w0 + sq)
            b1 = 2 * A * ((A - 1) - (A + 1) * cos_w0)
            b2 = A * ((A + 1) - (A - 1) * cos_w0 - sq)
            a0 = (A + 1) + (A - 1) * cos_w0 + sq
            a1 = -2 * ((A - 1) + (A + 1) * cos_w0)
            a2 = (A + 1) + (A - 1) * cos_w0 - sq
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


def comb_damped(buf, delay_ms, fb=0.45, damp=0.35):
    d = max(4, int(delay_ms * 0.001 * SR))
    n = len(buf)
    out = [0.0] * n
    lp = 0.0
    for i in range(n):
        delayed = out[i - d] if i >= d else 0.0
        lp = lp * damp + delayed * (1.0 - damp)
        out[i] = buf[i] + lp * fb
    return out


def outdoor_fdn_tail(buf, decay_fb=0.62, damp=0.58, wet=0.38, slap_wet=0.28):
    """Outdoor canyon / courtyard slapback echoes + 4-channel Hadamard FDN thunder tail."""
    n = len(buf)
    slaps = [
        (0.029, 0.36), (0.047, -0.30), (0.071, 0.25),
        (0.103, -0.20), (0.142, 0.16), (0.188, -0.12),
    ]
    slap = [0.0] * n
    for t_s, g in slaps:
        d = int(t_s * SR)
        for i in range(d, n):
            slap[i] += buf[i - d] * g
    slap = Biquad("lp", 2600.0, 0.707).process(slap)
    slap = Biquad("hp", 110.0, 0.707).process(slap)

    delays = [int(0.0313 * SR), int(0.0437 * SR), int(0.0589 * SR), int(0.0731 * SR)]
    lines = [[0.0] * d for d in delays]
    ptrs = [0, 0, 0, 0]
    lps = [0.0, 0.0, 0.0, 0.0]
    fdn_out = [0.0] * n

    feed = Biquad("lp", 3200.0, 0.707).process(buf)
    feed = Biquad("hp", 65.0, 0.707).process(feed)
    g = decay_fb * 0.5

    for i in range(n):
        x = feed[i] * 0.55
        r0 = lines[0][ptrs[0]]
        r1 = lines[1][ptrs[1]]
        r2 = lines[2][ptrs[2]]
        r3 = lines[3][ptrs[3]]

        lps[0] = lps[0] * damp + r0 * (1.0 - damp)
        lps[1] = lps[1] * damp + r1 * (1.0 - damp)
        lps[2] = lps[2] * damp + r2 * (1.0 - damp)
        lps[3] = lps[3] * damp + r3 * (1.0 - damp)
        a, b, c, d_v = lps[0], lps[1], lps[2], lps[3]

        lines[0][ptrs[0]] = x + (a + b + c + d_v) * g
        lines[1][ptrs[1]] = x + (a - b + c - d_v) * g
        lines[2][ptrs[2]] = x + (a + b - c - d_v) * g
        lines[3][ptrs[3]] = x + (a - b - c + d_v) * g

        for k in range(4):
            ptrs[k] += 1
            if ptrs[k] >= delays[k]:
                ptrs[k] = 0

        fdn_out[i] = (a + b + c + d_v) * 0.35

    fdn_out = Biquad("lp", 1800.0, 0.707).process(fdn_out)
    fdn_out = Biquad("hp", 55.0, 0.707).process(fdn_out)

    return [buf[i] + slap[i] * slap_wet + fdn_out[i] * wet for i in range(n)]


def mix_into(dst, src, start_sec, gain=1.0):
    i0 = int(start_sec * SR)
    n_dst = len(dst)
    for i, s in enumerate(src):
        idx = i0 + i
        if 0 <= idx < n_dst:
            dst[idx] += s * gain


def mech_punch(rng, brightness=1.0, weight=1.0, cavity_ms=0.65):
    n = int(0.055 * SR)
    exc = [0.0] * n
    exc[0] = 1.0
    exc[1] = -0.8
    for i in range(2, int(0.0025 * SR)):
        exc[i] = rng.uniform(-1.0, 1.0) * math.exp(-i / (0.0006 * SR))
    c = comb_damped(exc, cavity_ms / brightness, fb=0.52, damp=0.30)
    c = Biquad("bp", 2600.0 * brightness, 2.2).process(c)
    return [c[i] * math.exp(-i / (0.012 * SR)) * weight for i in range(n)]


def build_gunshot(
    seed,
    dur,
    sub_hz=72.0,
    sub_tau=0.075,
    sub_gain=1.2,
    punch_hz=210.0,
    punch_tau=0.042,
    punch_gain=1.1,
    bark_hz=1250.0,
    bark_tau=0.024,
    bark_gain=1.0,
    crack_gain=1.15,
    crack_hp=2400.0,
    bore_ms=1.6,
    bore_fb=0.35,
    mech_gain=0.45,
    mech_bright=1.0,
    tail_fb=0.62,
    tail_damp=0.58,
    tail_wet=0.36,
    slap_wet=0.26,
    blast_drive=2.8,
    final_drive=1.65,
    sub_thump_hz=58.0,
    sub_thump_gain=0.75,
):
    rng = random.Random(seed)
    n = int(dur * SR)

    crack_raw = [0.0] * n
    nw_len = int(0.0014 * SR)
    for i in range(min(nw_len, n)):
        u = i / max(1, nw_len - 1)
        crack_raw[i] = (1.0 - 2.0 * u) * 1.4 + rng.uniform(-0.8, 0.8)
    for i in range(nw_len, min(int(0.014 * SR), n)):
        t = (i - nw_len) / SR
        crack_raw[i] = rng.uniform(-1.0, 1.0) * math.exp(-t / 0.0028)
    crack = Biquad("hp", crack_hp, 0.707).process(crack_raw)
    crack = [math.tanh(x * 3.2) * crack_gain for x in crack]

    raw_sub = [0.0] * n
    raw_punch = [0.0] * n
    raw_bark = [0.0] * n
    blast_n = min(n, int(max(sub_tau, punch_tau) * 6.5 * SR))
    for i in range(blast_n):
        t = i / SR
        atk = min(1.0, t / 0.0008)
        raw_sub[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / sub_tau)
        raw_punch[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / punch_tau)
        raw_bark[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / bark_tau)

    b_sub = Biquad("bp", sub_hz, 1.15).process(raw_sub)
    b_punch = Biquad("bp", punch_hz, 1.35).process(raw_punch)
    b_bark = Biquad("bp", bark_hz, 1.10).process(raw_bark)

    bore_in = [b_punch[i] * punch_gain + b_bark[i] * bark_gain for i in range(n)]
    if bore_fb > 0.01:
        bore_in = comb_damped(bore_in, bore_ms, fb=bore_fb, damp=0.42)

    thump = [0.0] * n
    th_len = min(n, int(0.065 * SR))
    phase = 0.0
    for i in range(th_len):
        t = i / SR
        f_inst = sub_thump_hz * (1.0 + 1.3 * math.exp(-t / 0.007))
        phase += 2.0 * math.pi * f_inst / SR
        env = min(1.0, t / 0.0012) * math.exp(-t / 0.022)
        thump[i] = math.sin(phase) * env * sub_thump_gain

    core = [0.0] * n
    for i in range(n):
        x = crack[i] + b_sub[i] * sub_gain * 2.2 + bore_in[i] * 1.4 + thump[i]
        core[i] = math.tanh(x * blast_drive + 0.12 * x * x)

    mix_into(core, mech_punch(rng, brightness=mech_bright, weight=1.0), 0.003, mech_gain)

    out = outdoor_fdn_tail(core, decay_fb=tail_fb, damp=tail_damp, wet=tail_wet, slap_wet=slap_wet)
    out = Biquad("hp", 34.0, 0.707).process(out)
    out = Biquad("ls", 120.0, 0.707, 2.5).process(out)
    out = Biquad("lp", 13500.0, 0.707).process(out)

    peak = max((abs(x) for x in out), default=1e-6)
    norm = final_drive / max(peak, 1e-6)
    sat = [math.tanh(x * norm) for x in out]
    sat_peak = max((abs(x) for x in sat), default=1.0)
    scale = 0.92 / sat_peak

    fade_n = min(n // 4, int(0.045 * SR))
    for i in range(fade_n):
        idx = n - 1 - i
        if idx >= 0:
            sat[idx] *= (i / fade_n) ** 1.4

    return [x * scale for x in sat]


def build_nade_boom():
    rng = random.Random(2026122599)
    dur = 1.35
    n = int(dur * SR)

    crack = [0.0] * n
    for i in range(int(0.008 * SR)):
        t = i / SR
        crack[i] = rng.uniform(-1.0, 1.0) * math.exp(-t / 0.0018)
    crack = Biquad("hp", 1400.0, 0.707).process(crack)

    r_sub = [0.0] * n
    r_mid = [0.0] * n
    r_hi = [0.0] * n
    for i in range(int(0.95 * SR)):
        t = i / SR
        atk = min(1.0, t / 0.0025)
        r_sub[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / 0.21)
        r_mid[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / 0.13)
        r_hi[i] = rng.uniform(-1.0, 1.0) * atk * math.exp(-t / 0.055)

    b_sub = Biquad("bp", 48.0, 1.05).process(r_sub)
    b_mid = Biquad("bp", 135.0, 1.15).process(r_mid)
    b_hi = Biquad("bp", 680.0, 1.0).process(r_hi)

    thump = [0.0] * n
    ph = 0.0
    for i in range(int(0.14 * SR)):
        t = i / SR
        f = 42.0 * (1.0 + 1.5 * math.exp(-t / 0.014))
        ph += 2.0 * math.pi * f / SR
        thump[i] = math.sin(ph) * min(1.0, t / 0.002) * math.exp(-t / 0.048)

    core = [0.0] * n
    for i in range(n):
        x = crack[i] * 1.3 + b_sub[i] * 3.8 + b_mid[i] * 2.4 + b_hi[i] * 1.4 + thump[i] * 0.95
        core[i] = math.tanh(x * 2.6)

    for _ in range(28):
        t0 = rng.uniform(0.09, 0.62)
        g = rng.uniform(0.06, 0.22) * math.exp(-(t0 - 0.09) / 0.28)
        br = rng.uniform(0.75, 1.65)
        mix_into(core, mech_punch(rng, brightness=br, weight=0.6, cavity_ms=rng.uniform(0.45, 0.95)), t0, g)

    out = outdoor_fdn_tail(core, decay_fb=0.76, damp=0.68, wet=0.48, slap_wet=0.32)
    out = Biquad("hp", 30.0, 0.707).process(out)
    out = Biquad("ls", 100.0, 0.707, 3.0).process(out)

    peak = max((abs(x) for x in out), default=1e-6)
    sat = [math.tanh(x * (1.7 / peak)) for x in out]
    sp = max((abs(x) for x in sat), default=1.0)
    fade_n = int(0.08 * SR)
    for i in range(fade_n):
        idx = n - 1 - i
        if idx >= 0:
            sat[idx] *= (i / fade_n) ** 1.5
    return [x * (0.93 / sp) for x in sat]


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


def main(out_dir):
    save_wav(build_gunshot(
        seed=1001, dur=0.42,
        sub_hz=85, sub_tau=0.052, sub_gain=1.15,
        punch_hz=235, punch_tau=0.032, punch_gain=1.25,
        bark_hz=1450, bark_tau=0.020, bark_gain=1.15,
        crack_gain=1.25, crack_hp=2600,
        bore_ms=1.25, bore_fb=0.32,
        mech_gain=0.50, mech_bright=1.10,
        tail_fb=0.52, tail_damp=0.55, tail_wet=0.30, slap_wet=0.26,
        blast_drive=2.9, final_drive=1.65,
        sub_thump_hz=68, sub_thump_gain=0.72,
    ), os.path.join(out_dir, "shot_0.wav"))

    save_wav(build_gunshot(
        seed=1002, dur=0.62,
        sub_hz=62, sub_tau=0.095, sub_gain=1.65,
        punch_hz=170, punch_tau=0.058, punch_gain=1.45,
        bark_hz=920, bark_tau=0.034, bark_gain=1.10,
        crack_gain=1.05, crack_hp=1900,
        bore_ms=2.35, bore_fb=0.42,
        mech_gain=0.42, mech_bright=0.82,
        tail_fb=0.66, tail_damp=0.62, tail_wet=0.42, slap_wet=0.32,
        blast_drive=3.2, final_drive=1.75,
        sub_thump_hz=52, sub_thump_gain=1.05,
    ), os.path.join(out_dir, "shot_1.wav"))

    save_wav(build_gunshot(
        seed=1003, dur=0.25,
        sub_hz=115, sub_tau=0.030, sub_gain=0.85,
        punch_hz=310, punch_tau=0.020, punch_gain=1.15,
        bark_hz=1850, bark_tau=0.014, bark_gain=1.20,
        crack_gain=1.30, crack_hp=3000,
        bore_ms=0.92, bore_fb=0.28,
        mech_gain=0.60, mech_bright=1.30,
        tail_fb=0.38, tail_damp=0.48, tail_wet=0.22, slap_wet=0.18,
        blast_drive=2.6, final_drive=1.55,
        sub_thump_hz=92, sub_thump_gain=0.52,
    ), os.path.join(out_dir, "shot_2.wav"))

    save_wav(build_gunshot(
        seed=1004, dur=0.52,
        sub_hz=74, sub_tau=0.068, sub_gain=1.30,
        punch_hz=205, punch_tau=0.040, punch_gain=1.30,
        bark_hz=1320, bark_tau=0.025, bark_gain=1.25,
        crack_gain=1.40, crack_hp=2500,
        bore_ms=1.55, bore_fb=0.38,
        mech_gain=0.52, mech_bright=1.05,
        tail_fb=0.60, tail_damp=0.58, tail_wet=0.36, slap_wet=0.30,
        blast_drive=3.1, final_drive=1.70,
        sub_thump_hz=60, sub_thump_gain=0.85,
    ), os.path.join(out_dir, "shot_3.wav"))

    save_wav(build_gunshot(
        seed=1005, dur=1.25,
        sub_hz=54, sub_tau=0.135, sub_gain=1.85,
        punch_hz=155, punch_tau=0.072, punch_gain=1.55,
        bark_hz=1180, bark_tau=0.038, bark_gain=1.35,
        crack_gain=1.65, crack_hp=2200,
        bore_ms=2.15, bore_fb=0.46,
        mech_gain=0.65, mech_bright=0.90,
        tail_fb=0.78, tail_damp=0.66, tail_wet=0.54, slap_wet=0.40,
        blast_drive=3.5, final_drive=1.85,
        sub_thump_hz=46, sub_thump_gain=1.20,
    ), os.path.join(out_dir, "shot_4.wav"))

    save_wav(build_gunshot(
        seed=1006, dur=0.28,
        sub_hz=105, sub_tau=0.032, sub_gain=0.88,
        punch_hz=285, punch_tau=0.022, punch_gain=1.18,
        bark_hz=1750, bark_tau=0.016, bark_gain=1.22,
        crack_gain=1.38, crack_hp=2800,
        bore_ms=1.05, bore_fb=0.30,
        mech_gain=0.58, mech_bright=1.28,
        tail_fb=0.42, tail_damp=0.52, tail_wet=0.24, slap_wet=0.22,
        blast_drive=2.7, final_drive=1.60,
        sub_thump_hz=82, sub_thump_gain=0.58,
    ), os.path.join(out_dir, "shot_5.wav"))

    save_wav(build_nade_boom(), os.path.join(out_dir, "nade_boom.wav"))
    print("Generated shot_0..5 + nade_boom in", out_dir)


if __name__ == "__main__":
    import sys
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
