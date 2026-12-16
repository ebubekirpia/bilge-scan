#!/usr/bin/env python3
"""
Sora değişken yazı tipinden (OFL 1.1) sabit SemiBold (wght=600) örneği üretir.
Avalonia değişken yazı tipi eksenlerini uygulamadığı için başlıklarda gerçek 600 ağırlığı bu dosyayla sağlanır.
Creates a static SemiBold (wght=600) instance from the Sora variable font (OFL 1.1). Avalonia does not apply
variable-font axes, so headings use this file to get a true 600 weight.

Kaynak / source: https://github.com/google/fonts/tree/main/ofl/sora  ("Sora[wght].ttf")
Kullanım / usage: python3 tools/fonts/make_sora_semibold.py "<Sora[wght].ttf>" src/BilgeScan.App/Assets/Fonts/Sora-SemiBold.ttf
Gerekli / requires: fontTools (pip install fonttools)
"""
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont


def main():
    src, out = sys.argv[1], sys.argv[2]
    font = TTFont(src)
    static = instantiateVariableFont(font, {"wght": 600}, updateFontNames=True)
    static["OS/2"].usWeightClass = 600
    static.save(out)
    print(f"{out}: wght=600")


if __name__ == "__main__":
    main()
