using System.Drawing;
using System.Windows.Forms;
using CETools.Civil3D;
internal static class Program
{
    private static int checks;
    private static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    private static T Find<T>(Form f, string name) where T : Control => f.Controls.Find(name, true).OfType<T>().Single();
    [STAThread] private static void Main()
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        foreach (string theme in new[] { "Dark", "Light" }) foreach (float scale in new[] { 1f, 1.5f })
        {
            CeThemeStore.Theme = theme;
            var names = Enumerable.Range(1, 40).Select(n => "Layout " + n).ToList();
            var state = new ShadedPdfOptions { Device = "DWG To PDF.pc3", Folder = @"C:\PDF" }; state.Layouts.Add(names[0]);
            using var form = new ShadedPdfDialog(state, names, new[] { "DWG To PDF.pc3" });
            if (scale != 1) form.Scale(new SizeF(scale, scale));
            Exception failure = null;
            form.Shown += (s, e) => form.BeginInvoke(new Action(() => {
                try {
                    var layouts = Find<CheckedListBox>(form, "Layouts");
                    Check(layouts.CheckedItems.Count == 1 && layouts.Items.Count == 40, "Current layout only by default");
                    Check(layouts.Width > 200 && layouts.Height > 100, "Checklist must be usable");
                    Check(layouts.BackColor == (theme == "Light" ? Color.White : Color.FromArgb(28, 35, 49)), "CE theme applied");
                    Find<Button>(form, "SelectAll").PerformClick(); Check(layouts.CheckedItems.Count == 40, "Select all includes offscreen layouts");
                    Find<Button>(form, "ClearAll").PerformClick(); Check(layouts.CheckedItems.Count == 0, "Clear all works");
                    int notices = CeMessageDialog.Notices;
                    Find<Button>(form, "ApplyAction").PerformClick(); Check(form.DialogResult != DialogResult.OK && CeMessageDialog.Notices == notices + 1, "Empty scope must stay open");
                    layouts.SetItemChecked(39, true);
                    Find<ComboBox>(form, "VisualStyle").SelectedItem = "Realistic";
                    Find<ComboBox>(form, "Quality").SelectedItem = "600";
                    var export = Find<CheckBox>(form, "ExportPdf"); export.Checked = false;
                    Check(!Find<ComboBox>(form, "PdfDevice").Enabled && !Find<TextBox>(form, "OutputFolder").Enabled, "Display-only needs no output inputs");
                    var actions = Find<FlowLayoutPanel>(form, "DialogActions");
                    Check(actions.Bottom <= form.ClientSize.Height && Find<Button>(form, "ApplyAction").Visible, "Actions fixed below scroll area");
                    Find<Button>(form, "ApplyAction").PerformClick();
                } catch (Exception ex) { failure = ex; form.Close(); }
            }));
            form.ShowDialog(); if (failure != null) throw failure;
            Check(state.Layouts.SetEquals(new[] { names[39] }) && state.Style == "Realistic" && state.Dpi == 600 && !state.ExportPdf, "Popup settings saved correctly");
        }
        var noPlotter = new ShadedPdfOptions { ExportPdf = false };
        noPlotter.Layouts.Add("Sheet");
        using (var form = new ShadedPdfDialog(noPlotter, new[] { "Sheet" }, Array.Empty<string>()))
        {
            form.Shown += (s, e) => form.BeginInvoke(new Action(() => Find<Button>(form, "ApplyAction").PerformClick()));
            Check(form.ShowDialog() == DialogResult.OK, "Display-only works without an installed PDF driver");
        }
        Console.WriteLine($"Shaded PDF Windows UI: {checks} checks passed (light/dark, normal/scaled).");
    }
}
