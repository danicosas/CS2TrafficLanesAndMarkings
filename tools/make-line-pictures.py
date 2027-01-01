# Draws TLM's own line, crosswalk, fill and symbol pictures into src/TrafficLanesMarkings/Pictures: python tools/make-line-pictures.py
#
# Needs nothing but Python 3, and takes about a minute. The game stretches a picture over one
# tile of paint; the tile sizes in metres are in Systems/Prefabs/LineMeshSystem.cs (lines, crosswalks) and
# FillSurfaces.cs (fills), both called kRecipes, and must fit the sizes used here.
# Left to right in a line picture is across the line, top to bottom is along it. A fill picture
# repeats in both directions, so its edges must fit each other, and so do the pictures of raised islands,
# whose sizes in metres are in Systems/Emission/IslandMaterials.cs. A symbol picture is one letter, digit,
# bicycle or arrow as the driver sees it, its top is ahead; the names and sizes are in SymbolPictures.cs
# and Geometry/RoadSymbolLayout.cs. A lens picture covers one lamp of a traffic light, as the driver sees
# it; Systems/TrafficLights/SignalArrowRenderSystem.cs draws it.

import math
import os
import random
import struct
import zlib

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'TrafficLanesMarkings', 'Pictures')

# Flat road paint, sRGB.
WHITE = (170, 167, 165)
YELLOW = (192, 149, 68)
BLUE = (56, 100, 138)

# Lines and ticks: 256 pixels per metre, the paint in the middle of a tile 1 m wide.
TILE = 256
LINE = (115, 141)   # 10 cm: the width of every line, and of a tick's stroke
TICK = (77, 180)    # 40 cm: the length of a tick's stroke

# Curb: a tile 0.625 m wide and 3.18 m long, a band of three stones with a dark, fading rim.
CURB_W, CURB_H = 128, 512
STONE = (44, 86)
RIM_ALPHA = (190, 160, 125, 90, 50, 15)     # from the stone outwards, a pixel each
STONE_FACE, STONE_EDGE, STONE_JOINT = (103, 101, 98), (108, 106, 103), (88, 86, 83)

# Crosswalks: a picture 2 m wide, the width of the game's crosswalk lane; the walking direction is
# top to bottom, the bars lie along the traffic. A thin rim at both sides stays free of paint.
CROSSING_W, CROSSING_RIM = 2 * TILE, 2
CROSSING_BAR = (64, 192)    # one bar in a metre: 50 cm of paint, 50 cm of road
CROSSING_LINE = 38          # 15 cm: the lines along the edges of a ladder and of parallel lines
CROSSING_ROW = 218          # 85 cm: a row of a double zebra, so 30 cm between the two
STUD, STUD_GAP = 26, 38     # studs of 10 cm, one every 50 cm, 15 cm away from the bars

# Fills. Widths of paint are measured along a row of pixels; the stripes run at 45 degrees.
BIKE_GREEN = (62, 91, 72)
BUS_RED = (116, 82, 79)
DENSE_TILE, DENSE_STRIPE = 256, 120     # one stripe in 0.854 m: 28 cm of paint
SPARSE_TILE, SPARSE_STRIPE = 512, 170   # one stripe in 2.56 m: 60 cm of paint
BOX_TILE, BOX_LINE = 512, 31            # a crossing in 2.778 m: lines of 12 cm

# Asphalt: a tile 2.54 m wide of irregular grain, so a pixel is 2.5 mm.
ASPHALT_TILE = 1024
ASPHALT_GREY, ASPHALT_SPREAD = 76, 11
ASPHALT_RELIEF = 38                     # spread of the relief picture's slopes

# Raised islands. The kerb: a tile of 1 m, one stone as long as that, the joint at its left edge. The
# pavement: a tile of 2 m with slabs of 50 cm. The gravel: a tile of 2 m with stones of about 4 cm.
KERB_STONE, KERB_JOINT, KERB_JOINT_W = (158, 155, 149), (112, 109, 104), 3
SLAB, SLAB_JOINT, SLAB_JOINT_W, SLABS = (131, 129, 124), (92, 90, 86), 3, 4
GRAVEL, GRAVEL_TILE, GRAVEL_STONES = (134, 127, 116), 512, 44

# Letters and digits, measured in half strokes: a letter is 9.5 wide and 20 tall, which is painted
# 0.6 m by 3.5 m on a lane of 3 m. WIDTHS: letters that are not as wide as the others, the same as
# LetterWidth in RoadSymbolLayout.cs.
LETTER_W, LETTER_H, LETTER_BEND = 9.5, 20, 3.6
WIDTHS = {'I': 0.35, '1': 0.55, 'M': 1.25, 'W': 1.25}
# Arrows, in metres on a lane of 3 m.
ARROW_W, ARROW_H, ARROW_STROKE = 1.6, 3.5, 0.11
# Bicycle: drawn 15 wide and 10 tall, painted 1.5 m by 2.4 m.
BICYCLE_W, BICYCLE_H, BICYCLE_STROKE = 15, 10, 0.42

# Traffic lights: a black disc with an arrow cut out of it, for the lamp to shine through. Measured in
# halves of the disc's width; the disc leaves a thin rim of the picture free, kDiscPart in
# SignalArrowRenderSystem.cs. A third of the disc is cut out, which the far-off look depends on (kCutoff there).
LENS_TILE, LENS_DISC = 256, 126
LENS_STROKE = 0.17


def write_png(name, width, height, pixel):
    """pixel(x, y) gives (red, green, blue, alpha)."""
    raw = bytearray()
    for y in range(height):
        raw.append(0)
        for x in range(width):
            raw.extend(pixel(x, y))

    def chunk(kind, data):
        return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))

    with open(os.path.join(OUT, name + '.png'), 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n'
                + chunk(b'IHDR', struct.pack('>IIBBBBB', width, height, 8, 6, 0, 0, 0))
                + chunk(b'IDAT', zlib.compress(bytes(raw), 9))
                + chunk(b'IEND', b''))


def paint(name, colour, height, across, along):
    """A block of paint. The colour is also under the see-through part, so no dark fringe
    appears where the picture is scaled down."""
    write_png(name, TILE, height, lambda x, y: colour + (
        255 if across[0] <= x < across[1] and along[0] <= y < along[1] else 0,))


def crosswalk(name, height, painted):
    """painted(side, x, y): whether there is paint there; side is the distance to the nearer edge."""
    def pixel(x, y):
        side = min(x, CROSSING_W - 1 - x)
        return WHITE + (255 if side >= CROSSING_RIM and painted(side, x, y) else 0,)
    write_png('Crosswalk' + name, CROSSING_W, height, pixel)


def in_bar(y):
    return CROSSING_BAR[0] <= y < CROSSING_BAR[1]


def is_stud(side, y):
    return side < CROSSING_RIM + STUD and (y + STUD // 2) % (TILE // 2) < STUD


def curb_pixel(x, y):
    if STONE[0] <= x < STONE[1]:
        if min((y - i * CURB_H // 3) % CURB_H for i in range(3)) < 2:
            return STONE_JOINT + (255,)
        edge = x < STONE[0] + 3 or x >= STONE[1] - 3
        return (STONE_EDGE if edge else STONE_FACE) + (255,)
    away = STONE[0] - 1 - x if x < STONE[0] else x - STONE[1]
    return (0, 0, 0, RIM_ALPHA[away] if away < len(RIM_ALPHA) else 0)


def cover(tile, width, across):
    """Alpha at a distance along the row from the middle of a stripe, soft at its edges."""
    away = across % tile
    return max(0, min(255, round(255 * (0.5 + (width / 2 - min(away, tile - away)) / 2))))


def stripes(name, colour, tile, width):
    write_png(name, tile, tile, lambda x, y: colour + (cover(tile, width, x + y + 1),))


def crossing(name, colour, tile, width):
    write_png(name, tile, tile, lambda x, y: colour + (
        max(cover(tile, width, x + y + 1), cover(tile, width, x - y)),))


def spread(values, middle, width):
    """The values moved and scaled to a mean and a standard deviation. In steps of 4, which the
    eye does not see but which halves the size of the file."""
    mean = sum(values) / len(values)
    scale = width / (sum((v - mean) ** 2 for v in values) / len(values)) ** 0.5
    return [max(0, min(255, 4 * round((middle + (v - mean) * scale) / 4))) for v in values]


def blur(values, size, reach):
    """Every value softened with those `reach` pixels away; the picture goes on at the opposite edge."""
    for step in (reach, reach * size):
        # The rows first, each closed to a ring, then the columns.
        if step < size:
            rows = [values[n:n + size] for n in range(0, size * size, size)]
            before = [v for row in rows for v in row[-step:] + row[:-step]]
            after = [v for row in rows for v in row[step:] + row[:step]]
        else:
            before, after = values[-step:] + values[:-step], values[step:] + values[:step]
        values = [(a + 2 * b + c) / 4 for a, b, c in zip(before, values, after)]
    return values


def lumps(rng, size, scale):
    """Random lumps of about 2, 4, 8... pixels for a scale of 1, 2, 3..., with a mean of 0 and a
    standard deviation of 1."""
    fine = [rng.gauss(0, 1) for _ in range(size * size)]
    for i in range(scale):
        fine = blur(fine, size, 2 ** i)
    values = [a - b for a, b in zip(fine, blur(fine, size, 2 ** scale))]
    width = (sum(v * v for v in values) / len(values)) ** 0.5
    return [v / width for v in values]


def asphalt(name, relief_name):
    size = ASPHALT_TILE
    rng = random.Random(1)

    # Fine grain, its light specks a little stronger than the dark ones.
    grey = [a + 0.12 * a * a + 0.45 * b for a, b in zip(lumps(rng, size, 1), lumps(rng, size, 0))]
    grey = spread(grey, ASPHALT_GREY, ASPHALT_SPREAD)
    write_png(name, size, size, lambda x, y: (grey[y * size + x],) * 3 + (255,))

    # Rolled flat: patches of stone cut off at one height, thin joints of every shape between some
    # of them, rough spots, and grain over all.
    height = [min(abs(stone) + 0.1 * patch, 0.3) + min(0.1 * chip + 0.04 * patch, 0.03) + 0.025 * dust
              for stone, patch, chip, dust in zip(
                  lumps(rng, size, 3), lumps(rng, size, 4), lumps(rng, size, 1), lumps(rng, size, 0))]

    # Slopes to the right in red and upwards in green, 128 is flat.
    right = spread([height[y * size + x - 1] - height[y * size + (x + 1) % size]
                    for y in range(size) for x in range(size)], 128, ASPHALT_RELIEF)
    up = spread([height[(y + 1) % size * size + x] - height[(y - 1) % size * size + x]
                 for y in range(size) for x in range(size)], 128, ASPHALT_RELIEF)
    write_png(relief_name, size, size, lambda x, y: (right[y * size + x], up[y * size + x], 255, 255))


def shaded(colour, shade):
    return tuple(max(0, min(255, round(c * shade))) for c in colour) + (255,)


def kerb_stones(name):
    grain = lumps(random.Random(2), TILE, 1)
    write_png(name, TILE, TILE, lambda x, y: shaded(
        KERB_JOINT if x < KERB_JOINT_W else KERB_STONE, 1 + 0.03 * grain[y * TILE + x]))


def pavement_slabs(name):
    size = 2 * TILE
    slab = size // SLABS
    rng = random.Random(3)
    shades = [1 + rng.uniform(-0.06, 0.06) for _ in range(SLABS * SLABS)]
    grain = lumps(rng, size, 1)

    def pixel(x, y):
        joint = x % slab < SLAB_JOINT_W or y % slab < SLAB_JOINT_W
        shade = 1 if joint else shades[y // slab * SLABS + x // slab]
        return shaded(SLAB_JOINT if joint else SLAB, shade + 0.035 * grain[y * size + x])
    write_png(name, size, size, pixel)


def gravel(name):
    # One stone in each square of a grid, out of its middle: a pixel belongs to the nearest.
    size, cell = GRAVEL_TILE, GRAVEL_TILE / GRAVEL_STONES
    rng = random.Random(4)
    stones = [(rng.uniform(0.15, 0.85), rng.uniform(0.15, 0.85), rng.uniform(0.72, 1.24), rng.uniform(-0.05, 0.05))
              for _ in range(GRAVEL_STONES * GRAVEL_STONES)]
    grain = lumps(rng, size, 1)

    def pixel(x, y):
        column, row = int(x / cell), int(y / cell)
        near = []
        for r in range(row - 1, row + 2):
            for c in range(column - 1, column + 2):
                across, along, shade, warm = stones[r % GRAVEL_STONES * GRAVEL_STONES + c % GRAVEL_STONES]
                near.append((math.hypot((c + across) * cell - x, (r + along) * cell - y), shade, warm))
        near.sort()
        # Dark between the stones.
        edge = min(1, (near[1][0] - near[0][0]) / (0.35 * cell))
        shade = near[0][1] * (0.45 + 0.55 * edge) + 0.04 * grain[y * size + x]
        red, green, blue = GRAVEL
        return shaded((red * (1 + near[0][2]), green, blue * (1 - near[0][2])), shade)
    write_png(name, size, size, pixel)


def rounded(points):
    """A line through the points, each (x, y) or (x, y, bend): with a bend the corner is cut off
    that far from it and rounded."""
    line = []
    for i, point in enumerate(points):
        x, y = point[:2]
        bend = point[2] if len(point) > 2 else 0
        if not bend or i in (0, len(points) - 1):
            line.append((x, y))
            continue
        ends = []
        for other in (points[i - 1], points[i + 1]):
            away = math.hypot(other[0] - x, other[1] - y)
            part = min(bend / away, 0.5)
            ends.append((x + (other[0] - x) * part, y + (other[1] - y) * part))
        for n in range(9):
            t = n / 8
            line.append(tuple((1 - t) ** 2 * a + 2 * t * (1 - t) * b + t * t * c for a, b, c in zip(ends[0], (x, y), ends[1])))
    return line


def loop(points):
    """The same for a closed line: it begins and ends in the middle of its first side."""
    first, second = points[0], points[1]
    middle = ((first[0] + second[0]) / 2, (first[1] + second[1]) / 2)
    return rounded([middle] + points[1:] + [first, middle])


def letter_strokes(letter):
    """The lines a letter is drawn with. One that runs out of the letter's box is cut off flat."""
    w = LETTER_W * WIDTHS.get(letter, 1)
    l, r, b, t, c, m = 1, w - 1, 1, LETTER_H - 1, w / 2, LETTER_H / 2
    up, down, out, end, d = LETTER_H + 2, -2, w + 2, 4.5, LETTER_BEND
    stem = [(l, down), (l, up)]
    bowl = [(l, down), (l, t), (r, t, d), (r, m - 1, d), (l, m - 1)]
    ring = [(l, t, d), (r, t, d), (r, b, d), (l, b, d)]
    return [rounded(line) if closed is None else loop(line) for line, closed in {
        'A': [([(l - 0.2, down), (c, t + 1.5), (r + 0.2, down)], None), ([(l + 1, 6), (r - 1, 6)], None)],
        'B': [([(l, m), (l, t), (r - 0.4, t, d), (r - 0.4, m, d)], 1), ([(l, b), (l, m), (r, m, d), (r, b, d)], 1)],
        'C': [([(r, t - end), (r, t, d), (l, t, d), (l, b, d), (r, b, d), (r, b + end)], None)],
        'D': [([(l, b), (l, t), (r, t, d), (r, b, d)], 1)],
        'E': [([(out, t), (l, t), (l, b), (out, b)], None), ([(l, m), (r - 0.6, m)], None)],
        'F': [([(out, t), (l, t), (l, down)], None), ([(l, m), (r - 0.6, m)], None)],
        'G': [([(r, t - end), (r, t, d), (l, t, d), (l, b, d), (r, b, d), (r, m - 0.5), (c + 0.4, m - 0.5)], None)],
        'H': [(stem, None), ([(r, down), (r, up)], None), ([(l, m), (r, m)], None)],
        'I': [([(c, down), (c, up)], None)],
        'J': [([(r, up), (r, b, d), (l, b, d), (l, b + end)], None)],
        'K': [(stem, None), ([(r + 0.8, up), (l, m - 1.5)], None), ([(l + 2, m + 2), (r + 0.8, down)], None)],
        'L': [([(l, up), (l, b), (out, b)], None)],
        'M': [(stem, None), ([(r, down), (r, up)], None), ([(l, t), (c, m - 2), (r, t)], None)],
        'N': [(stem, None), ([(r, down), (r, up)], None), ([(l, t), (r, b)], None)],
        'O': [(ring, 1)],
        'P': [(bowl, None)],
        'Q': [(ring, 1), ([(c, 5.5), (r + 1, down)], None)],
        'R': [(bowl, None), ([(c - 0.3, m - 1), (r + 0.4, down)], None)],
        'S': [([(r, t - end), (r, t, d), (l, t, d), (l, m, d), (r, m, d), (r, b, d), (l, b, d), (l, b + end)], None)],
        'T': [([(-2, t), (out, t)], None), ([(c, t), (c, down)], None)],
        'U': [([(l, up), (l, b, d), (r, b, d), (r, up)], None)],
        'V': [([(l - 0.2, up), (c, b - 1.5), (r + 0.2, up)], None)],
        'W': [([(l - 0.2, up), (l + (c - l) * 0.55, b - 1.5), (c, m + 4), (r - (r - c) * 0.55, b - 1.5), (r + 0.2, up)], None)],
        'X': [([(l - 0.4, down), (r + 0.4, up)], None), ([(l - 0.4, up), (r + 0.4, down)], None)],
        'Y': [([(l - 0.4, up), (c, m - 1), (r + 0.4, up)], None), ([(c, m - 1), (c, down)], None)],
        'Z': [([(-2, t), (r, t), (l, b), (out, b)], None)],
        '0': [(ring, 1)],
        '1': [([(r, down), (r, up)], None), ([(r, t), (l - 0.6, t - 4)], None)],
        '2': [([(l, t - end), (l, t, d), (r, t, d), (r, m + 1, 3), (l, b), (out, b)], None)],
        '3': [([(l, t - end), (l, t, d), (r, t, d), (r, m, d), (c - 0.5, m)], None),
              ([(c - 0.5, m), (r, m, d), (r, b, d), (l, b, d), (l, b + end)], None)],
        '4': [([(r - 1.6, down), (r - 1.6, up), (l, 6), (out, 6)], None)],
        '5': [([(r + 0.6, t), (l, t), (l, m + 2), (r, m + 2, d), (r, b, d), (l, b, d), (l, b + end)], None)],
        '6': [([(r, t - end), (r, t, d), (l, t, d), (l, b, d), (r, b, d), (r, m + 1, d), (l, m + 1)], None)],
        '7': [([(-2, t), (r, t), (c - 1.2, down)], None)],
        '8': [([(l + 0.3, m, 3), (l + 0.3, t, d), (r - 0.3, t, d), (r - 0.3, m, 3)], 1), ([(l, b, d), (l, m, 3), (r, m, 3), (r, b, d)], 1)],
        '9': [([(l, b + end), (l, b, d), (r, b, d), (r, t, d), (l, t, d), (l, m - 1, d), (r, m - 1)], None)],
    }[letter]]


def arrow_head(x, y, dx, dy, length, half):
    """A triangle that points to (dx, dy) from the middle of its base, with its two wings a little
    swept back."""
    back = 0.12 * length
    return [(x + dx * length, y + dy * length), (x - dy * half - dx * back, y + dx * half - dy * back),
            (x, y), (x + dy * half - dx * back, y - dx * half - dy * back)]


def arrow_shapes(name):
    """The lines and heads of an arrow, from the letters after 'Arrow': F ahead, L left, R right, and
    UL or UR a U-turn, or ML or MR for a lane that merges into the one beside it."""
    if name.endswith('UR') or name == 'MR':
        # The mirror image of the other hand, with left and right turns changed over.
        other = name[:-1].translate(str.maketrans('LR', 'RL')) + 'L'
        lines, heads = arrow_shapes(other)
        return ([[(-x, y) for x, y in line] for line in lines], [[(-x, y) for x, y in head] for head in heads])
    foot, tip = -ARROW_H / 2, ARROW_H / 2
    if name == 'ML':
        return [rounded([(0.42, foot - 1), (0.42, -0.35, 0.9), (-0.22, 0.75)])], [arrow_head(-0.2, 0.72, -0.5, 0.866, 1.1, 0.36)]

    turns = name[:-2] if name.endswith('UL') else name
    ahead, left, right, back = 'F' in turns, 'L' in turns, 'R' in turns, name.endswith('UL')
    lines, heads = [], []
    side = 0.52     # length of the head of a turn
    if back:
        stem = 0.38 if not right else 0
    else:
        stem = 0.26 if left and not right else -0.26 if right and not left else 0
    if back and not turns:
        lines.append(rounded([(stem, foot - 1), (stem, 1.55, 1.2), (-0.42, 1.55, 1.2), (-0.42, 0.1)]))
        heads.append(arrow_head(-0.42, 0.15, 0, -1, 1.15, 0.34))
        return lines, heads
    # A single turn has all the length for its bend; beside other ways it leaves the stem lower.
    level = 0.75 if not ahead else 0.2
    if back:
        # Around the foot of the arrow, so the ways ahead of it stay free.
        lines.append(rounded([(stem, -1.3), (stem, -0.42, 0.6), (-0.52, -0.42, 0.6), (-0.52, -1)]))
        heads.append(arrow_head(-0.52, -0.95, 0, -1, 0.72, 0.26))
        level += 0.1
    if ahead:
        lines.append([(stem, foot - 1), (stem, 0.95)])
        heads.append(arrow_head(stem, 0.9, 0, 1, tip - 0.9, 0.34))
    elif left and right:
        lines.append([(stem, foot - 1), (stem, level - 0.9)])
    for turn, way in ((left, -1), (right, 1)):
        if not turn:
            continue
        base = way * (ARROW_W / 2 - side)
        lines.append(rounded([(stem, foot - 1 if not ahead else level - 1.1), (stem, level, 0.75), (base, level)]))
        heads.append(arrow_head(base, level, way, 0, side, 0.42))
    return lines, heads


def bicycle_lines():
    wheels = [[(x + 3.05 * math.cos(n * math.pi / 16), 3.47 + 3.05 * math.sin(n * math.pi / 16)) for n in range(33)] for x in (3.5, 11.5)]
    return wheels + [
        [(3.5, 3.47), (6.9, 3.47), (10.2, 7.3), (5.6, 7.3), (3.5, 3.47)],   # frame
        [(6.9, 3.47), (5.3, 8.6)], [(4.2, 8.8), (6.5, 8.8)],                # saddle and its tube
        [(11.5, 3.47), (9.9, 9.3), (11.6, 9.3)],                            # fork and handlebar
    ]


def symbol(name, colours, size, box, stroke, lines, heads=()):
    """One picture per colour, of what `covered` gives."""
    width, height = size
    alpha = covered(size, box, stroke, lines, heads)
    for colour_name, colour in colours:
        write_png('Symbol' + colour_name + name, width, height, lambda x, y: colour + (alpha[y * width + x],))


def covered(size, box, stroke, lines, heads=()):
    """How much of each pixel the lines and heads cover, 0 to 255, row by row. box: the width and height
    the lines, half as thick as `stroke` on either side, and the heads are measured in, from the lower
    left corner."""
    width, height = size
    soft = max(box[0] / width, box[1] / height)
    segments = [(a, b) for line in lines for a, b in zip(line, line[1:]) if a != b]
    # A head with swept wings is two triangles, on both sides of the seam from its tip to its base.
    triangles = [(turned(part), {tip, base}) for tip, one, base, two in heads for part in ([tip, one, base], [tip, base, two])]

    def inside(x, y):
        best = 0
        for (ax, ay), (bx, by) in segments:
            if not (min(ax, bx) - stroke - soft < x < max(ax, bx) + stroke + soft and min(ay, by) - stroke - soft < y < max(ay, by) + stroke + soft):
                continue
            dx, dy = bx - ax, by - ay
            t = max(0, min(1, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
            best = max(best, stroke - math.hypot(x - ax - t * dx, y - ay - t * dy) + soft / 2)
        for corners, seam in triangles:
            near = soft
            for a, b in zip(corners, corners[1:] + corners[:1]):
                away = ((b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0])) / math.hypot(b[0] - a[0], b[1] - a[1])
                # The two halves overlap a little, or the road would show through the seam.
                near = min(near, away + (soft if {a, b} == seam else 0))
            best = max(best, near + soft / 2)
        return max(0, min(255, round(255 * best / soft)))

    return [inside((x + 0.5) * box[0] / width, (height - y - 0.5) * box[1] / height) for y in range(height) for x in range(width)]


def turned(corners):
    """The corners in the order in which the inside is on the left."""
    area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(corners, corners[1:] + corners[:1]))
    return corners if area > 0 else corners[::-1]


def symbols():
    white, both = (('White', WHITE),), (('White', WHITE), ('Yellow', YELLOW))
    for letter in 'ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789':
        symbol(letter, both, (64, 256), (LETTER_W * WIDTHS.get(letter, 1), LETTER_H), 1, letter_strokes(letter))
    symbol('Bicycle', both, (256, 256), (BICYCLE_W, BICYCLE_H), BICYCLE_STROKE, bicycle_lines())
    names = [turn + back for turn in ('', 'F', 'L', 'R', 'FL', 'FR', 'LR', 'FLR') for back in ('', 'UL', 'UR') if turn + back]
    for name in names + ['ML', 'MR']:
        lines, heads = arrow_shapes(name)
        # From the middle of the arrow to the corner of its box.
        lines = [[(x + ARROW_W / 2, y + ARROW_H / 2) for x, y in line] for line in lines]
        heads = [[(x + ARROW_W / 2, y + ARROW_H / 2) for x, y in head] for head in heads]
        # The palette of the marking editor has these; the others are only painted for lane rules.
        colours = both if name in ('F', 'L', 'R', 'FL', 'FR', 'LR', 'UL', 'UR') else white
        symbol('Arrow' + name, colours, (128, 256), (ARROW_W, ARROW_H), ARROW_STROKE, lines, heads)


def lens(name, stroke, lines, heads):
    """The mask with this arrow, measured from the middle of the disc."""
    lines = [[(x + 1, y + 1) for x, y in line] for line in lines]
    heads = [[(x + 1, y + 1) for x, y in head] for head in heads]
    arrow = covered((LENS_TILE, LENS_TILE), (2, 2), stroke, lines, heads)

    def pixel(x, y):
        away = math.hypot(x + 0.5 - LENS_TILE / 2, y + 0.5 - LENS_TILE / 2)
        disc = max(0, min(1, LENS_DISC - away + 0.5))
        return (0, 0, 0, round(disc * (255 - arrow[y * LENS_TILE + x])))
    write_png('Lens' + name, LENS_TILE, LENS_TILE, pixel)


def lenses():
    """The arrows of SignalArrowShape (Components/SignalArrow.cs)."""
    ahead = ([[(0, -0.66), (0, 0.1)]], [arrow_head(0, 0.02, 0, 1, 0.86, 0.74)])
    lens('Ahead', 0.2, *ahead)
    lens('Left', 0.2, *([[(-y, x) for x, y in part] for part in parts] for parts in ahead))
    lens('Right', 0.2, *([[(y, -x) for x, y in part] for part in parts] for parts in ahead))
    # The way ahead and the turn that branches off it.
    both = ([[(0.3, -0.66), (0.3, 0.3)], [(0.3, -0.36), (-0.2, -0.36)]],
            [arrow_head(0.3, 0.22, 0, 1, 0.62, 0.42), arrow_head(-0.26, -0.36, -1, 0, 0.6, 0.38)])
    lens('AheadLeft', LENS_STROKE, *both)
    lens('AheadRight', LENS_STROKE, *([[(-x, y) for x, y in part] for part in parts] for parts in both))
    # Up, round and back down on the side of the oncoming traffic.
    round_top = [(0.05 + 0.39 * math.cos(n * math.pi / 16), 0.27 + 0.39 * math.sin(n * math.pi / 16)) for n in range(17)]
    back = ([[(0.44, -0.6)] + round_top + [(-0.34, 0.1)]], [arrow_head(-0.34, 0.08, 0, -1, 0.78, 0.46)])
    lens('UTurnLeft', LENS_STROKE, *back)
    lens('UTurnRight', LENS_STROKE, *([[(-x, y) for x, y in part] for part in parts] for parts in back))


os.makedirs(OUT, exist_ok=True)
for colour_name, colour in (('White', WHITE), ('Yellow', YELLOW), ('Blue', BLUE)):
    paint(colour_name + 'Solid', colour, TILE, LINE, (0, TILE))
    # A tile 2 m long: 1 m gap, 1 m dash.
    paint(colour_name + 'Dashed', colour, 2 * TILE, LINE, (TILE, 2 * TILE))
for colour_name, colour in (('White', WHITE), ('Yellow', YELLOW)):
    paint(colour_name + 'Tick', colour, TILE, TICK, LINE)
write_png('Curb', CURB_W, CURB_H, curb_pixel)

crosswalk('Zebra', TILE, lambda side, x, y: in_bar(y))
crosswalk('ZebraStuds', TILE, lambda side, x, y: is_stud(side, y) or (side >= CROSSING_RIM + STUD + STUD_GAP and in_bar(y)))
crosswalk('DoubleZebra', TILE, lambda side, x, y: side < CROSSING_ROW and in_bar(y))
crosswalk('Ladder', TILE, lambda side, x, y: side < CROSSING_LINE or in_bar(y))
crosswalk('ParallelLines', TILE, lambda side, x, y: side < CROSSING_LINE)
crosswalk('Solid', TILE, lambda side, x, y: True)
# Squares of 1 m in two rows.
crosswalk('ChessBoard', 2 * TILE, lambda side, x, y: (x < TILE) != (y < TILE))

crossing('JunctionBox', YELLOW, BOX_TILE, BOX_LINE)
stripes('WhiteStripesDense', WHITE, DENSE_TILE, DENSE_STRIPE)
stripes('WhiteStripesSparse', WHITE, SPARSE_TILE, SPARSE_STRIPE)
stripes('YellowStripesDense', YELLOW, DENSE_TILE, DENSE_STRIPE)
write_png('GreenBikeLane', TILE, TILE, lambda x, y: BIKE_GREEN + (255,))
write_png('RedBusLane', TILE, TILE, lambda x, y: BUS_RED + (255,))
asphalt('Asphalt', 'AsphaltRelief')
kerb_stones('IslandKerb')
pavement_slabs('IslandPavement')
gravel('IslandGravel')
symbols()
lenses()
