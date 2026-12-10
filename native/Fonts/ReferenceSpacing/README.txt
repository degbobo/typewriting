Reference spacing fonts

These are space-only derivatives of Old Standard TT, generated for the supplied
Quantum Mechanics page. Their family names are Typewriter Reference Space 0-40.
All visible letters still use the unmodified Old Standard regular/italic fonts.
Each derivative changes only the advance of U+0020 and removes unrelated glyphs.
All original copyright/license metadata is retained. See ../OldStandardTT-OFL.txt
for the SIL Open Font License 1.1, under which these derivatives are distributed.

The separate folder avoids changing ordinary body-font lookup behavior.
These files are bundled app assets, not system-installed fonts.

To regenerate: install fonttools in an isolated Python environment, then run
python generate_spacing.py from any directory. The included spacing.json records
native WPF FormattedText measurements at 20.5 DIP, with real italic runs included.
Target measure: 558 DIP. The original measurements reserved 21 DIP for indents
on lines 11 and 25 (zero-based). The editor now uses four ordinary, editable
spaces for each of those indents instead of paragraph formatting; their exact
width follows the line's space font. The word-spacing assets are unchanged.
One DIP is reserved for native glyph rounding. No bitmap overlays, substituted
Unicode spaces, or hidden text are used by the editor.
