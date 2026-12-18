from pathlib import Path
from functools import lru_cache
import base64, bz2, gzip, struct, math, sys, io

root = Path.home() / "2009scape/cache/runescape"


class Reader(io.BytesIO):
    def num(self, n=1, s=False):
        d = self.read(n)
        if len(d) != n:
            raise EOFError()
        return int.from_bytes(d, "big", signed=s)

    def u(self):
        return self.num(2)

    def smart(self):
        a = self.num()
        return a - 64 if a < 128 else a * 256 + self.num() - 49152


def group(idx, g):
    with (root / f"main_file_cache.idx{idx}").open("rb") as f:
        f.seek(g * 6)
        r = Reader(f.read(6))
        length = r.num(3)
        sector = r.num(3)
    data = bytearray()
    with (root / "main_file_cache.dat2").open("rb") as f:
        for n in range((length + 511) // 512):
            f.seek(520 * sector)
            h = Reader(f.read(8))
            if (h.u(), h.u()) != (g, n):
                raise ValueError((idx, g, n))
            sector = h.num(3)
            if h.num() != idx:
                raise ValueError(idx)
            data.extend(f.read(min(512, length - len(data))))
    r = Reader(data)
    t = r.num()
    l = r.num(4)
    if not t:
        return r.read(l)
    size = r.num(4)
    b = r.read(l)
    raw = bz2.decompress(b"BZh1" + b) if t == 1 else gzip.decompress(b)
    if len(raw) != size:
        raise ValueError(size)
    return raw


@lru_cache(None)
def table(idx):
    r = Reader(group(255, idx))
    v = r.num()
    if v >= 6:
        r.read(4)
    flags = r.num()
    n = r.u()

    def ids(n):
        i = 0
        out = []
        for _ in range(n):
            i += r.u()
            out.append(i)
        return out

    groups = ids(n)
    r.read(n * (8 + 4 * (flags & 1) + 64 * ((flags >> 1) & 1)))
    counts = [r.u() for _ in groups]
    return {g: ids(c) for g, c in zip(groups, counts)}


@lru_cache(16)
def unpack(idx, g):
    b = group(idx, g)
    keys = table(idx)[g]
    n = len(keys)
    if n == 1:
        return {keys[0]: b}
    count = b[-1]
    end = len(b) - 1 - 4 * n * count
    r = Reader(b[end:])
    out = {k: bytearray() for k in keys}
    p = 0
    for _ in range(count):
        size = 0
        for k in keys:
            size += r.num(4, True)
            out[k] += b[p : p + size]
            p += size
    if p != end:
        raise ValueError("invalid archive")
    return out


def file(idx, g, k):
    return unpack(idx, g)[k]


def mesh(mid):
    b = group(7, mid)
    v, f, nt, flags, priority, alpha, skins, tex, labels, dx, dy, dz, di, dt = (
        struct.unpack(">HH7B5H", b[-23:-2])
    )
    r = Reader(b)
    types = r.read(nt)
    mask = r.read(v)
    if flags & 1:
        r.read(f)
    codes = r.read(f)
    if priority == 255:
        r.read(f)
    if skins:
        r.read(f)
    bones = r.read(v)
    opacity = r.read(f) if alpha else bytes(f)
    indices = Reader(r.read(di))
    textures = [r.u() - 1 for _ in range(f)]
    maps = r.read(dt)
    colors = [r.u() for _ in range(f)]
    axes = [Reader(r.read(n)) for n in (dx, dy, dz)]
    verts = []
    p = [0] * 3
    for m in mask:
        for i in range(3):
            if m & (1 << i):
                p[i] += axes[i].smart()
        verts.append(tuple(p))
    faces = []
    last = 0
    for j, op in enumerate(codes):
        if op == 1:
            a = last + indices.smart()
            bb = a + indices.smart()
            last = bb
        elif op == 2:
            bb = c
        elif op == 3:
            a = c
        elif op == 4:
            a, bb = bb, a
        else:
            raise ValueError(op)
        c = last + indices.smart()
        last = c
        faces.append((a, bb, c, colors[j], textures[j], opacity[j]))
    return verts, bones, faces, types, maps, r.read()[:-23]


models = [24455, 24485, 24431, 24472, 24441, 24448]


def seq(i):
    r = Reader(file(20, i >> 7, i & 127))
    while (op := r.num()) != 1:
        if op in (5, 8, 9, 10, 11):
            r.num()
        elif op not in (4, 14, 15, 16):
            raise ValueError(op)
    n = r.u()
    ticks = [r.u() for _ in range(n)]
    ids = [r.u() for _ in ticks]
    return [(t, r.u(), j) for t, j in zip(ticks, ids)]


@lru_cache(None)
def base(i):
    r = Reader(group(1, i))
    n = r.num()
    kinds = r.read(n)
    r.read(3 * n)
    return [(k, list(r.read(s))) for k, s in zip(kinds, r.read(n))]


def frame(g, j):
    r = Reader(file(0, g, j))
    ops = base(r.u())
    pending = None
    for (k, groups), mask in zip(ops, r.read(r.num())):
        if k == 0:
            pending = groups
        if not mask:
            continue
        if k == 0:
            pending = None
        if k in (1, 2, 3) and pending is not None:
            yield 0, pending, [0] * 3
            pending = None
        vals = [
            r.smart() if mask & (1 << a) else (128 if k == 3 else 0) for a in range(3)
        ]
        if k == 2:
            vals = [((x & 255) * 8 + (x >> 8 & 7)) for x in vals]
        yield k, groups, vals


# Cache coordinates to s&box inches. The model faces negative Z.
scale = 0.34 * 125 / 128


def world(p):
    return (-p[2] * scale, p[0] * scale, -p[1] * scale)


def mean(points):
    return [sum(a) / len(a) for a in zip(*points)]


def pose(points, labels, centers, ops):
    # Track each group's pivot and two local axes alongside the native vertices.
    clouds = {b: [] for b in centers}
    for p, b in zip(points, labels):
        clouds[b].append(list(p))
    for b, c in centers.items():
        clouds[b] += [c[:], [c[0], c[1], c[2] - 1], [c[0], c[1] - 1, c[2]]]
    pivot = [0] * 3
    for kind, groups, values in ops:
        selected = [clouds[g] for g in groups if g in clouds]
        if kind == 0:
            verts = [p for cloud in selected for p in cloud[:-3]]
            pivot = [
                int(x) + d for x, d in zip(mean(verts) if verts else [0] * 3, values)
            ]
            continue
        if kind not in (1, 2, 3):
            continue
        rotations = []
        if kind == 2:
            for u, v, angle in (
                (0, 1, -values[2]),
                (1, 2, values[0]),
                (2, 0, values[1]),
            ):
                t = angle * math.tau / 2048
                rotations.append((u, v, math.cos(t), math.sin(t)))
        for cloud in selected:
            for p in cloud:
                if kind == 1:
                    for a in range(3):
                        p[a] += values[a]
                elif kind == 3:
                    for a in range(3):
                        p[a] = pivot[a] + (p[a] - pivot[a]) * values[a] / 128
                else:
                    for u, v, c, s in rotations:
                        x, y = p[u] - pivot[u], p[v] - pivot[v]
                        p[u] = pivot[u] + x * c - y * s
                        p[v] = pivot[v] + x * s + y * c
    for cloud in clouds.values():
        p, f, u = cloud[-3:]
        yield (
            *world(p),
            *world([a - b for a, b in zip(f, p)]),
            *world([a - b for a, b in zip(u, p)]),
        )


# Body parts are anchored on the animation pivots. Other skin groups follow
# their nearest articulated parent when the animated renderer goes limp.
parts = [
    (72, None, (), (6, 5, 4)),
    (73, 72, (74,), (6, 7, 5)),
    (55, 73, (56,), (5, 6, 5)),
    (10, 72, (7,), (4, 3, 4)),
    (6, 10, (4,), (2.6, 2.6, 4)),
    (3, 6, (2,), (4, 3, 2)),
    (19, 72, (17,), (4, 3, 4)),
    (16, 19, (15,), (2.6, 2.6, 4)),
    (14, 16, (13,), (4, 3, 2)),
    (51, 73, (48,), (2.5, 4, 2.5)),
    (47, 51, (45,), (2.5, 5, 2.5)),
    (67, 73, (66,), (2.5, 4, 2.5)),
    (64, 67, (63,), (2.5, 5, 2.5)),
]


def build(out):
    points = []
    labels = []
    faces = []
    for mid in models:
        v, b, f, *_ = mesh(mid)
        offset = len(points)
        points.extend(v)
        labels.extend(b)
        faces.extend(
            (a + offset, j + offset, k + offset, color)
            for a, j, k, color, tex, alpha in f
            if alpha < 255
        )

    def center(groups):
        return mean([p for p, g in zip(points, labels) if g in groups])

    rig = parts[:]
    for b in sorted(set(labels) - {a[0] for a in parts}):
        p = center([b])
        parent = min(parts, key=lambda a: math.dist(p, center([a[0]])))[0]
        rig.append((b, parent, (), (0, 0, 0)))
    centers = {b: center(ids or (b,)) for b, _, ids, _ in rig}
    order = list(centers)

    def write(fmt, *a):
        out.write(struct.pack("<" + fmt, *a))

    write("4s4i", b"GOB1", len(rig), len(parts), len(points), len(faces))
    for b, parent, _, half in rig:
        origin = world(centers[b])
        mid = world(center([b]))
        write(
            "i9f",
            -1 if parent is None else order.index(parent),
            *origin,
            *[x - y for x, y in zip(mid, origin)],
            *half,
        )
    for p, b in zip(points, labels):
        write("3fB", *world(p), order.index(b))
    import colorsys

    for a, b, c, hsl in faces:
        rgb = colorsys.hls_to_rgb(
            ((hsl >> 10) + 0.5) / 64, (hsl & 127) / 128, ((hsl >> 7 & 7) + 0.5) / 8
        )
        write("3H3B", a, b, c, *[round(x * 255) for x in rgb])
    for name, i in [
        ("idle", 6181),
        ("walk", 6180),
        ("attack", 6185),
        ("hurt", 6183),
        ("death", 6182),
    ]:
        frames = seq(i)
        if name == "death":
            if frames[-1][0] != 300:
                raise ValueError("unexpected death sequence")
            frames.pop()  # cache despawn, replace with physics
        write("H", len(frames))
        for t, g, j in frames:
            write("H", t)
            for row in pose(points, labels, centers, frame(g, j)):
                write("9f", *row)
        print(name, i, sum(t for t, g, j in frames) / 50)


# Revision 530 synthesized effects. These three records use one instrument,
# pitch modulation, two oscillators, no gate, delay line or filter.
def envelope(r):
    return r.num(), r.num(4), r.num(4), [(r.u(), r.u()) for _ in range(r.num())]


def steps(env, n):
    pts = env[3]
    phase = 0
    end = 0
    inc = 0
    for i in range(n):
        if i >= end:
            val = pts[phase][1] << 15
            phase = min(phase + 1, len(pts) - 1)
            end = pts[phase][0] * n // 65536
            if end > i:
                inc = int(((pts[phase][1] << 15) - val) / (end - i))
        yield val >> 15
        val += inc


def noise_table():
    seed = 0x5DEECE66D
    out = []
    for _ in range(32768):
        seed = (seed * 0x5DEECE66D + 11) & ((1 << 48) - 1)
        out.append(((seed >> 16) & 2) - 1)
    return out


noise = noise_table()


def wave(kind, phase, amp):
    if kind == 2:
        return int(math.sin((phase & 32767) * math.tau / 32768) * 16384) * amp >> 14
    if kind == 4:
        return noise[int(phase / 2607) & 32767] * amp
    raise ValueError(kind)


def sound(i):
    import wave as wav

    r = Reader(group(4, i))
    pitch = envelope(r)
    volume = envelope(r)
    mod = envelope(r)
    strength = envelope(r)
    if r.u() != 0:
        raise ValueError("unexpected envelopes")
    oscillators = []
    while vol := r.num():
        oscillators.append([vol, r.smart(), r.num(), 0])
    if r.u() != 256:
        raise ValueError("unexpected echo")
    duration = r.u()
    offset = r.u()
    if any(r.read()):
        raise ValueError("additional instruments")
    n = duration * 22050 // 1000
    ratio = n / duration
    samples = [0] * n
    phase = 0

    def rate(e, factor=1):
        return int((e[2] - e[1]) * 32.768 * factor / ratio), int(e[1] * 32.768 / ratio)

    delta, start = rate(mod)
    for o in oscillators:
        o.extend(rate(pitch, 2 ** (o[1] / 120)))
    for j, (freq, amp, m, s) in enumerate(
        zip(*(steps(e, n) for e in (pitch, volume, mod, strength)))
    ):
        freq += wave(mod[0], phase, s) >> 1
        phase += (m * delta >> 16) + start
        for o in oscillators:
            index = j + int(o[2] * ratio)
            if index < n:
                samples[index] += wave(
                    pitch[0], o[3], amp * ((o[0] << 14) // 100) >> 15
                )
                o[3] += (freq * o[4] >> 16) + o[5]
    pcm = bytes(max(0, min(255, (x >> 8) + 128)) for x in samples)
    stream = io.BytesIO()
    with wav.open(stream, "wb") as f:
        f.setparams((1, 1, 22050, 0, "NONE", ""))
        f.writeframes(bytes([128]) * (offset * 22050 // 1000) + pcm)
    print("sound", i, duration, offset, len(pcm))
    return stream.getvalue()


if __name__ == "__main__":
    if len(sys.argv) > 1:
        root = Path(sys.argv[1])
    npc = file(18, 1769 >> 7, 1769 & 127)
    if b"Goblin\0\1\6" + struct.pack(">6H", *models) not in npc or not file(
        2, 32, 86
    ).startswith(bytes.fromhex("0118251824")):
        raise ValueError("Expected revision 530 NPC 1769 and base animation set 86")
    # Installed mounts cannot read arbitrary loose files from their Assets folder.
    # Embed only the prepared NPC in the private local assembly.
    data = io.BytesIO()
    build(data)
    resources = {
        "goblin": data.getvalue(),
        "attack": sound(469),
        "hurt": sound(472),
        "death": sound(471),
    }
    source = [
        "// Generated locally by Prepare.py. Do not distribute.",
        "namespace RuneScape;",
        "public sealed partial class RuneScapeMount",
        "{",
        "    static partial void ReadLocal(string name, ref byte[] bytes)",
        "    {",
        "        switch (name)",
        "        {",
    ]
    for name, raw in resources.items():
        encoded = base64.b64encode(raw).decode("ascii")
        source.append(
            f'            case "{name}": bytes = System.Convert.FromBase64String("{encoded}"); break;'
        )
    source.extend(["        }", "    }", "}", ""])
    path = Path(__file__).resolve().parent / "Code/PrivateCache.cs"
    path.write_text("\n".join(source), encoding="utf8")
