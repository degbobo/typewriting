import json
from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools import subset

root = Path(__file__).resolve().parent.parent
rows = json.loads(Path(__file__).with_name('spacing.json').read_text())
(root / 'ReferenceSpacing').mkdir(exist_ok=True)
for row in rows:
    font = TTFont(root / 'OldStandard-Regular.ttf')
    options = subset.Options()
    options.name_IDs = ['*']
    sub = subset.Subsetter(options=options)
    sub.populate(unicodes=[32])
    sub.subset(font)
    name = f"Typewriter Reference Space {row['number']}"
    for record in font['name'].names:
        if record.nameID in (1, 3, 4, 6, 16):
            value = name.replace(' ', '') if record.nameID == 6 else name
            record.string = value.encode(record.getEncoding())
    glyph = font.getBestCmap()[32]
    # Leave one device-independent pixel for native glyph rounding at the edge.
    em = row['em'] - 1 / row['text'].count(' ') / 20.5
    advance = int(em * font['head'].unitsPerEm)
    assert advance > 0, row
    font['hmtx'].metrics[glyph] = (advance, 0)
    font.save(root / 'ReferenceSpacing' / f'ReferenceSpace-{row["number"]:02d}.ttf')
print(f'Built {len(rows)} space-only fonts; letters remain in Old Standard TT.')

