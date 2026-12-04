using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;

namespace CETools.Civil3D
{
    internal sealed class PipeInvertViewChoice
    {
        internal ObjectId Id;
        internal string Name;
        public override string ToString() { return Name; }
    }

    internal sealed class PipeInvertOptions
    {
        internal readonly HashSet<ObjectId> Views = new HashSet<ObjectId>();
        internal readonly HashSet<ObjectId> Parts = new HashSet<ObjectId>();
        internal readonly HashSet<ObjectId> Targets = new HashSet<ObjectId>();
        internal bool AllParts, ConnectedStructures = true, MoveRims;
        internal bool SeparateSegments;
        internal decimal SumpOffset;
        internal decimal ViewOverlapTolerance = 5.000m;
        internal string Layer = "CE-SEWER-INVERT";
        internal string SelectionRequest;
    }

    // Recreated after each drawing pick, retaining every option in PipeInvertOptions.
    // All settings are controls; only object picking temporarily returns to CAD.
    internal sealed class PipeInvertDialog : Form
    {
        private readonly PipeInvertOptions options;
        private readonly bool update;
        private readonly ComboBox scope, layer;
        private readonly CheckBox connected, rims;
        private readonly NumericUpDown offset;
        private readonly NumericUpDown overlapTolerance;
        private readonly Button views;
        private readonly IList<PipeInvertViewChoice> choices;
        private TableLayoutPanel viewSelector;
        private Panel viewListPanel;
        private CheckedListBox viewList;
        private bool viewsExpanded;

        internal PipeInvertDialog(PipeInvertOptions state, IList<PipeInvertViewChoice> viewChoices,
            IList<string> layers, bool updating)
        {
            options = state; update = updating; choices = viewChoices;
            Text = update ? "CE Tools - Update Pipe Inverts" : options.SeparateSegments
                ? "CE Tools - Pipe Invert Profile" : "CE Tools - Draw Pipe Invert Polylines";
            Font = new System.Drawing.Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            Width = 750; Height = update ? 650 : 460;
            MinimumSize = new Size(650, update ? 610 : 430);
            StartPosition = FormStartPosition.CenterScreen;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2,
                AutoScroll = true, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
            Controls.Add(root);
            Add(root, "", new Label { Text = update
                ? "Choose views, pick targets, then pick pipes and structures. Review changes before Apply."
                : options.SeparateSegments ? "Draw separate green pipe invert segments and red vertical drops at structure centres."
                    : "Draw true pipe inverts through structure centres, with vertical segments at drops.",
                AutoSize = true, MaximumSize = new Size(475, 0) });
            views = new Button { Name = "ProfileViewsToggle", Height = 34,
                TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "Profile views" };
            ViewCaption();
            views.Click += (s, e) => OpenViews();
            Add(root, "1  Profile views", BuildViewSelector());
            scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            scope.Items.AddRange(new object[] { "Selected pipes and structures", "All parts displayed in checked views" });
            scope.SelectedIndex = options.AllParts ? 1 : 0;
            Add(root, "Part scope", scope);
            if (update)
                Add(root, "2  Target polylines", PickButton("Select polylines in drawing...  (" + options.Targets.Count + ")", "Targets"));
            Add(root, update ? "3  Pipes / structures" : "2  Pipes / structures",
                PickButton("Select parts in profile views...  (" + options.Parts.Count + ")", "Parts"));
            layer = new ComboBox { DropDownStyle = update ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown };
            if (update) layer.Items.Add("<All layers>");
            foreach (string name in layers) layer.Items.Add(name);
            layer.Text = options.Layer;
            if (update && layer.SelectedIndex < 0) layer.SelectedIndex = 0;
            Add(root, update ? "Target layer filter" : "Output polyline layer", layer);
            if (update)
            {
                overlapTolerance = new NumericUpDown { Name = "ViewOverlapTolerance", Minimum = 0,
                    Maximum = 100000, DecimalPlaces = 3, Increment = 1, Value = options.ViewOverlapTolerance };
                Add(root, "View border tolerance", overlapTolerance);
                Add(root, "", new Label { Text = "Drawing units around the plotted grid. Target ends may extend beyond the view; this margin also accepts targets just above/below it.",
                    AutoSize = true, MaximumSize = new Size(460, 0) });
                connected = new CheckBox { Text = "Include structures connected to selected pipes", Checked = options.ConnectedStructures, AutoSize = true };
                Add(root, "Structure inverts", connected);
                offset = new NumericUpDown { Minimum = 0, Maximum = 100, DecimalPlaces = 3,
                    Increment = 0.050m, Value = options.SumpOffset };
                Add(root, "Sump below invert", offset);
                Add(root, "", new Label { Text = "Drawing units. 0.000 sets the sump to the lowest connected pipe invert.",
                    AutoSize = true, MaximumSize = new Size(460, 0) });
                rims = new CheckBox { Text = "Move rims by the same amount as the sump", Checked = options.MoveRims, AutoSize = true };
                Add(root, "Rim movement", rims);
                Add(root, "", new Label { Text = "Unchecked: retain ground rim levels and resize structures. Pipe slopes follow the target. Native labels refresh from the model.",
                    AutoSize = true, MaximumSize = new Size(460, 0) });
            }
            // Keep actions visible while the expanded picker/settings scroll.
            var buttons = new FlowLayoutPanel { Name = "DialogActions", Dock = DockStyle.Bottom,
                AutoSize = true, Padding = new Padding(16, 8, 16, 12),
                FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft };
            var cancel = new Button { Name = "CancelAction", Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var apply = new Button { Name = "ApplyAction", Text = update ? "Review changes" : "Draw polylines", AutoSize = true };
            apply.Click += (s, e) =>
            {
                Save();
                if (!ValidateChoices()) return;
                if (!options.AllParts && options.Parts.Count == 0) { Notice("Select pipes and structures first."); return; }
                if (update && options.Targets.Count == 0) { Notice("Select target polylines first."); return; }
                options.SelectionRequest = null; DialogResult = DialogResult.OK; Close();
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(apply); Controls.Add(buttons);
            CancelButton = cancel; AcceptButton = apply;
            Shown += (s, e) => CeWinFormsTheme.Refresh();
        }

        private static void Add(TableLayoutPanel root, string label, Control control)
        {
            int row = root.RowCount++;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 10, 8, 8) }, 0, row);
            control.Dock = DockStyle.Fill; control.Margin = new Padding(0, 6, 0, 7);
            root.Controls.Add(control, 1, row);
        }
        private Button PickButton(string caption, string request)
        {
            var button = new Button { Name = "Pick" + request, Text = caption, Height = 34 };
            button.Click += (s, e) =>
            {
                Save();
                if (!ValidateChoices()) return;
                if (update && request == "Parts" && options.Targets.Count == 0)
                { Notice("Select target polylines before choosing the parts to update."); return; }
                if (request == "Parts") options.AllParts = false;
                options.SelectionRequest = request; DialogResult = DialogResult.Retry; Close();
            };
            return button;
        }
        private bool ValidateChoices()
        {
            if (options.Views.Count == 0) { Notice("Tick at least one profile view in the dropdown."); return false; }
            if (!update && string.IsNullOrWhiteSpace(options.Layer)) { Notice("Choose or enter an output layer."); return false; }
            return true;
        }
        private void Notice(string message) { MessageBox.Show(this, message, "CE Tools", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        private void Save()
        {
            options.AllParts = scope.SelectedIndex == 1;
            options.Layer = layer.Text.Trim();
            if (!update) return;
            options.ConnectedStructures = connected.Checked; options.MoveRims = rims.Checked;
            options.SumpOffset = offset.Value;
            options.ViewOverlapTolerance = overlapTolerance.Value;
        }
        private void ViewCaption()
        {
            views.Text = options.Views.Count + " profile view(s) checked     " + (viewsExpanded ? "\u25b4" : "\u25be");
        }
        private Control BuildViewSelector()
        {
            // AutoCAD owns the modal window. A floating ToolStripDropDown uses a
            // second top-level HWND and can be hidden/blocked by that modal host.
            // Expand inside the same form so the checklist shares its ownership,
            // focus, DPI scaling, scrolling and CE light/dark theme.
            viewList = new CheckedListBox { Name = "ProfileViewsList", CheckOnClick = true,
                Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true,
                AccessibleName = "Checked profile views" };
            foreach (var choice in choices) viewList.Items.Add(choice, options.Views.Contains(choice.Id));
            var all = new Button { Name = "ProfileViewsSelectAll", Text = "Select all", AutoSize = true };
            var clear = new Button { Name = "ProfileViewsClearAll", Text = "Clear all", AutoSize = true };
            var done = new Button { Name = "ProfileViewsDone", Text = "Done", AutoSize = true };
            all.Click += (s, e) => CheckViews(true);
            clear.Click += (s, e) => CheckViews(false);
            done.Click += (s, e) => SetViewsExpanded(false);
            viewList.ItemCheck += (s, e) =>
            {
                if (e.CurrentValue == e.NewValue) return;
                var choice = (PipeInvertViewChoice)viewList.Items[e.Index];
                if (e.NewValue == CheckState.Checked) options.Views.Add(choice.Id); else options.Views.Remove(choice.Id);
                // A changed view scope requires explicit re-selection in that scope.
                options.Parts.Clear(); options.Targets.Clear();
                ViewCaption(); RefreshPickCaptions();
            };
            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
            tools.Controls.Add(all); tools.Controls.Add(clear); tools.Controls.Add(done);
            viewListPanel = new Panel { Name = "ProfileViewsPanel", Dock = DockStyle.Fill,
                Visible = false, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 0) };
            viewListPanel.Controls.Add(viewList); viewListPanel.Controls.Add(tools);
            viewSelector = new TableLayoutPanel { Name = "ProfileViewsSelector", ColumnCount = 1,
                RowCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty };
            viewSelector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            viewSelector.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            viewSelector.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            views.Dock = DockStyle.Fill; views.Margin = Padding.Empty;
            viewSelector.Controls.Add(views, 0, 0); viewSelector.Controls.Add(viewListPanel, 0, 1);
            return viewSelector;
        }
        private void CheckViews(bool check)
        {
            viewList.BeginUpdate();
            try { for (int i = 0; i < viewList.Items.Count; i++) viewList.SetItemChecked(i, check); }
            finally { viewList.EndUpdate(); }
        }
        private void OpenViews() { SetViewsExpanded(!viewsExpanded); }
        private void SetViewsExpanded(bool expanded)
        {
            viewsExpanded = expanded;
            viewSelector.SuspendLayout();
            viewSelector.RowStyles[1].Height = expanded ? 220 * DeviceDpi / 96f : 0;
            viewListPanel.Visible = expanded;
            viewSelector.ResumeLayout(true);
            ViewCaption();
            if (expanded)
            {
                ((ScrollableControl)viewSelector.Parent).ScrollControlIntoView(viewSelector);
                viewList.Focus();
            }
            else views.Focus();
        }

        private void RefreshPickCaptions()
        {
            foreach (string name in new[] { "PickParts", "PickTargets" })
                foreach (Button button in Controls.Find(name, true).OfType<Button>())
                    button.Text = button.Text.Substring(0, button.Text.LastIndexOf('(') + 1) + "0)";
        }
    }
}
