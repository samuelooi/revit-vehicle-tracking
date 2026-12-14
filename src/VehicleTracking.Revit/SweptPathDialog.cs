using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>Options chosen in the dialog, remembered between runs in the same Revit session.</summary>
    public class SweptPathOptions
    {
        public string VehicleName;
        public double SpeedKmh = 10;
        public double OutlineIntervalM = 10;
        /// <summary>true = outline spacing follows the vehicle (Simulator.AutoOutlineInterval); OutlineIntervalM is then ignored.</summary>
        public bool OutlineSpacingAuto = true;
        public DriveDirection Direction = DriveDirection.Forward;
        public bool StartReversing = false;
        public double ClearanceMm = 0;
        public bool UseVehicleHeight = false;
        public bool DrawEnvelope = true;
        public bool DrawHatch = true;
        public bool DrawWheelTracks = true;
        public bool DrawOutlines = true;
        public bool CheckSteeringRate = true;
        public bool IncludeWheelsInEnvelope = false;
        public bool CreateVolume = true;
        public double VolumeHeightM = 4.0;
        public bool FollowFloors = false;
        /// <summary>true = the 2D swept path is one Generic Model element (all views); false = detail lines in the view.</summary>
        public bool OutputAsModel = true;
        /// <summary>Write the vehicle name and library along each vehicle outline.</summary>
        public bool LabelVehicles = true;

        public static SweptPathOptions Last = new SweptPathOptions();
    }

    public class SweptPathDialog : Form
    {
        VehicleLibrary _library;
        readonly ComboBox _vehicle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly ComboBox _libFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        VehicleChooser _chooser;
        readonly Label _summary = new Label { AutoSize = false, Width = 420, Height = 48, ForeColor = Color.DimGray };
        readonly NumericUpDown _speed = new NumericUpDown { Minimum = 1, Maximum = 80, DecimalPlaces = 0, Width = 80 };
        readonly NumericUpDown _interval = new NumericUpDown { Minimum = 0, Maximum = 200, DecimalPlaces = 1, Increment = 0.5m, Width = 80 };
        readonly CheckBox _intervalAuto = new CheckBox { Text = "Auto (1.5 × vehicle length, min. 10 m)", AutoSize = true, Padding = new Padding(8, 3, 0, 0) };
        readonly ComboBox _direction = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly CheckBox _envelope = new CheckBox { Text = "Swept envelope (body outline)", AutoSize = true };
        readonly CheckBox _hatch = new CheckBox { Text = "Hatch the envelope (detail lines output only)", AutoSize = true };
        readonly CheckBox _wheels = new CheckBox { Text = "Wheel tracks (outside tyre edges)", AutoSize = true };
        readonly CheckBox _outlines = new CheckBox { Text = "Vehicle outlines along the path", AutoSize = true };
        readonly CheckBox _rate = new CheckBox { Text = "Check steering rate (lock-to-lock time at speed)", AutoSize = true };
        readonly CheckBox _wheelsEnv = new CheckBox { Text = "Include tyres in the envelope", AutoSize = true };
        readonly CheckBox _volume = new CheckBox { Text = "Create 3D swept volume (Generic Model)", AutoSize = true };
        readonly NumericUpDown _height = new NumericUpDown { Minimum = 0.1m, Maximum = 50, DecimalPlaces = 2, Increment = 0.1m, Width = 80 };
        readonly NumericUpDown _clearance = new NumericUpDown { Minimum = 0, Maximum = 3000, DecimalPlaces = 0, Increment = 50, Width = 80 };
        readonly CheckBox _vehHeight = new CheckBox { Text = "Use the vehicle's height + clearance instead", AutoSize = true };
        readonly ComboBox _output = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly CheckBox _labels = new CheckBox { Text = "Vehicle name at start, end and reversing points", AutoSize = true };
        readonly CheckBox _follow = new CheckBox { Text = "Follow floors / ramps (select them after the path)", AutoSize = true };

        public SweptPathOptions Options { get; private set; }
        public Vehicle SelectedVehicle => _vehicle.SelectedItem as Vehicle;

        public SweptPathDialog(VehicleLibrary library, SweptPathOptions initial, bool allow3D = true)
        {
            _library = library;
            Text = "Vehicle Tracking - Swept Path";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Font = SystemFonts.MessageBoxFont;
            Padding = new Padding(10);

            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var libButton = new Button { Text = "Library...", AutoSize = true };
            libButton.Click += (s, e) => EditLibrary();
            var vehicleRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            vehicleRow.Controls.Add(_vehicle);
            vehicleRow.Controls.Add(libButton);

            AddRow(grid, "Library:", _libFilter);
            AddRow(grid, "Vehicle:", vehicleRow);
            AddRow(grid, "", _summary);
            AddRow(grid, "Speed (km/h):", _speed);
            var spacingRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            spacingRow.Controls.Add(_interval);
            spacingRow.Controls.Add(_intervalAuto);
            AddRow(grid, "Outline spacing (m):", spacingRow);
            AddRow(grid, "Manoeuvre:", _direction);
            var clrRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            clrRow.Controls.Add(_clearance);
            clrRow.Controls.Add(new Label { Text = "added round the envelope (2D outline and 3D volume)", AutoSize = true, Padding = new Padding(0, 6, 0, 0), ForeColor = Color.DimGray });
            AddRow(grid, "Clearance (mm):", clrRow);
            var checks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            checks.Controls.AddRange(new Control[] { _envelope, _hatch, _wheels, _outlines, _labels, _rate, _wheelsEnv });
            AddRow(grid, "Draw:", checks);
            AddRow(grid, "2D output:", _output);

            var heightRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            heightRow.Controls.Add(new Label { Text = "Height (m):", AutoSize = true, Padding = new Padding(18, 6, 0, 0) });
            heightRow.Controls.Add(_height);
            var vol = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            vol.Controls.AddRange(new Control[] { _volume, heightRow, _vehHeight, _follow });
            AddRow(grid, "3D:", vol);

            var ok = new Button { Text = "Pick Path >", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            grid.Controls.Add(buttons, 0, grid.RowCount);
            grid.SetColumnSpan(buttons, 2);
            Controls.Add(grid);
            AcceptButton = ok;
            CancelButton = cancel;

            _direction.Items.AddRange(new object[]
            {
                "Forward (path = front axle)",
                "Reverse (path = rear axle)",
                "Forward, reversing where the path doubles back (path = rear axle)",
                "Reverse, going forward where the path doubles back (path = rear axle)",
            });
            _output.Items.AddRange(new object[]
            {
                "Generic Model - one element, shows in all plans, sections and 3D",
                "Detail lines + hatch - annotation in this view only",
            });
            _vehicle.SelectedIndexChanged += (s, e) => UpdateSummary();
            void SyncHatch() => _hatch.Enabled = _envelope.Checked && _output.SelectedIndex == 1;
            _envelope.CheckedChanged += (s, e) => SyncHatch();
            _output.SelectedIndexChanged += (s, e) => SyncHatch();

            FillVehicles(initial.VehicleName);
            _speed.Value = (decimal)Math.Max(1, Math.Min(80, initial.SpeedKmh));
            _interval.Value = (decimal)Math.Max(0, Math.Min(200, initial.OutlineIntervalM));
            _intervalAuto.Checked = initial.OutlineSpacingAuto;
            _intervalAuto.CheckedChanged += (s, e) => SyncInterval();
            _vehicle.SelectedIndexChanged += (s, e) => SyncInterval();
            _outlines.CheckedChanged += (s, e) => SyncInterval();
            SyncInterval();
            _direction.SelectedIndex = initial.Direction == DriveDirection.Reverse ? 1
                : initial.Direction == DriveDirection.Mixed ? (initial.StartReversing ? 3 : 2) : 0;
            _clearance.Value = (decimal)Math.Max(0, Math.Min(3000, initial.ClearanceMm));
            _vehHeight.Checked = initial.UseVehicleHeight;
            _envelope.Checked = initial.DrawEnvelope;
            _hatch.Checked = initial.DrawHatch;
            _wheels.Checked = initial.DrawWheelTracks;
            _outlines.Checked = initial.DrawOutlines;
            _rate.Checked = initial.CheckSteeringRate;
            _wheelsEnv.Checked = initial.IncludeWheelsInEnvelope;
            _labels.Checked = initial.LabelVehicles;
            _output.SelectedIndex = initial.OutputAsModel && allow3D ? 0 : 1;
            _output.Enabled = allow3D;
            SyncHatch();
            _volume.Checked = initial.CreateVolume && allow3D;
            _height.Value = (decimal)Math.Max(0.1, Math.Min(50, initial.VolumeHeightM));
            _follow.Checked = initial.FollowFloors;
            _volume.Enabled = allow3D;
            if (!allow3D) _volume.Text += " - not available in drafting views";
            void Sync3D()
            {
                _follow.Enabled = _vehHeight.Enabled = _volume.Checked;
                _height.Enabled = _volume.Checked && !_vehHeight.Checked;
            }
            _vehHeight.CheckedChanged += (s, e) => Sync3D();
            _direction.SelectedIndexChanged += (s, e) =>
            {
                var v = SelectedVehicle;
                if (v != null && v.IsArticulated && (_direction.SelectedIndex == 1 || _direction.SelectedIndex == 3))
                {
                    MessageBox.Show(this, "Reversing is only available for rigid vehicles.", Text);
                    _direction.SelectedIndex = 0;
                }
            };
            _volume.CheckedChanged += (s, e) => Sync3D();
            Sync3D();

            FormClosing += OnClosing;
        }

        static void AddRow(TableLayoutPanel grid, string label, Control c)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Padding = new Padding(0, 6, 0, 0) }, 0, row);
            grid.Controls.Add(c, 1, row);
        }

        public void EnsureVehicle(Vehicle v)
        {
            if (v != null && !_library.Vehicles.Any(x => x.Name == v.Name)) _library.Vehicles.Add(v);
            FillVehicles(v?.Name);
        }

        void FillVehicles(string select)
        {
            if (_chooser == null) _chooser = new VehicleChooser(_libFilter, _vehicle, _library);
            _chooser.SetLibrary(_library);
            _chooser.Select(select);
        }

        void UpdateSummary()
        {
            var v = SelectedVehicle;
            _summary.Text = v == null ? "" : (string.IsNullOrEmpty(v.Description) ? "" : v.Description + "\n") + v.Summary();
            bool artic = v != null && v.IsArticulated;
            if (artic && (_direction.SelectedIndex == 1 || _direction.SelectedIndex == 3)) _direction.SelectedIndex = 0;
        }

        /// <summary>With Auto ticked the box shows the spacing that will be used for the chosen vehicle.</summary>
        void SyncInterval()
        {
            _intervalAuto.Enabled = _outlines.Checked;
            _interval.Enabled = _outlines.Checked && !_intervalAuto.Checked;
            if (_intervalAuto.Checked && SelectedVehicle != null)
                _interval.Value = (decimal)Math.Min(200, Simulator.AutoOutlineInterval(SelectedVehicle));
        }

        void EditLibrary()
        {
            try
            {
                string current = SelectedVehicle?.Name;
                using (var f = new VehicleLibraryForm(new LibraryStore(App.LibraryPath, App.SharedLibraryPath), current, pickMode: true))
                {
                    var r = f.ShowDialog(this);
                    if (r == DialogResult.OK) current = f.SelectedVehicleName;
                    if (r == DialogResult.OK || f.Saved)
                    {
                        _library = App.LoadLibrary();
                        FillVehicles(current);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open the vehicle library:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK) return;
            if (SelectedVehicle == null)
            {
                MessageBox.Show(this, "Choose a vehicle.", Text);
                e.Cancel = true;
                return;
            }
            Options = new SweptPathOptions
            {
                VehicleName = SelectedVehicle.Name,
                SpeedKmh = (double)_speed.Value,
                OutlineIntervalM = (double)_interval.Value,
                OutlineSpacingAuto = _intervalAuto.Checked,
                Direction = _direction.SelectedIndex == 0 ? DriveDirection.Forward
                    : _direction.SelectedIndex == 1 ? DriveDirection.Reverse : DriveDirection.Mixed,
                StartReversing = _direction.SelectedIndex == 3,
                ClearanceMm = (double)_clearance.Value,
                UseVehicleHeight = _vehHeight.Checked,
                DrawEnvelope = _envelope.Checked,
                DrawHatch = _hatch.Checked,
                DrawWheelTracks = _wheels.Checked,
                DrawOutlines = _outlines.Checked,
                CheckSteeringRate = _rate.Checked,
                IncludeWheelsInEnvelope = _wheelsEnv.Checked,
                CreateVolume = _volume.Enabled && _volume.Checked,
                VolumeHeightM = (double)_height.Value,
                FollowFloors = _follow.Checked,
                OutputAsModel = _output.SelectedIndex == 0,
                LabelVehicles = _labels.Checked,
            };
        }
    }
}
