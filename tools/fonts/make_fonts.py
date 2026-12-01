"""Cut the game's fonts down to the characters it shows.

The UI uses the Noto Sans family (SIL Open Font License): Latin (also Vietnamese and Indonesian), Korean,
Japanese, Traditional Chinese and Thai. The full fonts are 30+ MB together, so this keeps, per font, only
the characters of its languages' strings in Assets/Karambol/Localization/Source/UI.tsv (plus basic Latin
and punctuation), at the regular weight. Run it again after changing the strings, then import them in
Unity (the font assets in Assets/Karambol/UI/Fonts pick the new files up).

Usage:
    python tools/fonts/make_fonts.py <folder with the downloaded fonts>

Download into that folder, from https://github.com/google/fonts/tree/main/ofl :
    NotoSans.ttf      (notosans/NotoSans[wdth,wght].ttf)
    NotoSansKR.ttf    (notosanskr/NotoSansKR[wght].ttf)
    NotoSansJP.ttf    (notosansjp/NotoSansJP[wght].ttf)
    NotoSansTC.ttf    (notosanstc/NotoSansTC[wght].ttf)
    NotoSansThai.ttf  (notosansthai/NotoSansThai[wdth,wght].ttf)
"""

import os
import sys

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TSV = os.path.join(ROOT, "Assets", "Karambol", "Localization", "Source", "UI.tsv")
OUT = os.path.join(ROOT, "Assets", "Karambol", "UI", "Fonts")

# Every font gets these: ASCII, Latin-1, a few symbols the UI uses (· × … ● ‹ ›), general punctuation.
COMMON = set(range(0x20, 0x7F)) | set(range(0xA0, 0x100)) | set(range(0x2010, 0x2028)) | {0x2039, 0x203A, 0x25CF, 0x2192}

# Font file -> (output name, TSV columns whose characters it must have, extra characters).
FONTS = {
    "NotoSans.ttf": ("NotoSans", ["en", "vi", "id"],
                     # All of Latin Extended-A/B parts and Vietnamese, so any Latin-script name renders.
                     set(range(0x100, 0x250)) | set(range(0x1EA0, 0x1F00)) | set(range(0x300, 0x324))),
    "NotoSansKR.ttf": ("NotoSansKR", ["ko"], set("한국어")),
    "NotoSansJP.ttf": ("NotoSansJP", ["ja"], set("日本語") | set(range(0x3000, 0x3040)) | set(range(0xFF01, 0xFF5F))),
    "NotoSansTC.ttf": ("NotoSansTC", ["zh-Hant"], set("繁體中文") | set(range(0x3000, 0x3040)) | set(range(0xFF01, 0xFF5F))),
    "NotoSansThai.ttf": ("NotoSansThai", ["th"], set(range(0x0E00, 0x0E80))),
}


def column_chars(columns):
    lines = open(TSV, encoding="utf-8").read().split("\n")
    header = lines[0].split("\t")
    wanted = [header.index(c) for c in columns]
    chars = set()
    for line in lines[1:]:
        cells = line.split("\t")
        if len(cells) != len(header):
            continue
        for i in wanted:
            chars |= set(cells[i])
    return chars


def codepoints(items):
    return {c if isinstance(c, int) else ord(c) for c in items}


def main(source):
    os.makedirs(OUT, exist_ok=True)
    for file, (name, columns, extra) in FONTS.items():
        font = TTFont(os.path.join(source, file))
        if "fvar" in font:
            # Regular weight, normal width: the UI asks for bold where it wants it.
            axes = {a.axisTag: (400 if a.axisTag == "wght" else 100 if a.axisTag == "wdth" else a.defaultValue) for a in font["fvar"].axes}
            font = instancer.instantiateVariableFont(font, axes)

        keep = COMMON | codepoints(extra) | codepoints(column_chars(columns))
        options = subset.Options()
        options.layout_features = ["*"]
        options.name_IDs = ["*"]
        options.notdef_outline = True
        subsetter = subset.Subsetter(options)
        subsetter.populate(unicodes=keep)
        subsetter.subset(font)

        path = os.path.join(OUT, name + ".ttf")
        font.recalcTimestamp = False   # same characters, same file: no churn in git
        font.save(path)
        print(f"{name}: {len(font.getBestCmap())} characters, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
