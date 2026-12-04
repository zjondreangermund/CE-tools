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
        internal decimal SumpOffset;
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
        private readonly Button views;
        private readonly IList<PipeInvertViewChoice> choices;
        private ToolStripDropDown viewDropdown;

        internal PipeInvertDialog(PipeInvertOptions state, IList<PipeInvertViewChoice> viewChoices,
            IList<string> layers, bool updating)
        {
            options = state; update = updating; choices = viewChoices;
            Text = update ? "CE Tools - Update Pipe Inverts" : "CE Tools - Draw Pipe Invert Polylines";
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
                : "Draw true pipe inverts through structure centres, with vertical segments at drops.",
                AutoSize = true, MaximumSize = new Size(475, 0) });
            views = new Button { Height = 34, TextAlign = ContentAlignment.MiddleLeft };
            ViewCaption();
            views.Click += (s, e) => OpenViews();
            Add(root, "1  Profile views", views);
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
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var apply = new Button { Text = update ? "Review changes" : "Draw polylines", AutoSize = true };
            apply.Click += (s, e) =>
            {
                Save();
                if (!ValidateChoices()) return;
                if (!options.AllParts && options.Parts.Count == 0) { Notice("Select pipes and structures first."); return; }
                if (update && options.Targets.Count == 0) { Notice("Select target polylines first."); return; }
                options.SelectionRequest = null; DialogResult = DialogResult.OK; Close();
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(apply); Add(root, "", buttons);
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
            var button = new Button { Text = caption, Height = 34 };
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
        }
        private void ViewCaption() { views.Text = options.Views.Count + " profile view(s) checked     \u25be"; }
        private void OpenViews()
        {
            var list = new CheckedListBox { CheckOnClick = true, Dock = DockStyle.Fill,
                IntegralHeight = false, HorizontalScrollbar = true };
            foreach (var choice in choices) list.Items.Add(choice, options.Views.Contains(choice.Id));
            var all = new Button { Text = "Select all", AutoSize = true };
            var clear = new Button { Text = "Clear all", AutoSize = true };
            all.Click += (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
            clear.Click += (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
            list.ItemCheck += (s, e) =>
            {
                var choice = (PipeInvertViewChoice)list.Items[e.Index];
                if (e.NewValue == CheckState.Checked) options.Views.Add(choice.Id); else options.Views.Remove(choice.Id);
                // A changed view scope requires explicit re-selection in that scope.
                options.Parts.Clear(); options.Targets.Clear();
                ViewCaption();
            };
            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38 };
            tools.Controls.Add(all); tools.Controls.Add(clear);
            var panel = new Panel { Size = new Size(Math.Max(440, views.Width), 260) };
            panel.Controls.Add(list); panel.Controls.Add(tools);
            bool light = string.Equals(CeThemeStore.Read(), "Light", StringComparison.OrdinalIgnoreCase);
            foreach (Control item in new Control[] { panel, tools, list, all, clear })
            { item.BackColor = light ? Color.White : Color.FromArgb(28, 35, 49); item.ForeColor = light ? Color.Black : Color.White; }
            if (viewDropdown != null) viewDropdown.Dispose();
            viewDropdown = new ToolStripDropDown { Padding = Padding.Empty };
            viewDropdown.Items.Add(new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty });
            viewDropdown.Closed += (s, e) => { if (options.Parts.Count == 0 && options.Targets.Count == 0) RefreshPickCaptions(); };
            viewDropdown.Show(views, new Point(0, views.Height));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && viewDropdown != null) viewDropdown.Dispose();
            base.Dispose(disposing);
        }

        private void RefreshPickCaptions()
        {
            foreach (Control root in Controls)
                foreach (Control control in root.Controls)
                    if (control is Button button && button.Text.StartsWith("Select ", StringComparison.Ordinal))
                        button.Text = button.Text.Substring(0, button.Text.LastIndexOf('(') + 1) + "0)";
        }
    }
}
