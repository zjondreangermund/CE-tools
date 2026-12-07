using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CETools.Civil3D
{
    internal sealed class DriveChoice
    {
        internal int Key;
        internal string Name;
        internal double Start, End;
        internal List<DriveChoice> Profiles = new List<DriveChoice>();
        public override string ToString() { return Name; }
    }
    internal sealed class DriveSetupDialog : Form
    {
        internal bool PickAlignment;
        internal double StartStation, EndStation;
        private readonly DriveOptions options;
        private readonly ComboBox alignment, profile, surface, ground, units, view, time, theme;
        private readonly NumericUpDown height, offset, spacing, setback, start, end;
        private readonly CheckBox scenery;
        internal DriveSetupDialog(DriveOptions state, IList<DriveChoice> alignments, IList<DriveChoice> surfaces)
        {
            options = state;
            Text = "CE Tools - Drive Actual Road Design"; Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi; Size = new Size(790, 740); MinimumSize = new Size(680, 620);
            StartPosition = FormStartPosition.CenterScreen;
            var root = DriveControls.Root(this);
            DriveControls.Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(480, 0), Text = "Drive the actual model shown in Civil 3D. Choose its alignment and design levels; no replacement road is generated. Surface levels include the selected lane's crossfall." });
            alignment = DriveControls.Choice("Alignment", alignments.Cast<object>(), alignments.FirstOrDefault(a => a.Key == state.Alignment));
            var alignRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 }; alignRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); alignRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            alignment.Dock = DockStyle.Fill; alignRow.Controls.Add(alignment, 0, 0);
            var pick = new Button { Name = "PickAlignment", Text = "Pick...", AutoSize = true };
            pick.Click += (s, e) => { Save(); PickAlignment = true; DialogResult = DialogResult.Retry; Close(); }; alignRow.Controls.Add(pick, 1, 0); DriveControls.Add(root, "Alignment", alignRow);
            profile = DriveControls.Choice("DesignProfile", Array.Empty<object>(), null); DriveControls.Add(root, "Design profile", profile);
            surface = DriveControls.Choice("DesignSurface", surfaces.Cast<object>(), surfaces.FirstOrDefault(s => s.Key == state.Surface)); DriveControls.Add(root, "Road top surface", surface);
            DriveControls.Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(480, 0), Text = "Choose the actual final road surface for lane elevations. Profile-only uses centreline elevations and does not include crossfall. Missing road-surface coverage stops the drive rather than inventing levels. Context terrain is separate; without it, scenery uses illustrative route-level ground." });
            units = DriveControls.Choice("Units", new object[] { "Metres", "Feet" }, state.Units); DriveControls.Add(root, "Drawing units", units);
            start = DriveControls.Number("StartStation", -1000000000, 1000000000, 0, 3); end = DriveControls.Number("EndStation", -1000000000, 1000000000, 1, 3);
            DriveControls.Add(root, "Start station (drawing units)", start); DriveControls.Add(root, "End station (drawing units)", end);
            offset = DriveControls.Number("LaneOffset", -30, 30, state.LaneOffset, 2); DriveControls.Add(root, "Lane offset (m, +right)", offset);
            spacing = DriveControls.Number("Sampling", 0.25, 20, state.Spacing, 2); DriveControls.Add(root, "Path sample spacing (m)", spacing);
            view = DriveControls.Choice("Camera", DriveOptions.Views, state.View); DriveControls.Add(root, "Starting camera", view);
            height = DriveControls.Number("Height", 0.2, 100, state.Height, 2); DriveControls.Add(root, "Camera height (m)", height);
            view.SelectedIndexChanged += (s, e) => height.Value = (decimal)DriveOptions.DefaultHeight(Convert.ToString(view.SelectedItem));
            time = DriveControls.Choice("Time", new object[] { "Day", "Night" }, state.Time); DriveControls.Add(root, "Time of day", time);
            theme = DriveControls.Choice("Theme", DriveOptions.Themes, state.Theme); DriveControls.Add(root, "Setting theme", theme);
            scenery = new CheckBox { Name = "ContextScenery", Text = "Show temporary theme scenery outside the design road", AutoSize = true, Checked = state.Scenery }; DriveControls.Add(root, "Review context", scenery);
            ground = DriveControls.Choice("ContextGround", surfaces.Cast<object>(), surfaces.FirstOrDefault(s => s.Key == state.ContextSurface));
            DriveControls.Add(root, "Context terrain surface", ground);
            setback = DriveControls.Number("Setback", 10, 150, state.Setback, 1); DriveControls.Add(root, "Context setback (m)", setback);
            DriveControls.Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(480, 0), Text = "Context scenery is illustrative, not surveyed design. The actual road, corridors, terrain and existing objects remain the drawing's own model. Close Drive to restore the original view and remove preview graphics." });
            var buttons = DriveControls.Actions(this);
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var open = new Button { Name = "StartDrive", Text = "Open drive", AutoSize = true };
            open.Click += (s, e) => {
                Save(); if (EndStation <= StartStation) { CeMessageDialog.Show("Road Drive", "End station must be greater than start station."); return; }
                if (state.Profile < 0 && state.Surface < 0) { CeMessageDialog.Show("Road Drive", "Choose a design profile or a final road surface for real elevations."); return; }
                DialogResult = DialogResult.OK; Close();
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(open); AcceptButton = open; CancelButton = cancel;
            alignment.SelectedIndexChanged += (s, e) => LoadProfiles(); profile.SelectedIndexChanged += (s, e) => SetRange();
            LoadProfiles();
            if (DrivePath.Finite(state.RangeStart) && DrivePath.Finite(state.RangeEnd)) { start.Value = (decimal)state.RangeStart; end.Value = (decimal)state.RangeEnd; }
            Shown += (s, e) => CeWinFormsTheme.Refresh();
        }
        private void LoadProfiles()
        {
            profile.Items.Clear(); profile.Items.Add(new DriveChoice { Key = -1, Name = "Use road surface elevations" });
            var chosen = alignment.SelectedItem as DriveChoice;
            if (chosen != null) foreach (var item in chosen.Profiles) profile.Items.Add(item);
            var found = profile.Items.Cast<DriveChoice>().FirstOrDefault(p => p.Key == options.Profile && (p.Key >= 0 || options.Surface >= 0));
            profile.SelectedItem = found ?? (profile.Items.Count > 1 ? profile.Items[1] : profile.Items[0]);
            SetRange();
        }
        private void SetRange()
        {
            var a = alignment.SelectedItem as DriveChoice; var p = profile.SelectedItem as DriveChoice;
            if (a == null) return;
            double min = a.Start, max = a.End;
            if (p != null && p.Key >= 0) { min = Math.Max(min, p.Start); max = Math.Min(max, p.End); }
            start.Value = (decimal)DrivePath.Clamp(min, (double)start.Minimum, (double)start.Maximum);
            end.Value = (decimal)DrivePath.Clamp(max, (double)end.Minimum, (double)end.Maximum);
        }
        private void Save()
        {
            var a = alignment.SelectedItem as DriveChoice; var p = profile.SelectedItem as DriveChoice; var s = surface.SelectedItem as DriveChoice;
            options.Alignment = a == null ? -1 : a.Key; options.Profile = p == null ? -1 : p.Key; options.Surface = s == null ? -1 : s.Key; var g = ground.SelectedItem as DriveChoice; options.ContextSurface = g == null ? -1 : g.Key;
            options.Units = Convert.ToString(units.SelectedItem); options.View = Convert.ToString(view.SelectedItem); options.Time = Convert.ToString(time.SelectedItem); options.Theme = Convert.ToString(theme.SelectedItem);
            options.Height = (double)height.Value; options.LaneOffset = (double)offset.Value; options.Spacing = (double)spacing.Value; options.Setback = (double)setback.Value; options.Scenery = scenery.Checked;
            StartStation = (double)start.Value; EndStation = (double)end.Value; options.RangeStart = StartStation; options.RangeEnd = EndStation;
        }
    }
    internal sealed class DriveControlDialog : Form
    {
        internal bool Playing, FreeNavigation, Dirty = true, ReloadRequested, FinishRequested;
        internal string NavigationCommand;
        internal double SeekDistance = -1;
        private readonly DriveOptions options;
        private DrivePath path;
        private readonly TrackBar position;
        private readonly Label status;
        private readonly Button play;
        private bool updating;
        internal DriveControlDialog(DriveOptions state, DrivePath route)
        {
            options = state; path = route;
            Text = "CE Tools - Live Design Drive"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(485, 760); MinimumSize = new Size(430, 590); StartPosition = FormStartPosition.Manual;
            Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - Width - 20, 60);
            var root = DriveControls.Root(this);
            status = new Label { Name = "DriveStatus", AutoSize = true, MaximumSize = new Size(295, 0) }; DriveControls.Add(root, "Live design", status);
            position = new TrackBar { Name = "Position", Minimum = 0, Maximum = 10000, TickStyle = TickStyle.None, AutoSize = false, Height = 32 };
            position.Scroll += (s, e) => { if (!updating) { SeekDistance = path.Length * position.Value / 10000; Dirty = true; } }; DriveControls.Add(root, "Position", position);
            var playback = new FlowLayoutPanel { AutoSize = true };
            play = new Button { Name = "Play", Text = "Play", AutoSize = true };
            play.Click += (s, e) => { Playing = !Playing; FreeNavigation = false; Dirty = true; play.Text = Playing ? "Pause" : "Play"; };
            var reset = new Button { Name = "Restart", Text = "Restart", AutoSize = true }; reset.Click += (s, e) => { SeekDistance = state.Reverse ? path.Length : 0; Dirty = true; };
            playback.Controls.Add(play); playback.Controls.Add(reset); DriveControls.Add(root, "Playback", playback);
            Number(root, "Speed", "Speed (km/h)", 0, 160, state.Speed, v => state.Speed = v, 0);
            var reverse = new CheckBox { Name = "Reverse", Text = "Drive opposite direction", AutoSize = true, Checked = state.Reverse };
            reverse.CheckedChanged += (s, e) => { state.Reverse = reverse.Checked; Dirty = true; }; DriveControls.Add(root, "Direction", reverse);
            var camera = DriveControls.Choice("Camera", DriveOptions.Views, state.View); DriveControls.Add(root, "Camera", camera);
            var h = Number(root, "Height", "Height (m)", 0.2, 100, state.Height, v => state.Height = v);
            camera.SelectedIndexChanged += (s, e) => { state.View = Convert.ToString(camera.SelectedItem); h.Value = (decimal)DriveOptions.DefaultHeight(state.View); Dirty = true; };
            Number(root, "LookAhead", "Look ahead (m)", 5, 150, state.LookAhead, v => state.LookAhead = v);
            Number(root, "Lens", "Zoom / lens (mm)", 15, 100, state.Lens, v => state.Lens = v);
            Number(root, "PanX", "Pan sideways (m)", -50, 50, state.PanX, v => state.PanX = v);
            Number(root, "PanY", "Pan vertically (m)", -50, 50, state.PanY, v => state.PanY = v);
            Number(root, "Yaw", "Orbit / look yaw (°)", -180, 180, state.Yaw, v => state.Yaw = v, 0);
            Number(root, "Pitch", "Orbit / look pitch (°)", -45, 60, state.Pitch, v => state.Pitch = v, 0);
            var daylight = DriveControls.Choice("Time", new object[] { "Day", "Night" }, state.Time); DriveControls.Add(root, "Time", daylight);
            daylight.SelectedIndexChanged += (s, e) => { state.Time = Convert.ToString(daylight.SelectedItem); Dirty = true; };
            var theme = DriveControls.Choice("Theme", DriveOptions.Themes, state.Theme); DriveControls.Add(root, "Setting", theme);
            theme.SelectedIndexChanged += (s, e) => { state.Theme = Convert.ToString(theme.SelectedItem); Dirty = true; };
            var context = new CheckBox { Name = "ContextScenery", Text = "Temporary context scenery", AutoSize = true, Checked = state.Scenery };
            context.CheckedChanged += (s, e) => { state.Scenery = context.Checked; Dirty = true; }; DriveControls.Add(root, "Context", context);
            var vehicle = new CheckBox { Name = "Vehicle", Text = "Show review vehicle (external views)", AutoSize = true, Checked = state.Vehicle };
            vehicle.CheckedChanged += (s, e) => { state.Vehicle = vehicle.Checked; Dirty = true; }; DriveControls.Add(root, "Vehicle", vehicle);
            var nav = new FlowLayoutPanel { AutoSize = true };
            foreach (var pair in new[] { new[] { "Pan", "_.PAN " }, new[] { "Orbit", "_.3DORBIT " }, new[] { "Zoom", "_.ZOOM " } })
            {
                var button = new Button { Text = pair[0], Name = "Native" + pair[0], AutoSize = true }; string command = pair[1];
                button.Click += (s, e) => { Pause(); FreeNavigation = true; NavigationCommand = command; }; nav.Controls.Add(button);
            }
            DriveControls.Add(root, "Free navigation", nav);
            var follow = new Button { Name = "Follow", Text = "Return to follow camera", AutoSize = true }; follow.Click += (s, e) => { FreeNavigation = false; Dirty = true; }; DriveControls.Add(root, "", follow);
            var refresh = new Button { Name = "RefreshRoute", Text = "Refresh from actual design", AutoSize = true }; refresh.Click += (s, e) => { Pause(); ReloadRequested = true; }; DriveControls.Add(root, "Design changes", refresh);
            DriveControls.Add(root, "", new Label { AutoSize = true, MaximumSize = new Size(290, 0), Text = "Free navigation pauses the drive. Use the mouse wheel to zoom, Shift + middle mouse to orbit, and middle mouse to pan; Esc finishes the CAD navigation command. Close restores the original view." });
            var actions = DriveControls.Actions(this); var close = new Button { Name = "CloseDrive", Text = "Close / restore view", AutoSize = true };
            close.Click += (s, e) => FinishRequested = true; actions.Controls.Add(close);
            FormClosing += (s, e) => { if (!AllowClose) { e.Cancel = true; FinishRequested = true; Pause(); } };
            Shown += (s, e) => CeWinFormsTheme.Refresh();
        }
        internal bool AllowClose;
        internal void Pause() { Playing = false; play.Text = "Play"; }
        internal void UpdatePosition(double distance, string message)
        {
            updating = true; position.Value = (int)DrivePath.Clamp(distance / path.Length * 10000, 0, 10000); updating = false;
            status.Text = message;
        }
        internal void SetPath(DrivePath route) { path = route; SeekDistance = 0; Dirty = true; }
        private NumericUpDown Number(TableLayoutPanel root, string name, string label, double min, double max, double value, Action<double> assign, int decimals = 1)
        {
            var control = DriveControls.Number(name, min, max, value, decimals);
            control.ValueChanged += (s, e) => { assign((double)control.Value); Dirty = true; };
            DriveControls.Add(root, label, control); return control;
        }
    }
    internal static class DriveControls
    {
        internal static TableLayoutPanel Root(Form form)
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(14) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62)); form.Controls.Add(root); return root;
        }
        internal static FlowLayoutPanel Actions(Form form)
        {
            var actions = new FlowLayoutPanel { Name = "DialogActions", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(12), FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft }; form.Controls.Add(actions); return actions;
        }
        internal static ComboBox Choice(string name, IEnumerable<object> values, object selected)
        {
            var box = new ComboBox { Name = name, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (object item in values) box.Items.Add(item); box.SelectedItem = selected;
            if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0; return box;
        }
        internal static NumericUpDown Number(string name, double min, double max, double value, int decimals)
        {
            return new NumericUpDown { Name = name, Minimum = (decimal)min, Maximum = (decimal)max, Value = (decimal)DrivePath.Clamp(value, min, max), DecimalPlaces = decimals, Increment = decimals == 0 ? 1 : 0.1m };
        }
        internal static void Add(TableLayoutPanel root, string label, Control control)
        {
            int row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 9, 8, 6) }, 0, row);
            control.Dock = DockStyle.Fill; control.Margin = new Padding(0, 5, 0, 6); root.Controls.Add(control, 1, row);
        }
    }
}
