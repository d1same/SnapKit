"""Generate crisp Microsoft Store MSIX tile & logo PNGs matching Assets/snapkit.ico."""

from pathlib import Path
from PIL import Image, ImageDraw

OUT_DIR = Path(__file__).resolve().parents[1] / "store" / "Assets"
OUT_DIR.mkdir(parents=True, exist_ok=True)

BG = (17, 17, 17, 255)
TILE_BG = (21, 21, 21, 255)
WHITE = (244, 244, 245, 255)


def render_mark(size: int, rounded_bg: bool = True) -> Image.Image:
    """2x supersampled SnapKit crop-marks icon."""
    s = size * 2
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    if rounded_bg:
        rad = max(4, s // 5)
        d.rounded_rectangle((0, 0, s - 1, s - 1), radius=rad, fill=BG)

    thickness = max(2, round(s / 14))
    inset = max(4, round(s * 0.21))
    arm = max(6, round(s * 0.24))

    def rect(x0, y0, x1, y1):
        d.rectangle((x0, y0, x1 - 1, y1 - 1), fill=WHITE)

    # Top-left
    rect(inset, inset, inset + thickness, inset + arm)
    rect(inset, inset, inset + arm, inset + thickness)
    # Top-right
    rect(s - inset - thickness, inset, s - inset, inset + arm)
    rect(s - inset - arm, inset, s - inset, inset + thickness)
    # Bottom-left
    rect(inset, s - inset - arm, inset + thickness, s - inset)
    rect(inset, s - inset - thickness, inset + arm, s - inset)
    # Bottom-right
    rect(s - inset - thickness, s - inset - arm, s - inset, s - inset)
    rect(s - inset - arm, s - inset - thickness, s - inset, s - inset)

    return img.resize((size, size), Image.Resampling.LANCZOS)


def render_tile(width: int, height: int, icon_ratio: float = 0.56) -> Image.Image:
    canvas = Image.new("RGBA", (width, height), TILE_BG)
    icon_size = max(16, int(round(min(width, height) * icon_ratio)))
    mark = render_mark(icon_size, rounded_bg=True)
    x = (width - icon_size) // 2
    y = (height - icon_size) // 2
    canvas.alpha_composite(mark, (x, y))
    return canvas


def main():
    # Required MSIX manifest assets + high-DPI scale/unplated variants
    outputs = {
        "StoreLogo.png": render_mark(50, rounded_bg=True),
        "StoreLogo.scale-200.png": render_mark(100, rounded_bg=True),
        "StoreLogo.scale-400.png": render_mark(200, rounded_bg=True),
        "Square44x44Logo.png": render_mark(44, rounded_bg=True),
        "Square44x44Logo.scale-200.png": render_mark(88, rounded_bg=True),
        "Square44x44Logo.targetsize-24_altform-unplated.png": render_mark(24, rounded_bg=True),
        "Square44x44Logo.targetsize-32_altform-unplated.png": render_mark(32, rounded_bg=True),
        "Square44x44Logo.targetsize-48_altform-unplated.png": render_mark(48, rounded_bg=True),
        "Square44x44Logo.targetsize-256_altform-unplated.png": render_mark(256, rounded_bg=True),
        "Square150x150Logo.png": render_tile(150, 150, 0.56),
        "Square150x150Logo.scale-200.png": render_tile(300, 300, 0.56),
        "Wide310x150Logo.png": render_tile(310, 150, 0.58),
        "Wide310x150Logo.scale-200.png": render_tile(620, 300, 0.58),
        "Square310x310Logo.png": render_tile(310, 310, 0.44),
        # Partner Center Store Listing 300x300 App Icon (upload in Store Listings -> Logos)
        "PartnerCenter-300x300.png": render_mark(300, rounded_bg=True),
    }

    for name, img in outputs.items():
        path = OUT_DIR / name
        img.save(path, "PNG", optimize=True)
        print(f"Wrote {path.relative_to(OUT_DIR.parents[1])} ({img.size[0]}x{img.size[1]})")


if __name__ == "__main__":
    main()
