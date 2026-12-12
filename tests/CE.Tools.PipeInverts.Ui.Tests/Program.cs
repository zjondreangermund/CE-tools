using System.Drawing;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using CETools.Civil3D;

internal static class Program
{
    private static int checks;
    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        foreach (bool update in new[] { false, true })
            foreach (string theme in new[] { "Dark", "Light" })
                foreach (float scale in new[] { 1f, 1.5f })
                { TestPicker(update, theme, scale, !update); }
        Console.WriteLine($"Pipe invert Windows UI: {checks} checks passed (profile/update, light/dark, normal/scaled).");
        return 0;
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }
    private static T Find<T>(Control owner, string name) where T : Control
    {
        return owner.Controls.Find(name, true).OfType<T>().Single();
    }
    private static void TestPicker(bool update, string theme, float scale, bool separateSegments = false)
    {
        CeThemeStore.Theme = theme;
        var state = new PipeInvertOptions { SeparateSegments = separateSegments,
            Layer = separateSegments ? "CE-PIPE-INVERT-PROFILE" : update ? "<All layers>" : "CE-SEWER-INVERT" };
        var choices = Enumerable.Range(1, 32).Select(n => new PipeInvertViewChoice {
            Id = new ObjectId(n), Name = "P-" + n + " Profile view " + n, Length = n * 25 }).ToList();
        state.Views.Add(choices[0].Id);
        state.Parts.Add(new ObjectId(100)); state.Targets.Add(new ObjectId(200));
        using var form = new PipeInvertDialog(state, choices, new[] { "0", "CE-SEWER-INVERT" }, update);
        if (scale != 1) form.Scale(new SizeF(scale, scale));
        Exception failure = null;
        form.Shown += (s, e) => form.BeginInvoke(new Action(() =>
        {
            try
            {
                if (separateSegments) Check(form.Text == "CE Tools - Pipe Invert Profile", "New command must use the shared popup with its own title.");
                var toggle = Find<Button>(form, "ProfileViewsToggle");
                var panel = Find<Panel>(form, "ProfileViewsPanel");
                var list = Find<CheckedListBox>(form, "ProfileViewsList");
                Check(!panel.Visible, "Picker should start collapsed.");
                toggle.PerformClick(); form.PerformLayout();
                Check(panel.Visible && list.Visible && list.Height > 50, "Clicking the profile selector must expose a usable checklist.");
                Check(list.FindForm() == form && panel.FindForm() == form, "Picker must be inside the CAD-owned dialog, without a separate popup window.");
                Check(list.Items.Count == 32 && list.CheckedItems.Count == 1, "Existing checks must initialize correctly.");
                var sort = Find<ComboBox>(form, "ProfileViewsSort");
                sort.SelectedIndex = 1;
                Check(((PipeInvertViewChoice)list.Items[0]).Id.Equals(choices[31].Id), "Longest view must be first.");
                Check(state.Views.SetEquals(new[] { choices[0].Id }) && state.Parts.Count == 1 && state.Targets.Count == 1, "Sorting must preserve selected views and drawing picks.");
                sort.SelectedIndex = 2;
                Check(((PipeInvertViewChoice)list.Items[0]).Id.Equals(choices[0].Id), "Shortest view must be first.");
                sort.SelectedIndex = 0;
                Check(list.BackColor == (theme == "Light" ? Color.White : Color.FromArgb(28, 35, 49)), "Checklist must inherit the CE light/dark theme.");
                var actions = Find<FlowLayoutPanel>(form, "DialogActions");
                Check(actions.Visible && actions.Bottom <= form.ClientSize.Height, "Actions must stay inside the dialog.");
                Check(Find<Button>(form, "ApplyAction").Visible, "Apply must remain visible when the picker expands.");
                Find<Button>(form, "ProfileViewsDone").PerformClick();
                Check(!panel.Visible && state.Parts.Count == 1 && state.Targets.Count == 1, "Closing an unchanged picker must preserve drawing picks.");
                toggle.PerformClick();
                list.SetItemChecked(1, true);
                Check(state.Views.SetEquals(new[] { choices[0].Id, choices[1].Id }), "Individual ticks must update selected profile IDs.");
                Check(state.Parts.Count == 0 && state.Targets.Count == 0, "Changing profile scope must invalidate old drawing picks.");
                Check(toggle.Text.StartsWith("2 profile"), "Selector count must update on each tick.");
                Check(Find<Button>(form, "PickParts").Text.EndsWith("(0)"), "Part count must clear immediately.");
                if (update) Check(Find<Button>(form, "PickTargets").Text.EndsWith("(0)"), "Target count must clear immediately.");
                Find<Button>(form, "ProfileViewsSelectAll").PerformClick();
                Check(state.Views.Count == 32 && list.CheckedItems.Count == 32, "Select all must check every view, including offscreen rows.");
                Find<Button>(form, "ProfileViewsClearAll").PerformClick();
                Check(state.Views.Count == 0 && list.CheckedItems.Count == 0, "Clear all must clear every view.");
                list.SetItemChecked(31, true);
                toggle.PerformClick(); toggle.PerformClick();
                Check(panel.Visible && state.Views.SetEquals(new[] { choices[31].Id }), "Reopening must preserve checks and remain operable.");
                if (update)
                {
                    var tolerance = Find<NumericUpDown>(form, "ViewOverlapTolerance");
                    Check(tolerance.Value == 5m && tolerance.Minimum == 0, "View tolerance must have a usable nonnegative default.");
                    tolerance.Value = 12.500m;
                    var fit = Find<ComboBox>(form, "PipeKinkMode");
                    Check(fit.SelectedIndex == 0, "Endpoint fit is default."); fit.SelectedIndex = 1;
                    Find<Button>(form, "PickTargets").PerformClick();
                    Check(!state.FitPipeEnds, "Strict fit mode must persist during drawing picks.");
                    Check(state.ViewOverlapTolerance == 12.500m, "Tolerance must persist when leaving the popup for drawing selection.");
                }
            }
            catch (Exception ex) { failure = ex; }
            finally { form.Close(); }
        }));
        form.ShowDialog();
        if (failure != null) throw new InvalidOperationException($"{update}/{theme}/{scale}: {failure.Message}", failure);
        using var reopened = new PipeInvertDialog(state, choices, new[] { "0", "CE-SEWER-INVERT" }, update);
        Check(Find<CheckedListBox>(reopened, "ProfileViewsList").CheckedItems.Count == 1,
            "Recreating the dialog after CAD selection must preserve checked views.");
        if (update) Check(Find<NumericUpDown>(reopened, "ViewOverlapTolerance").Value == 12.500m,
            "Recreated update dialog must retain the chosen overlap tolerance.");
    }
}
