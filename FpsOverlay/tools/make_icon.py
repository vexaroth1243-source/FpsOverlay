"""FPS Overlay simgesi: siber-fütüristik çentikli gösterge halkası + ibre.
Site (og.png) ile aynı dil: gece lacivert zemin, cyan çentikler, ucunda amber/turuncu sinyal.
Gerekli: Pillow, numpy.  Çıktı: app.ico, app_256.png, site_icon_192.png, site_favicon_64.png, preview.png
"""
import math, struct, io, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

SS = 4  # süper örnekleme
CYAN = (53, 221, 242); AMBER = (255, 181, 71); SIGNAL = (255, 106, 61)

def lerp(a, b, t): return tuple(int(a[i] + (b[i]-a[i])*t) for i in range(len(a)))

def gradient(N, c0, c1, angle_deg=90):
    y, x = np.mgrid[0:N, 0:N].astype(np.float32)
    a = math.radians(angle_deg)
    t = np.clip(((x/N - .5)*math.cos(a) + (y/N - .5)*math.sin(a)) + .5, 0, 1)[..., None]
    c0 = np.array(c0, np.float32); c1 = np.array(c1, np.float32)
    return Image.fromarray((c0 + (c1-c0)*t).astype(np.uint8), "RGBA")

def blank(N): return Image.new("RGBA", (N, N), (0, 0, 0, 0))

def blob(N, box, color, blur):
    L = blank(N); ImageDraw.Draw(L).ellipse(box, fill=color)
    return L.filter(ImageFilter.GaussianBlur(blur))

def render(S, small):
    N = S*SS
    c = N/2
    r = int(N*0.225)
    tile = Image.new("L", (N, N), 0)
    ImageDraw.Draw(tile).rounded_rectangle([0, 0, N-1, N-1], r, fill=255)

    # --- zemin: gece laciverti + soğuk ışıma ---
    base = gradient(N, (20, 34, 56, 255), (6, 10, 20, 255), 75)
    if not small:
        base = Image.alpha_composite(base, blob(N, [N*.35, -N*.45, N*1.25, N*.5], (53, 221, 242, 45), N*.14))
        base = Image.alpha_composite(base, blob(N, [-N*.3, N*.6, N*.55, N*1.3], (146, 112, 255, 55), N*.14))
    img = Image.composite(base, blank(N), tile)

    # --- çentik halkası ---
    n = 11 if small else 27
    r_out = N*(0.385 if small else 0.375)
    r_in = N*(0.255 if small else 0.275)
    tw = N*(0.095 if small else 0.034)        # çentik kalınlığı
    start, sweep = 135, 270
    fill = 0.74
    last = round(fill*(n-1))

    def tick_poly(i, extra=0.0, wmul=1.0):
        a = math.radians(start + sweep*i/(n-1))
        ca, sa = math.cos(a), math.sin(a)
        px, py = -sa, ca
        ro = r_out + N*extra; hw = tw*wmul/2
        return [(c+ca*r_in+px*hw, c+sa*r_in+py*hw), (c+ca*ro+px*hw, c+sa*ro+py*hw),
                (c+ca*ro-px*hw, c+sa*ro-py*hw), (c+ca*r_in-px*hw, c+sa*r_in-py*hw)]

    glow = blank(N); body = blank(N)
    gd, bd = ImageDraw.Draw(glow), ImageDraw.Draw(body)
    for i in range(n):
        if i > last:
            bd.polygon(tick_poly(i), fill=(190, 215, 245, 52 if not small else 70))
            continue
        t = i/last
        if i == last:
            col, ex, wm = SIGNAL, 0.03, 1.25
        elif i >= last-2:
            col, ex, wm = AMBER, 0.0, 1.0
        else:
            col, ex, wm = CYAN, 0.0, 1.0
        bd.polygon(tick_poly(i, ex, wm), fill=col+(255,))
        gd.polygon(tick_poly(i, ex, wm), fill=col+(190,))
    if not small:
        img = Image.alpha_composite(img, glow.filter(ImageFilter.GaussianBlur(N*.022)))
    img = Image.alpha_composite(img, body)

    # --- ince iç halka (og.png'deki noktalı daire) ---
    if not small:
        ring = blank(N); rr = N*0.215
        d = ImageDraw.Draw(ring)
        for k in range(72):
            a = math.radians(k*5)
            x, y = c+rr*math.cos(a), c+rr*math.sin(a)
            d.ellipse([x-N*.004, y-N*.004, x+N*.004, y+N*.004], fill=(190, 215, 245, 70))
        img = Image.alpha_composite(img, ring)

    # --- ibre: son çentiğe bakar ---
    a = math.radians(start + sweep*last/(n-1))
    ca, sa = math.cos(a), math.sin(a)
    px, py = -sa, ca
    tip = N*(0.235 if small else 0.215)
    hw = N*(0.075 if small else 0.05)
    tail = N*(0.075 if small else 0.06)
    needle = [(c+ca*tip, c+sa*tip), (c+px*hw, c+py*hw), (c-ca*tail, c-sa*tail), (c-px*hw, c-py*hw)]
    nl = blank(N); ImageDraw.Draw(nl).polygon(needle, fill=(255, 255, 255, 255))
    if not small:
        ng = blank(N); ImageDraw.Draw(ng).polygon(needle, fill=CYAN+(150,))
        img = Image.alpha_composite(img, ng.filter(ImageFilter.GaussianBlur(N*.02)))
    img = Image.alpha_composite(img, nl)
    # turuncu uç
    cap = blank(N)
    tp = (c+ca*tip, c+sa*tip); m1 = (c+ca*tip*0.55+px*hw*0.45, c+sa*tip*0.55+py*hw*0.45)
    m2 = (c+ca*tip*0.55-px*hw*0.45, c+sa*tip*0.55-py*hw*0.45)
    ImageDraw.Draw(cap).polygon([tp, m1, m2], fill=SIGNAL+(255,))
    img = Image.alpha_composite(img, cap)

    # --- hub ---
    hr = N*(0.07 if small else 0.052)
    hub = blank(N); d = ImageDraw.Draw(hub)
    d.ellipse([c-hr, c-hr, c+hr, c+hr], fill=(8, 14, 26, 255), outline=CYAN+(255,), width=max(1, int(N*(0.022 if small else 0.014))))
    if not small:
        ir = hr*0.38
        d.ellipse([c-ir, c-ir, c+ir, c+ir], fill=SIGNAL+(255,))
    img = Image.alpha_composite(img, hub)

    # --- cam parlaması + cyan iç kenar ---
    if not small:
        shine = blank(N)
        ImageDraw.Draw(shine).ellipse([-N*.2, -N*.65, N*1.2, N*.38], fill=(255, 255, 255, 16))
        img = Image.alpha_composite(img, Image.composite(shine, blank(N), tile))
        rim = blank(N)
        ImageDraw.Draw(rim).rounded_rectangle([1, 1, N-2, N-2], r, outline=CYAN+(70,), width=max(2, int(N*.008)))
        img = Image.alpha_composite(img, rim)

    out = Image.composite(img, blank(N), tile)
    return out.resize((S, S), Image.LANCZOS)

SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
frames = {s: render(s, small=(s <= 32)) for s in SIZES}

def png_bytes(im):
    b = io.BytesIO(); im.save(b, "PNG"); return b.getvalue()

def dib_bytes(im):
    w, h = im.size
    px = np.array(im, np.uint8)
    bgra = px[..., [2, 1, 0, 3]][::-1].tobytes()
    hdr = struct.pack("<IiiHHIIiiII", 40, w, h*2, 1, 32, 0, len(bgra), 0, 0, 0, 0)
    return hdr + bgra + bytes(((w + 31)//32)*4*h)

entries = [(s, png_bytes(frames[s]) if s >= 64 else dib_bytes(frames[s])) for s in SIZES]
out = io.BytesIO()
out.write(struct.pack("<HHH", 0, 1, len(entries)))
offset = 6 + 16*len(entries)
for s, data in entries:
    out.write(struct.pack("<BBBBHHII", 0 if s >= 256 else s, 0 if s >= 256 else s, 0, 0, 1, 32, len(data), offset))
    offset += len(data)
for _, data in entries: out.write(data)

outdir = sys.argv[1] if len(sys.argv) > 1 else "."
open(f"{outdir}/app.ico", "wb").write(out.getvalue())
frames[256].save(f"{outdir}/app_256.png")
render(192, small=False).save(f"{outdir}/site_icon_192.png")
render(64, small=False).save(f"{outdir}/site_favicon_64.png")

sheet = Image.new("RGBA", (640, 300), (8, 13, 24, 255))
sheet.paste(Image.new("RGBA", (640, 100), (235, 238, 242, 255)), (0, 200))
sheet.alpha_composite(frames[128], (16, 16))
x = 170
for s in (96, 64, 48, 32, 24, 16):
    sheet.alpha_composite(frames[s], (x, 60 if s >= 48 else 80)); x += s + 18
x = 170
for s in (96, 64, 48, 32, 24, 16):
    sheet.alpha_composite(frames[s], (x, 202)); x += s + 18
sheet.save(f"{outdir}/preview.png")
print("ok", len(out.getvalue()), "bytes")
