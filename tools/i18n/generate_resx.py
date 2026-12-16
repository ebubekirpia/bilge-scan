#!/usr/bin/env python3
"""
tools/i18n/strings.tsv dosyasından .resx kaynaklarını üretir (tek kaynak, eksik çeviri olmaz).
Generates .resx files from tools/i18n/strings.tsv (single source of truth for translations).

Kullanım / Usage: python3 tools/i18n/generate_resx.py
Yeni dil eklemek için TSV'ye bir sütun ekleyin (ör. "de") ve LANGS'e ekleyin.
To add a language, add a TSV column (e.g. "de") and list it in LANGS.
"""
import csv
from pathlib import Path
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[2]
TSV = ROOT / "tools" / "i18n" / "strings.tsv"
OUT = ROOT / "src" / "BilgeScan.App" / "Localization"
NEUTRAL = "en"
LANGS = ["en", "tr"]

HEADER = """<?xml version="1.0" encoding="utf-8"?>
<!-- OTOMATİK ÜRETİLMİŞTİR — tools/i18n/strings.tsv dosyasını düzenleyin.
     AUTO-GENERATED — edit tools/i18n/strings.tsv instead. -->
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
"""


def main():
    with TSV.open(encoding="utf-8", newline="") as fh:
        rows = list(csv.DictReader(fh, delimiter="\t", quoting=csv.QUOTE_NONE))
    keys = [r["key"] for r in rows]
    assert len(keys) == len(set(keys)), "Yinelenen anahtar / duplicate key"
    OUT.mkdir(parents=True, exist_ok=True)
    for lang in LANGS:
        missing = [r["key"] for r in rows if not (r.get(lang) or "").strip()]
        assert not missing, f"{lang}: eksik çeviri / missing translations: {missing}"
        name = "Strings.resx" if lang == NEUTRAL else f"Strings.{lang}.resx"
        body = "".join(
            f'  <data name="{escape(r["key"])}" xml:space="preserve"><value>{escape(r[lang])}</value></data>\n'
            for r in rows)
        (OUT / name).write_text(HEADER + body + "</root>\n", encoding="utf-8")
        print(f"{name}: {len(rows)} anahtar / keys")


if __name__ == "__main__":
    main()
