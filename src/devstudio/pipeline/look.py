"""Numbers about a picture of a scene, so that the judgement of an agent does not stand alone. Plain Python: reads the PNG files that Unreal writes.

The limits come from a few scenes that a person saw and accepted, and from their earlier versions that looked flat. They are notes for the artist and the critic, never a score."""
from __future__ import annotations

import struct
import zlib
from itertools import accumulate
from pathlib import Path
from typing import Any

CELL = 16


def _rows(f: Path) -> tuple[int, int, list[bytes]]:
    """Width, bytes per pixel and the rows of an 8 bit PNG without interlacing."""
    raw, at, data, head = f.read_bytes(), 8, [], None
    if raw[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("not a PNG")
    while at + 8 <= len(raw):
        n, kind = struct.unpack(">I4s", raw[at:at + 8])
        if kind == b"IHDR":
            head = struct.unpack(">IIBBBBB", raw[at + 8:at + 21])
        elif kind == b"IDAT":
            data.append(raw[at + 8:at + 8 + n])
        at += n + 12
    if not head or head[2] != 8 or head[3] not in (2, 6) or head[6] or head[0] * head[1] > 9_000_000:
        raise ValueError("a kind of PNG that is not read here")
    w, h, b = head[0], head[1], 3 if head[3] == 2 else 4
    flat, size, up, rows = zlib.decompress(b"".join(data)), w * b, bytes(w * b), []
    if len(flat) != h * (size + 1):
        raise ValueError("a PNG that ends early")
    for y in range(h):
        kind, line = flat[y * (size + 1)], flat[y * (size + 1) + 1:(y + 1) * (size + 1)]
        if kind == 1:
            out = bytearray(size)
            for c in range(b):
                out[c::b] = bytes(accumulate(line[c::b], lambda p, q: (p + q) & 255))
            line = bytes(out)
        elif kind == 2:
            line = bytes((p + q) & 255 for p, q in zip(line, up))
        elif kind in (3, 4):
            out = bytearray(line)
            for i in range(size):
                a, u = out[i - b] if i >= b else 0, up[i]
                if kind == 3:
                    out[i] = (out[i] + (a + u) // 2) & 255
                else:
                    c = up[i - b] if i >= b else 0
                    x, z, v = abs(u - c), abs(a - c), abs(a + u - 2 * c)
                    out[i] = (out[i] + (a if x <= z and x <= v else u if z <= v else c)) & 255
            line = bytes(out)
        rows.append(line)
        up = line
    return w, b, rows


def cells(f: Path) -> list[tuple[float, float, float]]:
    """Mean colour, 0 to 1, of small squares of the picture (every fourth pixel is read)."""
    w, b, rows = _rows(f)
    out = []
    for y in range(0, len(rows) - CELL + 1, CELL):
        some = rows[y:y + CELL:4]
        for x in range(0, w - CELL + 1, CELL):
            out.append(tuple(sum(sum(r[x * b + c:(x + CELL) * b:4 * b]) for r in some) / (len(some) * 4 * 255) for c in range(3)))
    return out


def measure(m: list[tuple[float, float, float]]) -> dict[str, float]:
    light = sorted((.2126 * r + .7152 * g + .0722 * b, r - b) for r, g, b in m)
    n, warm = len(light), sorted(w for _, w in light)
    top = light[-max(1, n // 50):]
    return {"darkest": round(light[n // 50][0], 3), "middle": round(light[n // 2][0], 3), "brightest": round(light[-max(1, n // 50)][0], 3), "black_share": round(sum(v < .03 for v, _ in light) / n, 3), "burnt_share": round(sum(v > .97 for v, _ in light) / n, 3),
            "warmth_of_the_brightest": round(sum(w for _, w in top) / len(top) - warm[n // 2], 3)}


def judge(pictures: dict[str, str], first: str) -> dict[str, Any]:
    """Numbers of every picture that can be read, and in words what they say."""
    numbers, seen, notes = {}, {}, []
    for n, f in pictures.items():
        try:
            seen[n] = cells(Path(f))
            numbers[n] = measure(seen[n])
        except (OSError, ValueError, zlib.error, struct.error, IndexError):
            continue
    for n, v in numbers.items():
        if v["darkest"] > .16:
            notes.append(f"{n}: nothing is dark (darkest {v['darkest']}): fog or fill light washes the picture out and depth is lost")
        if v["black_share"] > .3:
            notes.append(f"{n}: {v['black_share']:.0%} of the picture is black")
        if v["burnt_share"] > .04:
            notes.append(f"{n}: {v['burnt_share']:.0%} of the picture is burnt out")
        if v["brightest"] - v["darkest"] < .3:
            notes.append(f"{n}: dark and bright are close together ({v['darkest']} to {v['brightest']}): flat light")
    if (v := numbers.get(first)) and v["warmth_of_the_brightest"] < .02:
        notes.append(f"{first}: the brightest place is no warmer than the rest: nothing pulls the eye")
    if first in numbers and f"{first}_later" in numbers:
        a, b = seen[first], seen[f"{first}_later"]
        if len(a) == len(b) and sum(max(abs(x - y) for x, y in zip(p, q)) > .004 for p, q in zip(a, b)) / len(a) < .02:
            notes.append(f"{first}: almost nothing moved between two pictures some seconds apart")
    return {"numbers": numbers, "notes": notes}
