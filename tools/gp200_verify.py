#!/usr/bin/env python3
"""Read-only checks for GP-200 (Goaltoday Custom 0.8.4) tone files.

Usage:  python3 -I gp200_verify.py <file-or-folder> [...]

Never executes the inspected files: WAV files are parsed as RIFF bytes and
.nam files as JSON. Standard library only.

NAM rule ported from GP200_Custom_0.8.4_R1.html (Goaltoday/GP-200-FIRMWARE-MODS,
commit dd3daec): validateLite() / validate().
"""
import json
import math
import os
import struct
import sys

LEAKY = {"type": "LeakyReLU", "negative_slope": 0.01}
OFF = {"active": False, "shift": True, "groups": 1}
A2_LITE_CONFIG = {"layers": [{
    "input_size": 1, "condition_size": 1,
    "head": {"out_channels": 1, "kernel_size": 16, "bias": True},
    "channels": 3,
    "kernel_sizes": [6] * 14 + [15, 15] + [6] * 7,
    "dilations": [1, 3, 7, 17, 41, 101, 239, 1, 3, 7, 17, 41, 101, 239, 1, 13,
                  1, 3, 7, 17, 41, 101, 239],
    "activation": [LEAKY] * 23,
    "bottleneck": 3,
    "head1x1": {"active": False, "out_channels": 1, "groups": 1},
    "layer1x1": {"active": True, "groups": 1},
    "groups_input": 1, "groups_input_mixin": 1,
    "conv_pre_film": OFF, "conv_post_film": OFF,
    "input_mixin_pre_film": OFF, "input_mixin_post_film": OFF,
    "activation_pre_film": OFF, "activation_post_film": OFF,
    "layer1x1_post_film": OFF, "head1x1_post_film": OFF,
    "gating_mode": ["none"] * 23,
    "secondary_activation": [None] * 23,
    "slimmable": None,
}], "head": None}


class Reject(Exception):
    pass


def ensure(ok, msg):
    if not ok:
        raise Reject(msg)


def kind(v):
    if v is None:
        return "null"
    if isinstance(v, bool):
        return "bool"
    if isinstance(v, (int, float)):
        return "number"
    if isinstance(v, str):
        return "string"
    if isinstance(v, list):
        return "array"
    if isinstance(v, dict):
        return "object"
    return "other"


def js_equal(a, b):
    """Port of equal(): deep structural equality with JS typeof semantics."""
    ka, kb = kind(a), kind(b)
    if ka != kb:
        return False
    if ka == "array":
        # JS: Object.keys of arrays are the indices.
        return len(a) == len(b) and all(js_equal(x, y) for x, y in zip(a, b))
    if ka == "object":
        return sorted(a) == sorted(b) and all(js_equal(a[k], b[k]) for k in a)
    return a == b


def f32(v, label):
    ensure(kind(v) == "number" and math.isfinite(v), f"{label}: finite number required")
    try:
        return struct.unpack("<f", struct.pack("<f", v))[0]
    except OverflowError:
        raise Reject(f"{label}: out of float32 range")


def validate_lite(m):
    ensure(kind(m) == "object", "not a NAM object")
    ensure(m.get("architecture") == "WaveNet", "architecture is not WaveNet")
    sr = m.get("sample_rate")
    ensure(kind(sr) == "number" and sr == 48000, f"sample_rate {sr!r} != 48000")
    ensure(kind(m.get("config")) == "object", "config missing")
    cfg = dict(m["config"])
    scale = f32(cfg.pop("head_scale", None), "head_scale")
    ensure(js_equal(cfg, A2_LITE_CONFIG), "config differs from A2-Lite")
    ensure(scale > 0, "head_scale not positive")
    w = m.get("weights")
    ensure(kind(w) == "array", "weights missing")
    ensure(len(w) == 1871, f"{len(w)} weights != 1871")
    w = [f32(v, f"weight {i}") for i, v in enumerate(w)]
    ensure(w[1870] > 0 and abs(scale - w[1870]) <= 1e-6 * max(abs(scale), abs(w[1870])),
           "head_scale does not match last weight")
    return True


def check_nam(path):
    info = {"file": path}
    try:
        with open(path, "rb") as fh:
            m = json.loads(fh.read().decode("utf-8"))
    except Exception as exc:  # noqa: BLE001 - report any parse failure
        info.update(verdict="REJECT", reason=f"not valid JSON: {exc}")
        return info
    if kind(m) != "object":
        info.update(verdict="REJECT", reason="not a NAM object")
        return info
    info["architecture"] = m.get("architecture")
    info["sample_rate"] = m.get("sample_rate")
    info["version"] = m.get("version")
    try:
        if m.get("architecture") == "SlimmableContainer":
            subs = (m.get("config") or {}).get("submodels")
            ensure(kind(subs) == "array", "container has no submodels")
            subinfo, ok = [], []
            for idx, s in enumerate(subs):
                sm = s.get("model") if kind(s) == "object" else None
                d = {"index": idx,
                     "architecture": (sm or {}).get("architecture") if kind(sm) == "object" else None,
                     "sample_rate": (sm or {}).get("sample_rate") if kind(sm) == "object" else None,
                     "weights": len(sm.get("weights", [])) if kind(sm) == "object" and kind(sm.get("weights")) == "array" else None}
                try:
                    validate_lite(sm)
                    ok.append(idx)
                    d["a2_lite_ok"] = True
                except Reject as exc:
                    d["a2_lite_ok"] = False
                    d["why"] = str(exc)
                subinfo.append(d)
            info["submodels"] = subinfo
            ensure(len(ok) == 1, "more than one compatible Lite submodel" if ok
                   else "no compatible 48 kHz A2-Lite submodel")
            info.update(verdict="ACCEPT", reason=f"SlimmableContainer, A2-Lite submodel #{ok[0]}")
        else:
            w = m.get("weights")
            info["weights"] = len(w) if kind(w) == "array" else None
            validate_lite(m)
            info.update(verdict="ACCEPT", reason="plain WaveNet A2-Lite, 48 kHz, 1871 weights")
    except Reject as exc:
        info.update(verdict="REJECT", reason=str(exc))
    return info


def read_wav(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if len(data) < 12 or data[:4] not in (b"RIFF", b"RF64") or data[8:12] != b"WAVE":
        raise ValueError("not a RIFF/WAVE file")
    pos, fmt, pcm = 12, None, None
    while pos + 8 <= len(data):
        cid = data[pos:pos + 4]
        size = struct.unpack("<I", data[pos + 4:pos + 8])[0]
        body = data[pos + 8:pos + 8 + size]
        if cid == b"fmt ":
            fmt = body
        elif cid == b"data":
            pcm = body
        pos += 8 + size + (size & 1)
    if fmt is None or pcm is None:
        raise ValueError("missing fmt or data chunk")
    tag, ch, sr, _br, align, bits = struct.unpack("<HHIIHH", fmt[:16])
    if tag == 0xFFFE and len(fmt) >= 26:
        tag = struct.unpack("<H", fmt[24:26])[0]
    if ch == 0 or align == 0:
        raise ValueError("invalid fmt chunk")
    frames = len(pcm) // align
    width = bits // 8
    left = []
    for i in range(frames):
        off = i * align
        raw = pcm[off:off + width]
        if tag == 3 and bits == 32:
            v = struct.unpack("<f", raw)[0]
        elif tag == 3 and bits == 64:
            v = struct.unpack("<d", raw)[0]
        elif tag == 1 and bits == 8:
            v = (raw[0] - 128) / 128.0
        elif tag == 1 and bits in (16, 24, 32):
            v = int.from_bytes(raw, "little", signed=True) / float(1 << (bits - 1))
        else:
            raise ValueError(f"unsupported format tag {tag} / {bits} bit")
        left.append(v)
    fmtname = {1: "PCM int", 3: "IEEE float"}.get(tag, f"tag {tag}")
    return ch, sr, bits, fmtname, frames, left


def check_ir(path):
    info = {"file": path}
    try:
        ch, sr, bits, fmtname, frames, left = read_wav(path)
    except Exception as exc:  # noqa: BLE001
        info.update(verdict="INVALID", reason=str(exc))
        return info
    keep = int(round(1024 * sr / 44100.0))  # samples at source rate kept after SRC to 44.1k
    total = sum(v * v for v in left) or 1e-30
    head = sum(v * v for v in left[:keep])
    peak = max(range(len(left)), key=lambda i: abs(left[i])) if left else 0
    name = os.path.basename(path).lower()
    mpt = any(t in name for t in ("mpt", "min phase", "minphase", "minimum", "min_phase", "-mp", "_mp"))
    info.update(channels=ch, sample_rate=sr, bits=bits, format=fmtname, samples=frames,
                ms=round(frames * 1000.0 / sr, 2) if sr else None,
                energy_in_first_1024_at_44k1=round(head / total, 4),
                peak_sample=peak, mpt_in_name=mpt)
    notes = []
    if ch != 1:
        notes.append("stereo: GP-200 uses left channel")
    if sr not in (44100, 48000):
        notes.append(f"{sr} Hz will be resampled")
    if frames > keep:
        notes.append(f"truncated to 1024 samples at 44.1k ({head / total:.1%} energy kept)")
    usable = head / total >= 0.95 and peak < keep // 4
    info.update(verdict="USABLE" if usable else "CHECK", notes=notes)
    return info


def walk(targets):
    for t in targets:
        if os.path.isdir(t):
            for root, _dirs, files in os.walk(t):
                for f in sorted(files):
                    yield os.path.join(root, f)
        else:
            yield t


def main(argv):
    results = []
    for p in walk(argv):
        low = p.lower()
        if low.endswith(".nam"):
            results.append(check_nam(p))
        elif low.endswith(".wav"):
            results.append(check_ir(p))
    json.dump(results, sys.stdout, ensure_ascii=False, indent=1)
    print()
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
