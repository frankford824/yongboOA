from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
APP_PNG = ROOT / "src" / "YongboOA.App" / "Assets" / "app.png"
OUT_DIR = Path(__file__).resolve().parent / "assets"
OUT_DIR.mkdir(parents=True, exist_ok=True)


def load_font(size: int, bold: bool = False):
    candidates = (
        [
            r"C:\Windows\Fonts\msyhbd.ttc",
            r"C:\Windows\Fonts\simhei.ttf",
            r"C:\Windows\Fonts\segoeuib.ttf",
        ]
        if bold
        else [
            r"C:\Windows\Fonts\msyh.ttc",
            r"C:\Windows\Fonts\segoeui.ttf",
        ]
    )
    for p in candidates:
        if Path(p).exists():
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def rounded_icon(size: int, radius: int) -> Image.Image:
    src = Image.open(APP_PNG).convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, size - 1, size - 1), radius=radius, fill=255)
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.paste(src, (0, 0), mask)
    return out


def make_wizard_banner():
    w, h = 328, 628
    img = Image.new("RGBA", (w, h), (18, 20, 26, 255))
    px = img.load()

    # Deep slate gradient with subtle crimson warmth at top
    for y in range(h):
        t = y / (h - 1)
        r = int(27 - 10 * t)
        g = int(22 - 5 * t)
        b = int(28 - 4 * t)
        for x in range(w):
            px[x, y] = (r, g, b, 255)

    # Ambient crimson glow
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse((34, 48, 294, 308), fill=(214, 38, 50, 90))
    gd.ellipse((74, 390, 380, 660), fill=(180, 32, 46, 36))
    glow = glow.filter(ImageFilter.GaussianBlur(48))
    img = Image.alpha_composite(img, glow)

    # Translucent overlay layer (properly alpha-composited)
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    od.rectangle((0, 0, w, 5), fill=(220, 46, 58, 255))
    od.line([(w - 1, 0), (w - 1, h)], fill=(255, 255, 255, 24), width=1)

    pills = [
        "自定义目录与快捷方式",
        "完整注册表与系统卸载",
        "签名验签 · 自动热更新",
    ]
    py = 368
    for _ in pills:
        od.rounded_rectangle(
            (30, py, w - 30, py + 40),
            radius=10,
            fill=(255, 255, 255, 16),
            outline=(255, 255, 255, 30),
            width=1,
        )
        od.ellipse((46, py + 16, 54, py + 24), fill=(230, 68, 78, 255))
        py += 52
    img = Image.alpha_composite(img, overlay)

    # App icon with soft shadow
    icon_sz = 112
    ix = (w - icon_sz) // 2
    iy = 112
    shadow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        (ix - 2, iy + 8, ix + icon_sz + 2, iy + icon_sz + 12),
        radius=26,
        fill=(0, 0, 0, 125),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(14))
    img = Image.alpha_composite(img, shadow)

    icon = rounded_icon(icon_sz, radius=24)
    img.paste(icon, (ix, iy), icon)

    # Crisp typography on alpha-composited text layer
    text_layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    td = ImageDraw.Draw(text_layer)
    f_title = load_font(30, bold=True)
    f_sub = load_font(13, bold=False)
    f_tag = load_font(14, bold=False)
    f_foot = load_font(12, bold=False)

    title = "永箔工作台"
    tb = td.textbbox((0, 0), title, font=f_title)
    td.text(((w - (tb[2] - tb[0])) // 2, 248), title, font=f_title, fill=(248, 250, 252, 255))

    sub = "YONGBO OA · WINDOWS"
    sb = td.textbbox((0, 0), sub, font=f_sub)
    td.text(((w - (sb[2] - sb[0])) // 2, 294), sub, font=f_sub, fill=(235, 162, 168, 225))

    py = 368
    for text in pills:
        td.text((66, py + 10), text, font=f_tag, fill=(236, 240, 246, 245))
        py += 52

    foot = "永箔科技 · 桌面协作工作台"
    fb = td.textbbox((0, 0), foot, font=f_foot)
    td.text(((w - (fb[2] - fb[0])) // 2, h - 42), foot, font=f_foot, fill=(156, 164, 178, 220))

    img = Image.alpha_composite(img, text_layer)
    img.convert("RGB").save(OUT_DIR / "wizard-banner.bmp", format="BMP")


def make_wizard_small():
    sz = 110
    img = Image.new("RGBA", (sz, sz), (255, 255, 255, 255))
    icon = rounded_icon(86, radius=18)
    img.paste(icon, (12, 12), icon)
    img.convert("RGB").save(OUT_DIR / "wizard-small.bmp", format="BMP")


if __name__ == "__main__":
    make_wizard_banner()
    make_wizard_small()
    print("Generated clean installer assets.")
