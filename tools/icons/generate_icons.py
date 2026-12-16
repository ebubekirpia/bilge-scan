#!/usr/bin/env python3
"""
Lucide SVG ikonlarını Avalonia StreamGeometry kaynaklarına dönüştürür.
Converts Lucide SVG icons into Avalonia StreamGeometry resources.

Kullanım / Usage:
    python3 tools/icons/generate_icons.py <lucide-checkout>/icons src/BilgeScan.App/Themes/Icons.axaml

Lucide: ISC License, https://lucide.dev — bkz. THIRD-PARTY-NOTICES.md
Tüm ikonlar 24x24 görünüm alanında, 2px çizgi kalınlığında tasarlanmıştır;
uygulama bunları Stroke ile (dolgu olmadan) çizer.
"""
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

# Uygulama anahtarı -> Lucide ikon adı / app key -> lucide icon name
ICONS = {
    "Scan": "scan-line",
    "Import": "import",
    "SavePdf": "file-down",
    "SaveImage": "image-down",
    "RotateCw": "rotate-cw",
    "RotateCcw": "rotate-ccw",
    "Crop": "crop",
    "Enhance": "wand-sparkles",
    "Ocr": "scan-text",
    "Delete": "trash",
    "Undo": "undo-2",
    "Redo": "redo-2",
    "Heart": "heart",
    "Settings": "settings",
    "Info": "info",
    "ZoomIn": "zoom-in",
    "ZoomOut": "zoom-out",
    "FitPage": "maximize",
    "FitWidth": "move-horizontal",
    "PanelLeft": "panel-left",
    "PanelRight": "panel-right",
    "Pages": "files",
    "FileScan": "file-scan",
    "Close": "x",
    "ChevronLeft": "chevron-left",
    "ChevronRight": "chevron-right",
    "Sun": "sun",
    "Moon": "moon",
    "Monitor": "monitor",
    "Languages": "languages",
    "Lock": "lock",
    "ArrowRight": "arrow-right",
    "Check": "check",
    "RefreshCw": "refresh-cw",
    "Print": "printer",
    "LayoutGrid": "layout-grid",
    "PanelRightClose": "panel-right-close",
    "Sliders": "sliders-horizontal",
    "Ellipsis": "ellipsis",
    "Layers": "layers",
    "ChevronDown": "chevron-down",
    "ChevronUp": "chevron-up",
    "FileOutput": "file-output",
    "Separator": "separator-horizontal",
    "FileClock": "file-clock",
    "FileWarning": "file-exclamation-point",
}

NS = "{http://www.w3.org/2000/svg}"


def f(v: str) -> str:
    x = float(v)
    return str(int(x)) if x.is_integer() else repr(round(x, 4))


def circle(cx, cy, r):
    cx, cy, r = float(cx), float(cy), float(r)
    return (f"M{f(str(cx - r))} {f(str(cy))} "
            f"A{f(str(r))} {f(str(r))} 0 1 0 {f(str(cx + r))} {f(str(cy))} "
            f"A{f(str(r))} {f(str(r))} 0 1 0 {f(str(cx - r))} {f(str(cy))} Z")


def ellipse(cx, cy, rx, ry):
    cx, cy, rx, ry = map(float, (cx, cy, rx, ry))
    return (f"M{f(str(cx - rx))} {f(str(cy))} "
            f"A{f(str(rx))} {f(str(ry))} 0 1 0 {f(str(cx + rx))} {f(str(cy))} "
            f"A{f(str(rx))} {f(str(ry))} 0 1 0 {f(str(cx - rx))} {f(str(cy))} Z")


def rect(x, y, w, h, rx=None, ry=None):
    x, y, w, h = map(float, (x, y, w, h))
    rx = float(rx) if rx is not None else (float(ry) if ry is not None else 0.0)
    ry = float(ry) if ry is not None else rx
    if rx == 0:
        return f"M{f(str(x))} {f(str(y))} h{f(str(w))} v{f(str(h))} h{f(str(-w))} Z"
    return (f"M{f(str(x + rx))} {f(str(y))} H{f(str(x + w - rx))} "
            f"A{f(str(rx))} {f(str(ry))} 0 0 1 {f(str(x + w))} {f(str(y + ry))} V{f(str(y + h - ry))} "
            f"A{f(str(rx))} {f(str(ry))} 0 0 1 {f(str(x + w - rx))} {f(str(y + h))} H{f(str(x + rx))} "
            f"A{f(str(rx))} {f(str(ry))} 0 0 1 {f(str(x))} {f(str(y + h - ry))} V{f(str(y + ry))} "
            f"A{f(str(rx))} {f(str(ry))} 0 0 1 {f(str(x + rx))} {f(str(y))} Z")


def points(pts: str, close: bool):
    nums = pts.replace(",", " ").split()
    pairs = [(nums[i], nums[i + 1]) for i in range(0, len(nums), 2)]
    d = f"M{pairs[0][0]} {pairs[0][1]} " + " ".join(f"L{a} {b}" for a, b in pairs[1:])
    return d + (" Z" if close else "")


NUM = re.compile(r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")


def absolutize_start(d: str) -> str:
    """
    Her SVG <path> kendi başına (0,0)'dan başlar; birleştirildiğinde baştaki göreli
    'm' komutu önceki noktaya göre yorumlanır. Bu nedenle baştaki 'm x y' -> 'M x y l ...'
    Each <path> starts at (0,0); when merged, a leading relative 'm' would become relative
    to the previous point, so we rewrite it to an absolute move followed by relative lineto.
    """
    d = d.strip()
    if not d.startswith("m"):
        return d
    rest = d[1:]
    m1 = NUM.search(rest)
    m2 = NUM.search(rest, m1.end())
    x, y = m1.group(), m2.group()
    tail = rest[m2.end():].lstrip(" ,")
    if tail and (tail[0].isdigit() or tail[0] in "-+."):
        tail = "l" + tail
    return f"M{x} {y} {tail}".strip()


def convert(svg_path: Path) -> str:
    root = ET.parse(svg_path).getroot()
    parts = []
    for el in root.iter():
        tag = el.tag.replace(NS, "")
        a = el.attrib
        if tag == "path":
            parts.append(absolutize_start(a["d"]))
        elif tag == "line":
            parts.append(f"M{a['x1']} {a['y1']} L{a['x2']} {a['y2']}")
        elif tag == "circle":
            parts.append(circle(a["cx"], a["cy"], a["r"]))
        elif tag == "ellipse":
            parts.append(ellipse(a["cx"], a["cy"], a["rx"], a["ry"]))
        elif tag == "rect":
            parts.append(rect(a.get("x", "0"), a.get("y", "0"), a["width"], a["height"], a.get("rx"), a.get("ry")))
        elif tag == "polyline":
            parts.append(points(a["points"], close=False))
        elif tag == "polygon":
            parts.append(points(a["points"], close=True))
        elif tag in ("svg", "g", "title", "desc"):
            continue
        else:
            raise ValueError(f"{svg_path.name}: desteklenmeyen öğe / unsupported element <{tag}>")
    return " ".join(parts)


def main():
    icons_dir, out = Path(sys.argv[1]), Path(sys.argv[2])
    lines = [
        '<ResourceDictionary xmlns="https://github.com/avaloniaui"',
        '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        "  <!-- OTOMATİK ÜRETİLMİŞTİR — elle düzenlemeyin. tools/icons/generate_icons.py",
        "       AUTO-GENERATED — do not edit by hand.",
        "       Kaynak / Source: Lucide (ISC License) https://lucide.dev -->",
    ]
    for key, name in ICONS.items():
        d = convert(icons_dir / f"{name}.svg")
        lines.append(f'  <StreamGeometry x:Key="Icon.{key}">{d}</StreamGeometry>')
    lines.append("</ResourceDictionary>")
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"{len(ICONS)} ikon yazıldı / icons written -> {out}")


if __name__ == "__main__":
    main()
