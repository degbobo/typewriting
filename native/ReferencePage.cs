using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.IO;

namespace Typewriter;

// A literal, editable transcription of the supplied page, including its
// printed line endings. Native space-only fonts supply the original word
// spacing; all letters, selections, carets, and edits use WPF's text editor.
public static class ReferencePage
{
    public const string Title = "QUANTUM MECHANICS";
    public const string Folio = "6";
    public const double Width = 727, Height = 987, TextWidth = 558;
    public static readonly string[][] Lines =
    [
        [
            "others, the Bohr principles led soon to a semiquantitative descrip-",
            "tion of the energy levels of these atoms.  This, in turn, gave a",
            "great impetus to the experimental study of these spectra.  Simi-",
            "larly the simple model of two masses which could rotate about",
            "their center of mass and could execute small oscillations along",
            "their line of centers greatly clarified the study of the band",
            "spectra emitted by diatomic molecules, relating these compli-",
            "cated spectra to the forces which bind the atoms together into",
            "molecules.  The success of such investigations served to empha-",
            "size the breakdown of Maxwell’s equations in the regime of",
            "atomic physics, at least in the matter of radiation."
        ],
        [
            "    The next problem was a discussion of the relative and absolute",
            "intensities of spectral lines.  The investigation of absolute",
            "intensities is difficult and even now there is but a small amount",
            "of such data.  But there was a wealth of data on relative intensi-",
            "ties that needed explanation.  The foremost problem was that",
            "of the so-called “selection rules” expressing the fact that the",
            "frequencies corresponding to certain differences of terms do not",
            "occur.  Thus, in the spectrum of neutral sodium it is possible",
            "to label certain terms as s, p, d, f . . . terms and to make the",
            "rule that s terms combine only with p terms, p only with s or d,",
            "d only with p or f, etc.  In the hydrogen spectrum such selection",
            "rules must be employed to get agreement between theory and",
            "experiment in the relativistic fine structure and in the Stark and",
            "Zeeman effects.  Otherwise the theory would give too many lines."
        ],
        [
            "    While there were various arguments leading to the necessary",
            "selection rules, by far the most important development was that",
            "known as the “correspondence principle,” put forward by Bohr",
            "in 1918.  It would lead too far afield to attempt an exposition",
            "of this principle in detail in this introductory résumé of the",
            "subject.  The main idea consists in the observation that for large",
            "quantum numbers the frequencies given for transitions between",
            "neighboring states by Bohr’s rule become asymptotically equal",
            "to the actual orbital frequencies of the motion and to linear",
            "combinations of integral multiples of them.  These latter fre-",
            "quencies are, of course, the ones which would be radiated if",
            "Maxwell’s electrodynamics were fully correct.  This asymptotic",
            "agreement for the frequencies suggests that for states of the atom",
            "associated with large quantum numbers the actual radiation",
            "intensities may approach to those given by application of classical",
            "electrodynamics to the motion.  This connection Bohr postulates."
        ]
    ];

    public const double FontSize = 20.5, LineHeight = 23.12;
    public static readonly string Text = string.Join("\r\n", Lines.SelectMany(p => p));

    public static void Populate(FlowDocument document)
    {
        document.Blocks.Clear();
        int number = 0;
        for (int p = 0; p < Lines.Length; p++)
        {
            for (int line = 0; line < Lines[p].Length; line++)
            {
                var paragraph = new Paragraph();
                paragraph.SetResourceReference(FrameworkContentElement.StyleProperty, "ReferenceLine" + number++);
                string text = Lines[p][line];
                var italic = new List<(int Start, int Length)>();
                if (p == 1 && line is >= 8 and <= 10)
                {
                    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, @"\b[spdf]\b"))
                        italic.Add((match.Index, match.Length));
                }
                if (p == 2 && line == 12) italic.Add((text.IndexOf("frequencies", StringComparison.Ordinal), 11));
                if (p == 2 && line == 14) italic.Add((0, 11));
                int offset = 0;
                foreach (var (start, length) in italic)
                {
                    if (start > offset) paragraph.Inlines.Add(new Run(text[offset..start]));
                    var run = new Run(text.Substring(start, length));
                    run.SetResourceReference(FrameworkContentElement.StyleProperty, "ReferenceItalic");
                    paragraph.Inlines.Add(run);
                    offset = start + length;
                }
                if (offset < text.Length) paragraph.Inlines.Add(new Run(text[offset..]));
                document.Blocks.Add(paragraph);
            }
        }
    }

    public static void SetStyles(FlowDocument document, Style normal, FontFamily family, bool source, bool justify)
    {
        int number = 0;
        var directory = new Uri(Path.Combine(AppContext.BaseDirectory, "Fonts") + Path.DirectorySeparatorChar);
        for (int p = 0; p < Lines.Length; p++)
        for (int line = 0; line < Lines[p].Length; line++, number++)
        {
            var style = new Style(typeof(Paragraph), normal);
            if (!source && justify && family.Source.EndsWith("#Old Standard TT", StringComparison.Ordinal))
            {
                var spaced = new FontFamily { Baseline = family.Baseline, LineSpacing = family.LineSpacing };
                spaced.FamilyMaps.Add(new FontFamilyMap { Unicode = "0020", Target = directory.AbsoluteUri + "ReferenceSpacing/#Typewriter Reference Space " + number });
                spaced.FamilyMaps.Add(new FontFamilyMap { Target = directory.AbsoluteUri + "#Old Standard TT" });
                style.Setters.Add(new Setter(Paragraph.FontFamilyProperty, spaced));
            }
            style.Setters.Add(new Setter(Paragraph.TextAlignmentProperty, TextAlignment.Left));
            document.Resources["ReferenceLine" + number] = style;
        }
    }
}
