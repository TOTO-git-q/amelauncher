"""Draws the plates of the song select page of the dual cabinet (runtime/art/side-*.png).

    python tools/side_buttons.py [preview.png]

apart: 各玩各的, together: 拼机, and why joining has to wait: wait (the other one is busy), uneven (another track).
Pixel plates like the game's own BACK / NEXT, 300 x 96 units on a 1080 ring. Needs pillow, fonttools, brotli.
"""
import io, pathlib, sys
from fontTools.ttLib import TTFont
from PIL import Image, ImageDraw, ImageFont

ROOT = pathlib.Path(__file__).resolve().parent.parent
W, H, UP = 100, 32, 3                     # drawn in big pixels, like the stock ones
RIM, WHITE = (58, 16, 110, 255), (255, 255, 255, 255)
PINK, BLUE = (255, 77, 148, 255), (52, 120, 255, 255)
PERSON = ['..####..', '.######.', '.######.', '.######.', '..####..', '........', '.######.', '########', '########']


def font():
    f = TTFont(ROOT / 'launcher/ui/kit/fonts/zpix.woff2'); f.flavor = None
    out = io.BytesIO(); f.save(out); out.seek(0)
    return ImageFont.truetype(out, 12)


ZPIX = font()


def words(text):
    box = ZPIX.getbbox(text)
    im = Image.new('1', (box[2] - box[0] + 1, box[3] - box[1]))
    d = ImageDraw.Draw(im); d.fontmode = '1'
    for bold in (0, 1): d.text((bold - box[0], -box[1]), text, font=ZPIX, fill=1)
    return im


def person():
    im = Image.new('1', (len(PERSON[0]), len(PERSON)))
    for y, row in enumerate(PERSON):
        for x, c in enumerate(row): im.putpixel((x, y), c == '#')
    return im


def outlined(im, mask, at, ink, rim):
    d = ImageDraw.Draw(im)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1): d.bitmap((at[0] + dx, at[1] + dy), mask, fill=rim)
    d.bitmap(at, mask, fill=ink)


def plate(face, light, shade):
    im = Image.new('RGBA', (W, H)); d = ImageDraw.Draw(im)
    def body(x0, y0, x1, y1, fill):       # corners stepped by hand, no anti-aliasing
        d.rectangle((x0 + 3, y0, x1 - 3, y1), fill=fill)
        d.rectangle((x0 + 1, y0 + 1, x1 - 1, y1 - 1), fill=fill)
        d.rectangle((x0, y0 + 3, x1, y1 - 3), fill=fill)
    body(0, 0, W - 1, H - 1, RIM)
    body(2, 2, W - 3, H - 5, shade)
    body(2, 2, W - 3, H - 7, face)
    d.rectangle((6, 3, W - 7, 3), fill=light)
    return im


def draw(name, text, face, light, shade, ink, people=()):
    im, mask, one = plate(face, light, shade), words(text), person()
    icon = max((x for x, _ in people), default=-14) + 8
    left = (W - (icon + 6 + mask.width)) // 2 if people else (W - mask.width) // 2
    for x, colour in people: outlined(im, one, (left + x, 10), colour, WHITE)
    if name == 'apart': ImageDraw.Draw(im).line((left + 12, 8, left + 12, 20), fill=RIM)
    outlined(im, mask, (left + icon + 6 if people else left, (H - 4 - mask.height) // 2 + 1), ink, WHITE)
    big = im.resize((W * UP, H * UP), Image.NEAREST)
    big.save(ROOT / f'runtime/art/side-{name}.png', optimize=True)
    return big


if __name__ == '__main__':
    (ROOT / 'runtime/art').mkdir(exist_ok=True)
    grey = (214, 206, 230, 255), (238, 234, 246, 255), (176, 164, 204, 255), (104, 88, 140, 255)
    made = [
        draw('apart', '各玩各的', (160, 243, 236, 255), (232, 255, 252, 255), (92, 200, 208, 255), RIM, ((0, PINK), (17, BLUE))),
        draw('together', '拼机', (255, 226, 92, 255), (255, 248, 196, 255), (240, 176, 44, 255), RIM, ((0, PINK), (9, BLUE))),
        draw('wait', '拼机 等对方', *grey), draw('uneven', '拼机 曲数不同', *grey)]
    if len(sys.argv) > 1:
        sheet = Image.new('RGBA', (W * UP + 40, (H * UP + 20) * len(made) + 20), (240, 156, 236, 255))
        for i, im in enumerate(made): sheet.alpha_composite(im, (20, 20 + i * (H * UP + 20)))
        sheet.save(sys.argv[1])
