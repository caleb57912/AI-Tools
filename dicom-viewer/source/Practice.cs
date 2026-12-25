using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Scans to practice on. They are part of the app, made by a computer, and show no real patient.
class PracticeScan
{
    public readonly string Folder, Title, Try;
    PracticeScan(string folder, string title, string tryThis) { Folder = folder; Title = title; Try = tryThis; }

    // ===================== VARIABLES =====================
    // Folder inside practice.zip, name of the button, and something to try
    public static readonly PracticeScan[] All =
    {
        new PracticeScan("ct", "Chest CT", "Press 2 for the lungs and find the nodule. Measure it, then compare with the older scan."),
        new PracticeScan("mri", "Head MRI", "Put T1 and T2 side by side with Layout, and find the bright spot on T2."),
        new PracticeScan("xray", "Chest X-ray", "The ball at the lower left is 25 mm wide. Measure it and set the scale under More marks."),
        new PracticeScan("mammogram", "Mammogram", "Show both sides next to each other, and use Magnify to find the tiny bright dots."),
        new PracticeScan("ultrasound", "Ultrasound clip", "Press Space to play it, then measure the dark cyst."),
        new PracticeScan("angiogram", "Angiogram", "Press Space to watch the vessels fill, and look for the narrow part."),
        new PracticeScan("pet", "PET", "Use MPR / MIP for three planes, and Presets for colors and SUV ranges."),
        new PracticeScan("bone", "Bone scan", "Find the two spots that don't match the other side. Press I to invert."),
        new PracticeScan("photo", "Skin photo", "Use the ruler in the photo to set the scale, then measure the mark.")
    };
    // =====================================================

    // Items from here have this instead of the path of a file
    public const string Path = "practice://scans";
    public static Stream Open() { return typeof(PracticeScan).Assembly.GetManifestResourceStream("practice.zip"); }

    public static PracticeScan Choose(IWin32Window owner)
    {
        using (var d = new Dialog("Try a practice scan"))
        {
            PracticeScan picked = null; d.Body.Controls.Add(Theme.Label("These scans were made by a computer. They show no real patient, so you can try anything.", Theme.Text, Theme.Ink, 0));
            var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, Theme.S(8), 0, 0), BackColor = Color.Transparent };
            foreach (var p in All)
            {
                var scan = p; var b = Theme.Button(p.Title, false, () => picked = scan); b.DialogResult = DialogResult.OK; b.Dock = DockStyle.Fill; b.TextAlign = ContentAlignment.MiddleLeft;
                var hint = Theme.Label(p.Try, Theme.Text, Theme.Muted, 0); hint.Anchor = AnchorStyles.Left; hint.Margin = new Padding(Theme.S(8), 0, 0, 0); table.Controls.Add(b); table.Controls.Add(hint);
            }
            d.Body.Controls.Add(table); d.Add("Cancel", false, DialogResult.Cancel); return d.ShowDialog(owner) == DialogResult.OK ? picked : null;
        }
    }
}
