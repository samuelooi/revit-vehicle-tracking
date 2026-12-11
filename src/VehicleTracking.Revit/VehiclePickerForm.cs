using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>Small dialog: choose a vehicle (and optionally a turning radius).</summary>
    public class VehiclePickerForm : Form
    {
        readonly ComboBox _vehicle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly ComboBox _libFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly Label _info = new Label { AutoSize = false, Width = 420, Height = 34, ForeColor = Color.DimGray };
        readonly NumericUpDown _radius = new NumericUpDown { Minimum = 1, Maximum = 200, DecimalPlaces = 2, Increment = 0.5m, Width = 80 };
        readonly bool _askRadius;

        public Vehicle SelectedVehicle => _vehicle.SelectedItem as Vehicle;
        public double RadiusM => (double)_radius.Value;

        public VehiclePickerForm(VehicleLibrary library, string select, bool askRadius, string title, string help)
        {
            _askRadius = askRadius;
            Text = "Vehicle Tracking - " + title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Font = SystemFonts.MessageBoxFont;
            Padding = new Padding(10);

            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            void Row(string label, Control c)
            {
                int r = grid.RowCount++;
                grid.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, r);
                grid.Controls.Add(c, 1, r);
            }
            var helpLabel = new Label { Text = help, AutoSize = true, MaximumSize = new Size(440, 0), Padding = new Padding(0, 0, 0, 8) };
            grid.Controls.Add(helpLabel, 0, grid.RowCount++);
            grid.SetColumnSpan(helpLabel, 2);
            Row("Library:", _libFilter);
            Row("Vehicle:", _vehicle);
            Row("", _info);
            if (askRadius) Row("Radius (m):", _radius);

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            grid.Controls.Add(buttons, 0, grid.RowCount++);
            grid.SetColumnSpan(buttons, 2);
            Controls.Add(grid);
            AcceptButton = ok;
            CancelButton = cancel;

            _vehicle.SelectedIndexChanged += (s, e) => OnVehicle();
            new VehicleChooser(_libFilter, _vehicle, library).Select(select);
        }

        void OnVehicle()
        {
            var v = SelectedVehicle;
            if (v == null) return;
            _info.Text = v.Summary();
            if (_askRadius)
            {
                // default: the minimum radius rounded up to the next 0.5 m
                decimal r = (decimal)(Math.Ceiling(v.MinCentrelineRadiusM * 2) / 2);
                _radius.Value = Math.Max(_radius.Minimum, Math.Min(_radius.Maximum, r));
            }
        }
    }
}
