using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CETools.Civil3D
{
    internal sealed class ShadedPdfOptions
    {
        internal readonly HashSet<string> Layouts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal string Style = "Conceptual", Device, Folder;
        internal short Dpi = 300;
        internal bool ExportPdf = true, UsePlotStyles;
    }

    internal sealed class ShadedPdfDialog : Form
    {
        private readonly ShadedPdfOptions options;
        private readonly CheckedListBox layouts;
        private readonly ComboBox style, device, dpi;
        private readonly CheckBox export, plotStyles;
        private readonly TextBox folder;
        internal ShadedPdfDialog(ShadedPdfOptions state, IList<string> names, IList<string> devices)
        {
            options = state;
            Text = "CE Tools - Conceptual / Realistic PDF";
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(780, 650); MinimumSize = new Size(670, 580);
            StartPosition = FormStartPosition.CenterScreen;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
            Controls.Add(root);
            Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(490, 0), Text = "Set the display and shade-plot style of model viewports in checked layouts. Export one PDF per layout using its existing paper size and orientation. Viewport scales and positions stay fixed." });
            layouts = new CheckedListBox { Name = "Layouts", CheckOnClick = true, Height = 150, IntegralHeight = false, HorizontalScrollbar = true, Dock = DockStyle.Fill };
            foreach (string name in names) layouts.Items.Add(name, state.Layouts.Contains(name));
            var selector = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1 };
            selector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            selector.Controls.Add(layouts);
            var ticks = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var all = new Button { Name = "SelectAll", Text = "Select all", AutoSize = true };
            var clear = new Button { Name = "ClearAll", Text = "Clear all", AutoSize = true };
            all.Click += (s, e) => TickAll(true); clear.Click += (s, e) => TickAll(false);
            ticks.Controls.Add(all); ticks.Controls.Add(clear); selector.Controls.Add(ticks);
            Add(root, "Paper-space layouts", selector);
            style = Choice("VisualStyle", new[] { "Conceptual", "Realistic" }, state.Style); Add(root, "Display / PDF style", style);
            export = new CheckBox { Name = "ExportPdf", Text = "Export PDFs after updating the layout display", AutoSize = true, Checked = state.ExportPdf };
            Add(root, "Action", export);
            device = Choice("PdfDevice", devices, state.Device); Add(root, "PDF plotter", device);
            dpi = Choice("Quality", new[] { "150", "300", "600" }, state.Dpi.ToString()); Add(root, "Shaded quality (DPI)", dpi);
            var folderRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            folder = new TextBox { Name = "OutputFolder", Text = state.Folder, Dock = DockStyle.Fill };
            var browse = new Button { Name = "Browse", Text = "Browse...", AutoSize = true };
            browse.Click += (s, e) => { using (var picker = new FolderBrowserDialog { Description = "Choose PDF output folder", SelectedPath = folder.Text }) if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath; };
            folderRow.Controls.Add(folder, 0, 0); folderRow.Controls.Add(browse, 1, 0); Add(root, "PDF output folder", folderRow);
            plotStyles = new CheckBox { Name = "UsePlotStyles", Text = "Use layout CTB / STB plot styles (may change colours)", AutoSize = true, Checked = state.UsePlotStyles };
            Add(root, "Colour handling", plotStyles);
            Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(490, 0), Text = "Unchecked preserves object/material colours. Realistic needs assigned materials; Civil surfaces and corridors must have visible faces/solids. Existing PDFs are kept; new files receive a numbered suffix." });
            export.CheckedChanged += (s, e) => { device.Enabled = export.Checked; folderRow.Enabled = export.Checked; };
            device.Enabled = folderRow.Enabled = export.Checked;
            var actions = new FlowLayoutPanel { Name = "DialogActions", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(16, 8, 16, 12), FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var apply = new Button { Name = "ApplyAction", Text = "Apply / export", AutoSize = true };
            apply.Click += (s, e) => {
                if (layouts.CheckedItems.Count == 0) { CeMessageDialog.Show("Shaded PDF", "Tick at least one paper-space layout."); return; }
                if (export.Checked && (device.SelectedIndex < 0 || string.IsNullOrWhiteSpace(folder.Text))) { CeMessageDialog.Show("Shaded PDF", "Choose an installed PDF plotter and an output folder."); return; }
                Save(); DialogResult = DialogResult.OK; Close();
            };
            actions.Controls.Add(cancel); actions.Controls.Add(apply); Controls.Add(actions); CancelButton = cancel; AcceptButton = apply;
            Shown += (s, e) => CeWinFormsTheme.Refresh();
        }
        private void Save()
        {
            options.Layouts.Clear(); foreach (string name in layouts.CheckedItems) options.Layouts.Add(name);
            options.Style = Convert.ToString(style.SelectedItem); options.Device = Convert.ToString(device.SelectedItem);
            options.Dpi = short.Parse(Convert.ToString(dpi.SelectedItem)); options.Folder = folder.Text.Trim();
            options.ExportPdf = export.Checked; options.UsePlotStyles = plotStyles.Checked;
        }
        private void TickAll(bool value) { for (int i = 0; i < layouts.Items.Count; i++) layouts.SetItemChecked(i, value); }
        private static ComboBox Choice(string name, IEnumerable<string> values, string selected)
        {
            var box = new ComboBox { Name = name, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string value in values) box.Items.Add(value);
            box.SelectedItem = selected; if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
            return box;
        }
        private static void Add(TableLayoutPanel root, string label, Control control)
        {
            int row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 10, 8, 8) }, 0, row);
            control.Dock = DockStyle.Fill; control.Margin = new Padding(0, 6, 0, 7); root.Controls.Add(control, 1, row);
        }
    }
}
