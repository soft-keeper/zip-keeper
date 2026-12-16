"""Generates the bitmap assets used by the ZipKeeper UI.

All icons are drawn in a 128x128 design space at 4x supersampling and then
downsampled with LANCZOS for crisp edges. Run from the repository root:
    python tools/generate_assets.py
"""
from __future__ import annotations

import math
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src", "ZipKeeper", "Assets")
ICONS = os.path.join(OUT, "Icons")
os.makedirs(ICONS, exist_ok=True)

S = 4
W = 128


def px(v: float) -> int:
    return int(round(v * S))


def new(size: int = W) -> Image.Image:
    return Image.new("RGBA", (size * S, size * S), (0, 0, 0, 0))


def hex_rgb(h: str):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def _interp(stops, t):
    if t <= stops[0][0]:
        return stops[0][1]
    for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
        if t <= p1:
            f = (t - p0) / max(p1 - p0, 1e-6)
            return tuple(int(round(a + (b - a) * f)) for a, b in zip(c0, c1))
    return stops[-1][1]


def gradient(size_px, stops, vertical=True):
    w, h = size_px
    img = Image.new("RGBA", (w, h))
    d = ImageDraw.Draw(img)
    n = h if vertical else w
    for i in range(n):
        t = i / max(n - 1, 1)
        c = tuple(_interp(stops, t))
        if len(c) == 3:
            c = c + (255,)
        if vertical:
            d.line([(0, i), (w, i)], fill=c)
        else:
            d.line([(i, 0), (i, h)], fill=c)
    return img


def rounded_mask(size_px, radius):
    m = Image.new("L", size_px, 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size_px[0] - 1, size_px[1] - 1], radius=radius, fill=255)
    return m


def shape_grad(canvas, box, stops, radius=0, vertical=True, mask=None, opacity=1.0):
    x0, y0, x1, y1 = [px(v) for v in box]
    w, h = max(x1 - x0, 1), max(y1 - y0, 1)
    g = gradient((w, h), stops, vertical)
    if mask is None:
        m = rounded_mask((w, h), px(radius))
    else:
        m = mask.resize((w, h), Image.LANCZOS)
    if opacity < 1.0:
        m = m.point(lambda a: int(a * opacity))
    g.putalpha(m)
    canvas.alpha_composite(g, (x0, y0))


def shadow(canvas, box, radius=10, offset=(0, 4), blur=4, alpha=80):
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    ox, oy = px(offset[0]), px(offset[1])
    d.rounded_rectangle([px(box[0]) + ox, px(box[1]) + oy, px(box[2]) + ox, px(box[3]) + oy],
                        radius=px(radius), fill=(10, 35, 70, alpha))
    layer = layer.filter(ImageFilter.GaussianBlur(px(blur)))
    canvas.alpha_composite(layer)


def rr(draw: ImageDraw.ImageDraw, box, radius, fill=None, outline=None, width=1):
    draw.rounded_rectangle([px(box[0]), px(box[1]), px(box[2]), px(box[3])], radius=px(radius),
                           fill=fill, outline=outline, width=max(1, px(width)) if outline else 0)


def ellipse(draw, box, fill=None, outline=None, width=1):
    draw.ellipse([px(box[0]), px(box[1]), px(box[2]), px(box[3])], fill=fill, outline=outline,
                 width=max(1, px(width)) if outline else 0)


def poly(draw, pts, fill=None, outline=None, width=1):
    p = [(px(x), px(y)) for x, y in pts]
    draw.polygon(p, fill=fill)
    if outline:
        draw.line(p + [p[0]], fill=outline, width=max(1, px(width)), joint="curve")


def line(draw, pts, fill, width=2, joint="curve"):
    draw.line([(px(x), px(y)) for x, y in pts], fill=fill, width=max(1, px(width)), joint=joint)


def arc(draw, box, start, end, fill, width=2):
    draw.arc([px(box[0]), px(box[1]), px(box[2]), px(box[3])], start=start, end=end, fill=fill,
             width=max(1, px(width)))


def text(draw, x, y, s, size, fill, bold=True, latin=True):
    path = "C:/Windows/Fonts/segoeuib.ttf" if latin and bold else (
        "C:/Windows/Fonts/segoeui.ttf" if latin else (
            "C:/Windows/Fonts/msyhbd.ttc" if bold else "C:/Windows/Fonts/msyh.ttc"))
    f = ImageFont.truetype(path, px(size))
    draw.text((px(x), px(y)), s, font=f, fill=fill, anchor="mm")


def save(canvas, name, size=128, folder=ICONS):
    out = canvas.resize((size, size), Image.LANCZOS)
    path = os.path.join(folder, name + ".png")
    out.save(path)
    return out


BLUE = [(0.0, hex_rgb("#8DDCFF")), (0.35, hex_rgb("#3FAEFF")), (0.72, hex_rgb("#167CEB")), (1.0, hex_rgb("#0A56C4"))]
BLUE_TOP = [(0.0, hex_rgb("#A9E6FF")), (1.0, hex_rgb("#3B9AF6"))]
BLUE_DARK = [(0.0, hex_rgb("#2B8EEB")), (1.0, hex_rgb("#0751B8"))]
GREEN = [(0.0, hex_rgb("#B6F8A8")), (0.35, hex_rgb("#55D66A")), (0.75, hex_rgb("#20AE48")), (1.0, hex_rgb("#128336"))]
ORANGE = [(0.0, hex_rgb("#FFD36B")), (0.38, hex_rgb("#FFA632")), (0.75, hex_rgb("#F57E17")), (1.0, hex_rgb("#DD5D09"))]
ORANGE_TOP = [(0.0, hex_rgb("#FFE08A")), (1.0, hex_rgb("#FF9F28"))]
PURPLE = [(0.0, hex_rgb("#D4C7FF")), (0.35, hex_rgb("#9B82FF")), (0.72, hex_rgb("#7459F5")), (1.0, hex_rgb("#5134D2"))]
PURPLE_TOP = [(0.0, hex_rgb("#E2D8FF")), (1.0, hex_rgb("#866DFF"))]
RED = [(0.0, hex_rgb("#FFA18A")), (0.35, hex_rgb("#F8624A")), (0.72, hex_rgb("#E6352B")), (1.0, hex_rgb("#B9151B"))]
RED_TOP = [(0.0, hex_rgb("#FFB6A2")), (1.0, hex_rgb("#F04B38"))]
GOLD = [(0.0, hex_rgb("#FFF3B8")), (0.5, hex_rgb("#FFD35A")), (1.0, hex_rgb("#F2A016"))]
WHITE_GLOSS = [(0.0, (255, 255, 255, 235)), (1.0, (255, 255, 255, 90))]


def gloss_band(canvas, box, radius=8, alpha=70):
    """Soft glass highlight across the top of a shape."""
    x0, y0, x1, y1 = box
    shape_grad(canvas, (x0, y0, x1, y0 + (y1 - y0) * 0.44), [(0.0, (255, 255, 255)), (1.0, (255, 255, 255))],
               radius=radius, mask=None, opacity=alpha / 255.0)


def draw_arrow_up(draw, cx, top, bottom, head_h, head_w, shaft_w, fill, outline=None, width=2):
    pts = [
        (cx, top), (cx + head_w / 2, top + head_h), (cx + shaft_w / 2, top + head_h),
        (cx + shaft_w / 2, bottom), (cx - shaft_w / 2, bottom),
        (cx - shaft_w / 2, top + head_h), (cx - head_w / 2, top + head_h),
    ]
    poly(draw, pts, fill=fill, outline=outline, width=width)


def draw_arrow_down(draw, cx, top, bottom, head_h, head_w, shaft_w, fill, outline=None, width=2):
    pts = [
        (cx - shaft_w / 2, top), (cx + shaft_w / 2, top),
        (cx + shaft_w / 2, bottom - head_h), (cx + head_w / 2, bottom - head_h),
        (cx, bottom), (cx - head_w / 2, bottom - head_h),
        (cx - shaft_w / 2, bottom - head_h),
    ]
    poly(draw, pts, fill=fill, outline=outline, width=width)


# ---------------------------------------------------------------------------
# Toolbar icons (128 px)
# ---------------------------------------------------------------------------

def tool_add():
    c = new()
    shadow(c, (18, 24, 110, 108), radius=16, offset=(0, 5), blur=4, alpha=80)
    # back flap / lid
    shape_grad(c, (18, 22, 110, 52), BLUE_TOP, radius=11)
    rr(ImageDraw.Draw(c), (18, 22, 110, 52), 11, outline=(9, 82, 180, 130), width=1.5)
    # body front
    shape_grad(c, (16, 42, 112, 110), BLUE, radius=14)
    gloss_band(c, (20, 45, 108, 70), radius=10, alpha=54)
    d = ImageDraw.Draw(c)
    rr(d, (16, 42, 112, 110), 14, outline=(7, 66, 152, 150), width=1.5)
    # seam between lid and body
    line(d, [(20, 50), (108, 50)], (9, 73, 165, 120), 2)
    # white label card
    shape_grad(c, (28, 57, 52, 88), [(0.0, (255, 255, 255)), (1.0, (222, 240, 255))], radius=5)
    rr(d, (28, 57, 52, 88), 5, outline=(10, 86, 185, 110), width=1.2)
    line(d, [(33, 66), (47, 66)], (60, 140, 230, 200), 2.2)
    line(d, [(33, 74), (44, 74)], (60, 140, 230, 200), 2.2)
    # zipper tape
    shape_grad(c, (59, 44, 72, 108), [(0.0, (255, 197, 98)), (0.5, (245, 86, 62)), (1.0, (198, 33, 42))], radius=4)
    for y in range(46, 106, 7):
        line(d, [(57, y), (74, y)], (255, 241, 213, 235), 2.4)
    # zipper pull
    shape_grad(c, (58, 60, 73, 82), [(0.0, (255, 250, 228)), (0.5, (255, 215, 105)), (1.0, (232, 157, 24))], radius=5)
    rr(d, (58, 60, 73, 82), 5, outline=(143, 76, 9, 180), width=1.2)
    ellipse(d, (63, 66, 68, 76), fill=(131, 69, 12, 200))
    # little sparkle
    poly(d, [(103, 20), (106, 29), (115, 32), (106, 35), (103, 44), (100, 35), (91, 32), (100, 29)], fill=(255, 255, 255, 235))
    return save(c, "tool_add")


def tool_extract():
    c = new()
    shadow(c, (14, 24, 114, 112), radius=14, offset=(0, 5), blur=4, alpha=75)
    # open box back
    shape_grad(c, (14, 42, 114, 108), BLUE_DARK, radius=14)
    d = ImageDraw.Draw(c)
    rr(d, (14, 42, 114, 108), 14, outline=(6, 53, 135, 160), width=1.5)
    # inner dark well
    shape_grad(c, (26, 54, 102, 82), [(0.0, hex_rgb("#063E94")), (1.0, hex_rgb("#0A58C7"))], radius=8)
    # green arrow
    shadow(c, (38, 14, 90, 84), radius=16, offset=(0, 3), blur=3, alpha=55)
    shape_grad(c, (36, 12, 92, 86), GREEN, radius=14, mask=arrow_mask_up())
    d = ImageDraw.Draw(c)
    draw_arrow_up(d, 64, 14, 84, 30, 48, 20, None, outline=(9, 101, 43, 190), width=1.4)
    # arrow gloss
    shape_grad(c, (42, 19, 60, 70), [(0.0, (255, 255, 255)), (1.0, (255, 255, 255))], radius=5, opacity=0.38,
               mask=stroke_mask([(48, 24), (48, 46), (43, 46), (54, 28), (56, 42), (53, 42), (53, 68)], 5))
    # front lip of box
    shape_grad(c, (12, 72, 116, 110), BLUE_TOP, radius=13)
    gloss_band(c, (17, 75, 111, 92), radius=9, alpha=56)
    rr(d, (12, 72, 116, 110), 13, outline=(8, 72, 164, 150), width=1.5)
    line(d, [(22, 80), (106, 80)], (255, 255, 255, 110), 2)
    return save(c, "tool_extract")


def arrow_mask_up():
    m = Image.new("L", (W * S, W * S), 0)
    d = ImageDraw.Draw(m)
    pts = [(64, 10), (93, 44), (74, 44), (74, 88), (54, 88), (54, 44), (35, 44)]
    d.polygon([(px(x), px(y)) for x, y in pts], fill=255)
    return m


def stroke_mask(pts, width):
    m = Image.new("L", (W * S, W * S), 0)
    d = ImageDraw.Draw(m)
    d.line([(px(x), px(y)) for x, y in pts], fill=255, width=px(width), joint="curve")
    return m


def tool_delete():
    c = new()
    shadow(c, (22, 18, 106, 112), radius=10, offset=(0, 5), blur=4, alpha=75)
    d = ImageDraw.Draw(c)
    # handle
    shape_grad(c, (46, 12, 82, 38), GREEN, radius=9)
    ellipse(d, (51, 19, 77, 34), fill=(18, 132, 54, 255))
    shape_grad(c, (46, 12, 82, 32), GREEN, radius=9)
    # bin body (trapezoid via mask)
    body = Image.new("L", (W * S, W * S), 0)
    bd = ImageDraw.Draw(body)
    bd.polygon([(px(31), px(42)), (px(97), px(42)), (px(90), px(108)), (px(38), px(108))], fill=255)
    bd.rounded_rectangle([px(31), px(42), px(97), px(108)], radius=px(10), fill=255)
    shape_grad(c, (28, 40, 100, 112), GREEN, radius=12, mask=body)
    # lid
    shape_grad(c, (20, 26, 108, 48), [(0.0, hex_rgb("#C8FFB9")), (0.4, hex_rgb("#6DE07A")), (1.0, hex_rgb("#1EA843"))], radius=10)
    rr(d, (20, 26, 108, 48), 10, outline=(12, 113, 47, 160), width=1.5)
    gloss_band(c, (25, 29, 103, 38), radius=6, alpha=72)
    # vertical ribs
    for x in (46, 64, 82):
        line(d, [(x, 54), (x + (1 if x < 64 else -1), 98)], (255, 255, 255, 85), 3)
    # recycle arrows (three arcs)
    cx, cy, r = 64, 76, 17
    col = (255, 255, 255, 245)
    for start, end in ((200, 300), (320, 420), (440, 540)):
        arc(d, (cx - r, cy - r, cx + r, cy + r), start, end, col, 5.5)
        # arrowhead at end (angles in PIL are clockwise, 0 = 3 o'clock)
        a = math.radians(end)
        ex, ey = cx + r * math.cos(a), cy + r * math.sin(a)
        tx, ty = -math.sin(a), math.cos(a)  # clockwise tangent
        nx, ny = math.cos(a), math.sin(a)
        base = (ex - tx * 7, ey - ty * 7)
        poly(d, [(ex + tx * 8, ey + ty * 8), (base[0] + nx * 7, base[1] + ny * 7),
                 (base[0] - nx * 7, base[1] - ny * 7)], fill=col)
    # bottom shade
    shape_grad(c, (36, 98, 92, 110), [(0.0, (5, 70, 28)), (1.0, (5, 70, 28))], radius=6, opacity=0.22)
    return save(c, "tool_delete")


def tool_toolbox():
    c = new()
    shadow(c, (12, 24, 116, 112), radius=14, offset=(0, 5), blur=4, alpha=80)
    d = ImageDraw.Draw(c)
    # handle
    shape_grad(c, (44, 14, 84, 48), BLUE_TOP, radius=10)
    ellipse(d, (52, 22, 76, 44), fill=(10, 80, 172, 255))
    shape_grad(c, (44, 14, 84, 42), BLUE_TOP, radius=10)
    gloss_band(c, (48, 16, 80, 25), radius=5, alpha=70)
    # body
    shape_grad(c, (12, 36, 116, 112), BLUE, radius=15)
    gloss_band(c, (17, 40, 111, 64), radius=10, alpha=58)
    rr(d, (12, 36, 116, 112), 15, outline=(7, 61, 146, 170), width=1.5)
    # lid seam
    line(d, [(16, 55), (112, 55)], (6, 55, 136, 130), 2.2)
    # center latch / clasp
    shape_grad(c, (48, 47, 80, 82), [(0.0, (255, 255, 255)), (0.45, (224, 243, 255)), (1.0, (130, 200, 255))], radius=8)
    rr(d, (48, 47, 80, 82), 8, outline=(9, 68, 154, 130), width=1.3)
    rr(d, (59, 57, 69, 70), 4, fill=(23, 102, 206, 255))
    line(d, [(54, 76), (74, 76)], (255, 255, 255, 150), 2)
    # side bolts
    for x, y in ((26, 85), (102, 85)):
        ellipse(d, (x - 4, y - 4, x + 4, y + 4), fill=(190, 232, 255, 190))
    return save(c, "tool_toolbox")


def _colored_folder(c, palette_front, palette_back, outline, top_gloss=None):
    d = ImageDraw.Draw(c)
    # back + tab
    shape_grad(c, (14, 30, 50, 62), palette_back, radius=8)
    rr(d, (14, 30, 50, 62), 8, outline=outline, width=1.2)
    shape_grad(c, (14, 42, 114, 108), palette_back, radius=12)
    rr(d, (14, 42, 114, 108), 12, outline=outline, width=1.2)
    # front
    shape_grad(c, (10, 52, 118, 112), palette_front, radius=13)
    gloss_band(c, (16, 56, 112, 78), radius=9, alpha=55)
    rr(d, (10, 52, 118, 112), 13, outline=outline, width=1.4)
    line(d, [(18, 58), (110, 58)], (255, 255, 255, 115), 2)


def tool_video():
    c = new()
    shadow(c, (10, 30, 118, 112), radius=14, offset=(0, 5), blur=4, alpha=75)
    _colored_folder(c, ORANGE, ORANGE_TOP, (146, 62, 5, 170))
    d = ImageDraw.Draw(c)
    # white play disc
    shadow(c, (40, 55, 88, 103), radius=24, offset=(0, 2), blur=2, alpha=50)
    shape_grad(c, (39, 53, 89, 103), [(0.0, (255, 255, 255)), (1.0, (255, 236, 205))], radius=25)
    rr(d, (39, 53, 89, 103), 25, outline=(176, 78, 10, 120), width=1.3)
    poly(d, [(58, 65), (58, 91), (79, 78)], fill=(244, 112, 17, 255))
    # sparkle
    poly(d, [(102, 20), (105, 29), (114, 32), (105, 35), (102, 44), (99, 35), (90, 32), (99, 29)], fill=(255, 250, 205, 245))
    # film notches
    for y in (68, 80, 92):
        rr(d, (16, y, 22, y + 6), 1.5, fill=(255, 244, 205, 190))
    return save(c, "tool_video")


def tool_image():
    c = new()
    shadow(c, (12, 18, 116, 110), radius=16, offset=(0, 5), blur=4, alpha=80)
    d = ImageDraw.Draw(c)
    shape_grad(c, (12, 18, 116, 110), PURPLE, radius=16)
    gloss_band(c, (17, 22, 111, 48), radius=11, alpha=52)
    rr(d, (12, 18, 116, 110), 16, outline=(50, 31, 156, 180), width=1.6)
    # inner photo
    shape_grad(c, (23, 29, 105, 99), [(0.0, hex_rgb("#FDF6FF")), (1.0, hex_rgb("#E6DAFF"))], radius=10)
    rr(d, (23, 29, 105, 99), 10, outline=(62, 42, 178, 130), width=1.2)
    # clip inner content to photo
    photo_mask = Image.new("L", (W * S, W * S), 0)
    ImageDraw.Draw(photo_mask).rounded_rectangle([px(25), px(31), px(103), px(97)], radius=px(8), fill=255)
    layer = Image.new("RGBA", c.size, (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    ellipse(ld, (72, 37, 93, 58), fill=(255, 196, 63, 255))
    poly(ld, [(24, 96), (48, 56), (66, 78), (79, 63), (104, 96)], fill=(110, 82, 238, 255))
    poly(ld, [(24, 96), (56, 70), (76, 96)], fill=(67, 48, 186, 255))
    poly(ld, [(62, 96), (84, 72), (104, 96)], fill=(155, 132, 255, 255))
    layer.putalpha(Image.composite(layer.getchannel("A"), Image.new("L", c.size, 0), photo_mask))
    c.alpha_composite(layer)
    # frame gloss line
    line(d, [(28, 33), (100, 33)], (255, 255, 255, 180), 2)
    # sparkle top right
    poly(d, [(107, 9), (110, 17), (118, 20), (110, 23), (107, 31), (104, 23), (96, 20), (104, 17)], fill=(255, 255, 255, 240))
    return save(c, "tool_image")


def tool_pdf():
    c = new()
    shadow(c, (20, 14, 108, 114), radius=14, offset=(0, 5), blur=4, alpha=80)
    d = ImageDraw.Draw(c)
    # doc body with folded corner
    shape_grad(c, (22, 14, 106, 114), RED, radius=14)
    gloss_band(c, (27, 18, 101, 42), radius=10, alpha=46)
    rr(d, (22, 14, 106, 114), 14, outline=(132, 14, 21, 180), width=1.6)
    # folded corner
    poly(d, [(82, 14), (106, 38), (82, 38)], fill=(255, 200, 184, 255))
    poly(d, [(82, 14), (106, 38), (82, 38)], outline=(150, 28, 28, 130))
    # big P
    text(d, 52, 60, "P", 46, (255, 255, 255, 255), latin=True)
    # compression badge bottom-right
    shape_grad(c, (77, 77, 105, 105), [(0.0, (255, 255, 255)), (1.0, (255, 224, 209))], radius=14)
    rr(d, (77, 77, 105, 105), 14, outline=(154, 26, 25, 150), width=1.2)
    draw_arrow_down(d, 91, 83, 99, 8, 16, 7, (224, 48, 40, 255))
    # white lines under P
    line(d, [(33, 88), (62, 88)], (255, 255, 255, 175), 3)
    line(d, [(33, 97), (57, 97)], (255, 255, 255, 140), 3)
    return save(c, "tool_pdf")


# ---------------------------------------------------------------------------
# Folders, tree and file icons
# ---------------------------------------------------------------------------

FOLDER_FRONT = [(0.0, hex_rgb("#FFE379")), (0.45, hex_rgb("#FFD148")), (1.0, hex_rgb("#FFAE16"))]
FOLDER_BACK = [(0.0, hex_rgb("#FFD15C")), (1.0, hex_rgb("#F39B0B"))]
FOLDER_OUTLINE = (176, 104, 4, 190)


def plain_folder(size=128, with_shadow=True):
    c = new()
    if with_shadow:
        shadow(c, (10, 30, 118, 110), radius=12, offset=(0, 4), blur=3, alpha=50)
    _colored_folder(c, FOLDER_FRONT, FOLDER_BACK, FOLDER_OUTLINE)
    return c if size == 128 else c.resize((size, size), Image.LANCZOS)


def badge_circle(c, colors, cx=88, cy=88, r=24):
    d = ImageDraw.Draw(c)
    ellipse(d, (cx - r - 3, cy - r - 3, cx + r + 3, cy + r + 3), fill=(255, 255, 255, 245))
    shape_grad(c, (cx - r, cy - r, cx + r, cy + r), colors, radius=r)
    ellipse(d, (cx - r, cy - r, cx + r, cy + r), outline=(20, 40, 80, 80), width=1)
    return d


def tree_icon(kind: str):
    c = plain_folder(with_shadow=True)
    cg = ImageDraw.Draw(c)
    if kind == "contacts":
        d = badge_circle(c, [(0, hex_rgb("#8FD8FF")), (1, hex_rgb("#1B82E5"))])
        ellipse(d, (81, 75, 95, 89), fill=(255, 255, 255, 255))
        d.pieslice([px(75), px(88), px(101), px(112)], 180, 360, fill=(255, 255, 255, 255))
    elif kind == "links":
        d = badge_circle(c, [(0, hex_rgb("#8CF0EE")), (1, hex_rgb("#0E9EB7"))])
        rr(d, (76, 83, 91, 93), 5, outline=(255, 255, 255, 255), width=2.6)
        rr(d, (85, 83, 100, 93), 5, outline=(255, 255, 255, 255), width=2.6)
        line(d, [(82, 88), (94, 88)], (255, 255, 255, 255), 2.4)
    elif kind == "video":
        d = badge_circle(c, [(0, hex_rgb("#C8B8FF")), (1, hex_rgb("#6B4AE8"))])
        poly(d, [(84, 79), (84, 97), (98, 88)], fill=(255, 255, 255, 255))
    elif kind == "search":
        d = badge_circle(c, [(0, hex_rgb("#A8C2E8")), (1, hex_rgb("#4A6B9B"))])
        ellipse(d, (79, 77, 93, 91), outline=(255, 255, 255, 255), width=3.2)
        line(d, [(91, 90), (99, 98)], (255, 255, 255, 255), 3.4)
    elif kind == "image":
        d = badge_circle(c, [(0, hex_rgb("#8FD0FF")), (1, hex_rgb("#2D74E8"))])
        ellipse(d, (84, 79, 89, 84), fill=(255, 232, 120, 255))
        poly(d, [(77, 98), (86, 86), (92, 93), (96, 88), (100, 98)], fill=(255, 255, 255, 255))
    elif kind == "doc":
        d = badge_circle(c, [(0, hex_rgb("#8BC1FF")), (1, hex_rgb("#2F7BDD"))])
        rr(d, (80, 77, 96, 99), 2, fill=(255, 255, 255, 255))
        for y in (84, 89, 94):
            line(d, [(84, y), (92, y)], (50, 118, 215, 255), 2)
    elif kind == "download":
        d = badge_circle(c, [(0, hex_rgb("#9BF6A6")), (1, hex_rgb("#1FA348"))])
        draw_arrow_down(d, 88, 77, 99, 8, 18, 7, (255, 255, 255, 255))
        line(d, [(78, 100), (98, 100)], (255, 255, 255, 255), 2.6)
    elif kind == "desktop":
        d = badge_circle(c, [(0, hex_rgb("#8EE6F1")), (1, hex_rgb("#127F9C"))])
        rr(d, (77, 78, 99, 93), 3, outline=(255, 255, 255, 255), width=2.6)
        line(d, [(82, 98), (94, 98)], (255, 255, 255, 255), 2.6)
        line(d, [(88, 92), (88, 98)], (255, 255, 255, 255), 2.4)
    elif kind == "pc":
        d = badge_circle(c, [(0, hex_rgb("#9CD2FF")), (1, hex_rgb("#2860C9"))])
        rr(d, (77, 78, 99, 93), 3, outline=(255, 255, 255, 255), width=2.6)
        line(d, [(84, 99), (92, 99)], (255, 255, 255, 255), 3)
        line(d, [(88, 92), (88, 99)], (255, 255, 255, 255), 2.6)
    else:
        pass
    return c


def drive_icon():
    c = new()
    d = ImageDraw.Draw(c)
    shadow(c, (10, 36, 118, 96), radius=12, offset=(0, 4), blur=3, alpha=55)
    shape_grad(c, (10, 34, 118, 96), [(0.0, hex_rgb("#F7F9FC")), (0.5, hex_rgb("#CDD6E3")), (1.0, hex_rgb("#9DAABD"))], radius=12)
    rr(d, (10, 34, 118, 96), 12, outline=(92, 108, 130, 180), width=1.5)
    line(d, [(14, 58), (114, 58)], (70, 86, 112, 90), 2)
    gloss_band(c, (16, 37, 112, 51), radius=7, alpha=80)
    ellipse(d, (28, 70, 40, 82), fill=(57, 190, 102, 255))
    ellipse(d, (46, 70, 58, 82), fill=(255, 197, 62, 255))
    rr(d, (82, 70, 102, 82), 3, fill=(108, 122, 143, 190))
    return c


def file_page(color_top, color_bottom, outline, badge_fn=None, folded=True):
    c = new()
    d = ImageDraw.Draw(c)
    shadow(c, (22, 14, 106, 114), radius=10, offset=(0, 4), blur=3, alpha=50)
    # page with cut corner
    mask = Image.new("L", (W * S, W * S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([px(24), px(12), px(104), px(116)], radius=px(11), fill=255)
    shape_grad(c, (24, 12, 104, 116), [(0.0, color_top), (1.0, color_bottom)], radius=11, mask=mask)
    rr(d, (24, 12, 104, 116), 11, outline=outline, width=1.5)
    gloss_band(c, (28, 16, 100, 44), radius=8, alpha=44)
    if folded:
        poly(d, [(80, 12), (104, 36), (80, 36)], fill=(255, 255, 255, 170))
        poly(d, [(80, 12), (104, 36), (80, 36)], outline=outline)
    if badge_fn:
        badge_fn(c, d)
    return c


def label_file(letter, top, bottom, outline, letter_color=(255, 255, 255, 255), size=34):
    def badge(c, d):
        # white card inside
        if letter in ("P", "W", "X", "PDF"):
            shape_grad(c, (34, 48, 94, 102), [(0.0, (255, 255, 255, 240)), (1.0, (255, 255, 255, 190))], radius=8, opacity=0.92)
            text(d, 64, 75, letter if len(letter) < 3 else "P", 26 if len(letter) < 3 else 24,
                 (outline[0], outline[1], outline[2], 255), latin=True)
        else:
            for i, y in enumerate((58, 72, 86)):
                rr(d, (36, y, 92 - i * 14, y + 7), 3.5, fill=(255, 255, 255, 220))
    return file_page(top, bottom, outline, badge)


def file_generic():
    def badge(c, d):
        rr(d, (40, 58, 88, 80), 5, outline=(255, 255, 255, 230), width=3)
        line(d, [(48, 69), (80, 69)], (255, 255, 255, 230), 3)
    return file_page(hex_rgb("#DCE9F8"), hex_rgb("#9DB9DC"), (78, 107, 148, 190), badge)


def file_image():
    def badge(c, d):
        ellipse(d, (72, 48, 86, 62), fill=(255, 232, 120, 255))
        poly(d, [(32, 100), (54, 68), (68, 88), (79, 74), (96, 100)], fill=(255, 255, 255, 240))
        poly(d, [(36, 100), (58, 82), (72, 100)], fill=(255, 225, 170, 230))
    return file_page(hex_rgb("#8ED6FF"), hex_rgb("#2B88E6"), (20, 92, 172, 190), badge)


def file_video():
    def badge(c, d):
        ellipse(d, (46, 50, 94, 98), fill=(255, 255, 255, 235))
        poly(d, [(60, 60), (60, 88), (82, 74)], fill=(238, 108, 22, 255))
    return file_page(hex_rgb("#FFBE6A"), hex_rgb("#F0721D"), (162, 78, 14, 190), badge)


def file_audio():
    def badge(c, d):
        ellipse(d, (42, 82, 62, 98), fill=(255, 255, 255, 240))
        line(d, [(59, 88), (59, 56), (84, 48), (84, 80)], (255, 255, 255, 240), 5)
        ellipse(d, (74, 76, 90, 90), fill=(255, 255, 255, 240))
    return file_page(hex_rgb("#CBBDFF"), hex_rgb("#7A5AF0"), (70, 46, 170, 190), badge)


def file_archive():
    c = new()
    d = ImageDraw.Draw(c)
    shadow(c, (14, 16, 114, 112), radius=13, offset=(0, 4), blur=3, alpha=55)
    shape_grad(c, (14, 16, 114, 70), [(0.0, hex_rgb("#A5E2FF")), (1.0, hex_rgb("#3F9CF4"))], radius=12)
    shape_grad(c, (14, 58, 114, 112), [(0.0, hex_rgb("#56B5FF")), (1.0, hex_rgb("#1268D8"))], radius=12)
    rr(d, (14, 16, 114, 112), 12, outline=(7, 67, 153, 170), width=1.5)
    shape_grad(c, (56, 22, 68, 112), [(0.0, (255, 190, 90)), (0.5, (238, 74, 55)), (1.0, (188, 28, 38))], radius=4)
    for y in range(28, 108, 9):
        line(d, [(53, y), (71, y)], (255, 240, 210, 230), 2.6)
    return c


def file_iso():
    c = new()
    d = ImageDraw.Draw(c)
    shadow(c, (16, 16, 114, 112), radius=48, offset=(0, 4), blur=3, alpha=50)
    shape_grad(c, (16, 14, 112, 110), [(0.0, hex_rgb("#E9F2FF")), (0.45, hex_rgb("#9FB6D8")), (0.7, hex_rgb("#CFE0F5")), (1.0, hex_rgb("#849BBE"))], radius=46, vertical=False)
    ellipse(d, (26, 24, 102, 100), outline=(255, 255, 255, 190), width=6)
    ellipse(d, (48, 46, 80, 78), fill=(238, 245, 255, 255))
    ellipse(d, (55, 53, 73, 71), fill=(88, 108, 142, 255))
    ellipse(d, (31, 29, 57, 49), fill=(255, 255, 255, 150))
    return c


def build_file_icons():
    icons32 = {}
    icons32["file_folder"] = plain_folder(with_shadow=True)
    icons32["file_generic"] = file_generic()
    icons32["file_image"] = file_image()
    icons32["file_video"] = file_video()
    icons32["file_audio"] = file_audio()
    icons32["file_pdf"] = label_file("P", hex_rgb("#FF9A84"), hex_rgb("#E63B2E"), (150, 20, 22, 190))
    icons32["file_doc"] = label_file("W", hex_rgb("#8CC3FF"), hex_rgb("#2C7FE3"), (18, 80, 160, 190))
    icons32["file_xls"] = label_file("X", hex_rgb("#9BE8AC"), hex_rgb("#20A04C"), (12, 96, 43, 190))
    icons32["file_ppt"] = label_file("P", hex_rgb("#FFC07A"), hex_rgb("#EE7A21"), (150, 66, 10, 190))
    icons32["file_txt"] = label_file("T", hex_rgb("#E8EEF6"), hex_rgb("#9FB0C7"), (85, 104, 130, 180))
    icons32["file_code"] = label_file("<>", hex_rgb("#8295B1"), hex_rgb("#3F516B"), (25, 38, 58, 190))
    icons32["file_archive"] = file_archive()
    icons32["file_iso"] = file_iso()

    def exe_badge(c, d):
        rr(d, (34, 48, 94, 94), 8, fill=(255, 255, 255, 232))
        rr(d, (40, 54, 62, 66), 2, fill=(31, 123, 229, 255))
        rr(d, (67, 54, 88, 66), 2, fill=(255, 167, 47, 255))
        rr(d, (40, 72, 62, 86), 2, fill=(44, 177, 92, 255))
        rr(d, (67, 72, 88, 86), 2, fill=(238, 77, 60, 255))
    icons32["file_exe"] = file_page(hex_rgb("#C1DCFF"), hex_rgb("#5C8FD8"), (36, 78, 142, 190), exe_badge)

    out = {}
    for name, img in icons32.items():
        out[name] = save(img, name, size=32)
    return out


def app_icon():
    c = new()
    # rounded square background
    shape_grad(c, (4, 4, 124, 124), [(0.0, hex_rgb("#6ED0FF")), (0.45, hex_rgb("#2A8DF5")), (1.0, hex_rgb("#0B48B8"))], radius=26)
    gloss_band(c, (10, 8, 118, 62), radius=20, alpha=70)
    d = ImageDraw.Draw(c)
    rr(d, (4, 4, 124, 124), 26, outline=(255, 255, 255, 140), width=2)
    # archive box
    shadow(c, (24, 34, 104, 106), radius=12, offset=(0, 3), blur=3, alpha=70)
    shape_grad(c, (24, 30, 104, 58), [(0.0, hex_rgb("#D9F3FF")), (1.0, hex_rgb("#69B7FF"))], radius=10)
    shape_grad(c, (22, 48, 106, 108), [(0.0, hex_rgb("#9BDEFF")), (0.4, hex_rgb("#38A5FF")), (1.0, hex_rgb("#0C5CD2"))], radius=12)
    gloss_band(c, (26, 51, 102, 72), radius=8, alpha=60)
    rr(d, (22, 48, 106, 108), 12, outline=(5, 48, 128, 180), width=1.8)
    line(d, [(26, 56), (102, 56)], (6, 50, 130, 130), 2)
    # white card
    shape_grad(c, (31, 62, 52, 90), [(0.0, (255, 255, 255)), (1.0, (220, 240, 255))], radius=4)
    line(d, [(36, 70), (47, 70)], (68, 143, 230, 220), 2)
    line(d, [(36, 78), (45, 78)], (68, 143, 230, 220), 2)
    # red zipper
    shape_grad(c, (58, 48, 70, 108), [(0.0, (255, 197, 98)), (0.5, (245, 86, 62)), (1.0, (196, 30, 40))], radius=4)
    for y in range(50, 106, 7):
        line(d, [(56, y), (72, y)], (255, 244, 218, 235), 2.2)
    shape_grad(c, (57, 62, 71, 82), [(0.0, (255, 252, 232)), (0.5, (255, 215, 105)), (1.0, (228, 152, 20))], radius=4)
    rr(d, (57, 62, 71, 82), 4, outline=(135, 72, 10, 180), width=1.2)
    # sparkle
    poly(d, [(101, 16), (104, 25), (113, 28), (104, 31), (101, 40), (98, 31), (89, 28), (98, 25)], fill=(255, 250, 214, 250))
    return c


def main():
    tool_add(); tool_extract(); tool_delete(); tool_toolbox(); tool_video(); tool_image(); tool_pdf()
    for kind in ("contacts", "links", "video", "search", "image", "doc", "download", "desktop", "pc"):
        save(tree_icon(kind), "tree_" + kind, size=32)
    save(plain_folder(with_shadow=False), "tree_plain", size=32)
    save(drive_icon(), "tree_drive", size=32)
    save(plain_folder(with_shadow=True), "folder", size=32)
    files = build_file_icons()

    app = app_icon()
    app.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "app_256.png"))
    app.resize((64, 64), Image.LANCZOS).save(os.path.join(OUT, "logo.png"))
    app.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "app.ico"),
                                               sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])

    # contact sheet for quick visual review
    names = ["tool_add", "tool_extract", "tool_delete", "tool_toolbox", "tool_video", "tool_image", "tool_pdf"]
    names_small = ["tree_contacts", "tree_links", "tree_video", "tree_search", "tree_image", "tree_doc", "tree_download",
                   "tree_desktop", "tree_pc", "tree_drive", "tree_plain"]
    names_files = sorted(files.keys())
    sheet = Image.new("RGBA", (7 * 140, 140 + 4 * 60), (245, 249, 255, 255))
    for i, n in enumerate(names):
        im = Image.open(os.path.join(ICONS, n + ".png")).resize((112, 112), Image.LANCZOS)
        sheet.alpha_composite(im, (i * 140 + 14, 14))
    for i, n in enumerate(names_small):
        im = Image.open(os.path.join(ICONS, n + ".png")).resize((40, 40), Image.LANCZOS)
        sheet.alpha_composite(im, ((i % 7) * 140 + 40, 146 + (i // 7) * 60 + 10))
    for i, n in enumerate(names_files):
        im = Image.open(os.path.join(ICONS, n + ".png")).resize((40, 40), Image.LANCZOS)
        sheet.alpha_composite(im, ((i % 7) * 140 + 40, 270 + (i // 7) * 60 + 10))
    sheet.save(os.path.join(OUT, "_contact_sheet.png"))
    print("Generated assets in", OUT)


if __name__ == "__main__":
    main()
