using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>
    /// Vehicle Library manager: browse and search all vehicles, see a dimensioned plan and the turning radii,
    /// and create / duplicate / edit / delete your own vehicles. Built-in and office vehicles are read-only.
    /// </summary>
    public class VehicleLibraryForm : Form
    {
        readonly LibraryStore _store;
        readonly bool _pickMode;
        LibraryEntry _current;
        bool _dirty, _loading;

        // left
        readonly TextBox _search = new TextBox { Dock = DockStyle.Top };
        readonly TreeView _tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ShowLines = false, FullRowSelect = true, ItemHeight = 22, BorderStyle = BorderStyle.None };
        readonly Button _new = new Button { Text = "New ▾", AutoSize = true };
        readonly Button _duplicate = new Button { Text = "Duplicate", AutoSize = true };
        readonly Button _delete = new Button { Text = "Delete", AutoSize = true };

        // right
        readonly Label _title = new Label { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 13f, FontStyle.Bold), ForeColor = Color.FromArgb(38, 70, 83) };
        readonly Label _subtitle = new Label { AutoSize = true, ForeColor = Color.DimGray };
        readonly Panel _banner = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.FromArgb(255, 244, 214), Padding = new Padding(8, 0, 8, 0), Visible = false };
        readonly Label _bannerText = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button _bannerButton = new Button { Text = "Duplicate to edit", AutoSize = true, Dock = DockStyle.Right };
        readonly Panel _preview = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Color.White };
        readonly FlowLayoutPanel _figures = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 4, 0, 4) };

        // editor
        readonly TextBox _name = new TextBox { Width = 320 };
        readonly ComboBox _library = new ComboBox { Width = 320, DropDownStyle = ComboBoxStyle.DropDown };
        readonly ComboBox _category = new ComboBox { Width = 320, DropDownStyle = ComboBoxStyle.DropDown };
        readonly TextBox _description = new TextBox { Width = 520, Height = 54, Multiline = true, ScrollBars = ScrollBars.Vertical };
        readonly NumericUpDown _steer = new NumericUpDown { Minimum = 1, Maximum = 88, DecimalPlaces = 1, Increment = 0.5m, Width = 80 };
        readonly Button _fromRadius = new Button { Text = "Set from turning radius…", AutoSize = true };
        readonly NumericUpDown _lockTime = new NumericUpDown { Minimum = 0.5m, Maximum = 30, DecimalPlaces = 1, Increment = 0.5m, Width = 80 };
        readonly DataGridView _grid = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
        };
        readonly Button _addTrailer = new Button { Text = "Add trailer", AutoSize = true };
        readonly Button _removeTrailer = new Button { Text = "Remove last trailer", AutoSize = true };
        readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };

        // bottom
        readonly Label _status = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray };
        readonly Button _more = new Button { Text = "More ▾", AutoSize = true };
        readonly Button _save = new Button { Text = "Save", AutoSize = true, Enabled = false };
        readonly Button _use = new Button { Text = "Use this vehicle", AutoSize = true };
        readonly Button _close = new Button { Text = "Close", AutoSize = true };

        readonly ImageList _icons = new ImageList { ImageSize = new Size(12, 12), ColorDepth = ColorDepth.Depth32Bit };

        /// <summary>The vehicle chosen with "Use this vehicle" (pick mode), else the last one shown.</summary>
        public string SelectedVehicleName => _current?.Vehicle.Name;
        /// <summary>True if anything was saved, so callers should reload the library.</summary>
        public bool Saved { get; private set; }

        public VehicleLibraryForm(LibraryStore store, string select = null, bool pickMode = false)
        {
            _store = store;
            _pickMode = pickMode;
            Text = "Vehicle Tracking - Vehicle Library";
            Font = SystemFonts.MessageBoxFont;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1180, 780);
            MinimumSize = new Size(900, 600);
            KeyPreview = true;
            ShowIcon = false;

            _icons.Images.Add("BuiltIn", Dot(Color.FromArgb(150, 160, 168)));
            _icons.Images.Add("Office", Dot(Color.FromArgb(52, 120, 200)));
            _icons.Images.Add("Mine", Dot(Color.FromArgb(42, 157, 143)));
            _icons.Images.Add("Folder", new Bitmap(12, 12));
            _tree.ImageList = _icons;

            BuildLayout();
            WireEvents();
            FillTree(select);
            if (_current == null) ShowEntry(null);
        }

        // ================================================================== layout

        void BuildLayout()
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };
            Controls.Add(split);

            // ---- left: search, tree, buttons, legend
            SetCue(_search, "Search name, category or description");
            var leftButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
            leftButtons.Controls.AddRange(new Control[] { _new, _duplicate, _delete });
            var legend = new Label
            {
                Dock = DockStyle.Bottom, AutoSize = false, Height = 22, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft,
                Text = "●  built-in      ●  office      ●  yours (editable)",
            };
            legend.Paint += (s, e) =>
            {
                // colour the three bullets
                var g = e.Graphics;
                g.Clear(legend.BackColor);
                float x = 0;
                foreach (var (label, key) in new[] { ("built-in", "BuiltIn"), ("office", "Office"), ("yours (editable)", "Mine") })
                {
                    g.DrawImage(_icons.Images[key], x, 5);
                    TextRenderer.DrawText(g, label, Font, new Point((int)x + 16, 3), Color.DimGray);
                    x += 18 + TextRenderer.MeasureText(label, Font).Width + 10;
                }
            };
            var treeHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            treeHost.Controls.Add(_tree);
            split.Panel1.Padding = new Padding(8);
            split.Panel1.Controls.Add(treeHost);
            split.Panel1.Controls.Add(_search);
            split.Panel1.Controls.Add(leftButtons);
            split.Panel1.Controls.Add(legend);

            // ---- right
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            split.Panel2.Controls.Add(right);

            var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            header.Controls.Add(_title);
            header.Controls.Add(_subtitle);
            _banner.Controls.Add(_bannerText);
            _banner.Controls.Add(_bannerButton);

            var previewBox = new GroupBox { Text = "Plan (front to the right) and turning radii", Dock = DockStyle.Fill, Padding = new Padding(6) };
            previewBox.Controls.Add(_preview);
            previewBox.Controls.Add(_figures);

            var rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
            rightSplit.Panel1.Controls.Add(previewBox);
            rightSplit.Panel2.Controls.Add(_tabs);

            // general tab
            var general = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(6) };
            general.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            general.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow(general, "Name:", _name);
            AddRow(general, "Library:", _library);
            AddRow(general, "Category:", _category);
            AddRow(general, "Description / source:", _description);
            var steerRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            steerRow.Controls.Add(_steer);
            steerRow.Controls.Add(new Label { Text = "° at the front wheels (centre of the axle)", AutoSize = true, Padding = new Padding(0, 6, 8, 0), ForeColor = Color.DimGray });
            steerRow.Controls.Add(_fromRadius);
            AddRow(general, "Max steering angle:", steerRow);
            var lockRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            lockRow.Controls.Add(_lockTime);
            lockRow.Controls.Add(new Label { Text = "s, full left to full right (used for the steering-rate check)", AutoSize = true, Padding = new Padding(0, 6, 0, 0), ForeColor = Color.DimGray });
            AddRow(general, "Lock-to-lock time:", lockRow);
            var generalTab = new TabPage("General");
            generalTab.Controls.Add(general);

            // dimensions tab
            var dimTab = new TabPage("Dimensions (mm)");
            var dimButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
            dimButtons.Controls.AddRange(new Control[] { _addTrailer, _removeTrailer,
                new Label { Text = "Tip: hover over a row name for what it means. Values are in millimetres.", AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(8, 6, 0, 0) } });
            dimTab.Controls.Add(_grid);
            dimTab.Controls.Add(dimButtons);
            _tabs.TabPages.Add(generalTab);
            _tabs.TabPages.Add(dimTab);

            right.Controls.Add(rightSplit);
            right.Controls.Add(_banner);
            right.Controls.Add(header);
            Shown += (s, e) => { try { rightSplit.SplitterDistance = (int)(rightSplit.Height * 0.48); split.SplitterDistance = 330; } catch { } };

            // ---- bottom bar
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 44, ColumnCount = 3, Padding = new Padding(8, 6, 8, 6) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var rightButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            if (_pickMode) rightButtons.Controls.Add(_use);
            rightButtons.Controls.Add(_save);
            rightButtons.Controls.Add(_close);
            bottom.Controls.Add(_more, 0, 0);
            bottom.Controls.Add(_status, 1, 0);
            bottom.Controls.Add(rightButtons, 2, 0);
            Controls.Add(bottom);
            CancelButton = _close;

            SetupGrid();
        }

        static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            int r = t.RowCount++;
            t.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 8, 0) }, 0, r);
            t.Controls.Add(c, 1, r);
        }

        // ================================================================== dimension grid (rows = dimensions, columns = units)

        class Row
        {
            public string Label, Tip;
            public Func<VehicleUnit, double> Get;
            public Action<VehicleUnit, double> Set;
            public Func<int, int, bool> Applies = (k, n) => true;   // (unit index, unit count)
        }

        static readonly Row[] Rows =
        {
            new Row { Label = "Wheelbase", Tip = "Front axle (or hitch, for a trailer) to the effective rear axle. For tandem axles use the centre of the group.",
                Get = u => u.Wheelbase, Set = (u, x) => u.Wheelbase = x },
            new Row { Label = "Front overhang", Tip = "Front axle (or hitch, for a trailer) to the front of the body.",
                Get = u => u.FrontOverhang, Set = (u, x) => u.FrontOverhang = x },
            new Row { Label = "Rear overhang", Tip = "Effective rear axle to the back of the body.",
                Get = u => u.RearOverhang, Set = (u, x) => u.RearOverhang = x },
            new Row { Label = "Body width", Tip = "Overall width, excluding mirrors.", Get = u => u.BodyWidth, Set = (u, x) => u.BodyWidth = x },
            new Row { Label = "Track width", Tip = "Centre to centre of the tyres (or tyre groups) across an axle.", Get = u => u.TrackWidth, Set = (u, x) => u.TrackWidth = x },
            new Row { Label = "Front tyre width", Tip = "Width of one front tyre.", Get = u => u.FrontTyreWidth, Set = (u, x) => u.FrontTyreWidth = x },
            new Row { Label = "Rear tyre width", Tip = "Width of one rear tyre, or of a dual-tyre set.", Get = u => u.RearTyreWidth, Set = (u, x) => u.RearTyreWidth = x },
            new Row { Label = "Tyre diameter", Tip = "Outside diameter of the tyres (drawn in plan).", Get = u => u.TyreDiameter, Set = (u, x) => u.TyreDiameter = x },
            new Row { Label = "Hitch behind rear axle", Tip = "Where the next trailer is coupled: distance behind this unit's rear axle. Negative = in front of it (a fifth wheel).",
                Get = u => u.HitchOffset, Set = (u, x) => u.HitchOffset = x, Applies = (k, n) => k < n - 1 },
            new Row { Label = "Max articulation (°)", Tip = "Largest angle between this unit and the one in front before it jack-knifes.",
                Get = u => u.MaxArticulationDeg, Set = (u, x) => u.MaxArticulationDeg = x, Applies = (k, n) => k > 0 },
            new Row { Label = "Body height", Tip = "Highest point. Used for the 3D swept volume when 'Use the vehicle's height' is ticked.", Get = u => u.BodyHeight, Set = (u, x) => u.BodyHeight = x },
            new Row { Label = "Front overhang clearance", Tip = "Ground clearance under the front overhang (ramp check).", Get = u => u.FrontOverhangClearance, Set = (u, x) => u.FrontOverhangClearance = x },
            new Row { Label = "Rear overhang clearance", Tip = "Ground clearance under the rear overhang (ramp check).", Get = u => u.RearOverhangClearance, Set = (u, x) => u.RearOverhangClearance = x },
            new Row { Label = "Underbody clearance", Tip = "Ground clearance between the axles (ramp check).", Get = u => u.UnderbodyClearance, Set = (u, x) => u.UnderbodyClearance = x },
        };

        void SetupGrid()
        {
            _grid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 242, 244);
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
            _grid.ShowCellToolTips = true;
        }

        void FillGrid()
        {
            _loading = true;
            _grid.Columns.Clear();
            _grid.Rows.Clear();
            var v = _current?.Vehicle;
            if (v == null) { _loading = false; return; }
            bool ro = !_current.Editable;
            _grid.ReadOnly = ro;
            var head = new DataGridViewTextBoxColumn { HeaderText = "", ReadOnly = true, Width = 190, SortMode = DataGridViewColumnSortMode.NotSortable };
            head.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            head.DefaultCellStyle.BackColor = Color.FromArgb(248, 249, 250);
            _grid.Columns.Add(head);
            for (int k = 0; k < v.Units.Count; k++)
                _grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = k == 0 ? (v.IsArticulated ? "Unit 1 (towing)" : "Vehicle") : $"Trailer {k}",
                    Width = 130, SortMode = DataGridViewColumnSortMode.NotSortable,
                });

            // unit names
            int r = _grid.Rows.Add();
            _grid.Rows[r].Cells[0].Value = "Name";
            for (int k = 0; k < v.Units.Count; k++) { _grid.Rows[r].Cells[k + 1].Value = v.Units[k].Name; _grid.Rows[r].Cells[k + 1].Style.Alignment = DataGridViewContentAlignment.MiddleLeft; }
            foreach (var row in Rows)
            {
                r = _grid.Rows.Add();
                _grid.Rows[r].Tag = row;
                _grid.Rows[r].Cells[0].Value = row.Label;
                _grid.Rows[r].Cells[0].ToolTipText = row.Tip;
                for (int k = 0; k < v.Units.Count; k++)
                {
                    var cell = _grid.Rows[r].Cells[k + 1];
                    if (row.Applies(k, v.Units.Count)) { cell.Value = row.Get(v.Units[k]).ToString("0.#", CultureInfo.CurrentCulture); cell.ToolTipText = row.Tip; }
                    else { cell.Value = "–"; cell.ReadOnly = true; cell.Style.ForeColor = Color.Silver; cell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter; }
                }
            }
            _grid.DefaultCellStyle.ForeColor = ro ? Color.DimGray : SystemColors.ControlText;
            _loading = false;
        }

        void GridEdited(int rowIndex, int col)
        {
            if (_loading || _current == null || !_current.Editable || col < 1) return;
            var v = _current.Vehicle;
            var unit = v.Units[col - 1];
            var cell = _grid.Rows[rowIndex].Cells[col];
            string text = Convert.ToString(cell.Value)?.Trim() ?? "";
            if (rowIndex == 0)
            {
                unit.Name = text.Length == 0 ? "Unit" : text;
            }
            else
            {
                var row = (Row)_grid.Rows[rowIndex].Tag;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double x) &&
                    !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out x))
                {
                    _loading = true;
                    cell.Value = row.Get(unit).ToString("0.#", CultureInfo.CurrentCulture);
                    _loading = false;
                    SetStatus($"\"{text}\" is not a number.", true);
                    return;
                }
                row.Set(unit, x);
            }
            Changed();
        }

        // ================================================================== tree

        void FillTree(string select)
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            string q = _search.Text.Trim();
            TreeNode toSelect = null;
            foreach (var libName in _store.LibraryNames())
            {
                var items = _store.Entries.Where(e => e.LibraryName == libName && Matches(e, q))
                    .OrderBy(e => e.Vehicle.Category).ThenBy(e => e.Vehicle.OverallLengthMm).ToList();
                if (items.Count == 0) continue;
                var ln = new TreeNode($"{libName}  ({items.Count})") { ImageKey = "Folder", SelectedImageKey = "Folder", ForeColor = Color.FromArgb(38, 70, 83) };
                foreach (var e in items)
                {
                    var n = new TreeNode(e.Vehicle.Name) { Tag = e, ImageKey = e.Source.ToString(), SelectedImageKey = e.Source.ToString(),
                        ToolTipText = $"{e.Vehicle.Category}, {e.Vehicle.OverallLengthMm / 1000:0.0} m" };
                    ln.Nodes.Add(n);
                    if (e.Vehicle.Name == select || e == _current && select == null) toSelect = n;
                }
                _tree.Nodes.Add(ln);
                if (q.Length > 0 || toSelect?.Parent == ln || libName.StartsWith("Singapore") || libName == "Custom" || libName == "Office") ln.Expand();
            }
            _tree.ShowNodeToolTips = true;
            _tree.EndUpdate();
            if (toSelect == null && q.Length > 0) toSelect = _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).FirstOrDefault();
            if (toSelect != null) { _tree.SelectedNode = toSelect; toSelect.EnsureVisible(); }
            else if (_tree.Nodes.Count == 0) SetStatus("No vehicles match the search.", false);
        }

        static bool Matches(LibraryEntry e, string q)
        {
            if (q.Length == 0) return true;
            var v = e.Vehicle;
            return new[] { v.Name, v.Category, v.Description, v.Library }.Any(s => s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ================================================================== show / edit one vehicle

        void ShowEntry(LibraryEntry e)
        {
            _current = e;
            _loading = true;
            bool has = e != null;
            bool edit = has && e.Editable;
            var v = e?.Vehicle;

            _title.Text = has ? v.Name : "Select a vehicle";
            _subtitle.Text = has ? $"{e.LibraryName}  ·  {v.Category}  ·  {SourceText(e)}" : "";
            _banner.Visible = has && !edit;
            if (has && !edit)
            {
                _bannerText.Text = e.Source == VehicleSource.Office
                    ? "Office vehicle: maintained by your BIM manager in the office library file. Duplicate it to make your own variant."
                    : "Built-in vehicle (read-only). Duplicate it to make your own version, e.g. with a different turning radius.";
            }

            foreach (Control c in new Control[] { _name, _library, _category, _description, _steer, _lockTime, _fromRadius, _addTrailer, _removeTrailer })
                c.Enabled = edit;
            _description.ReadOnly = !edit;
            _description.Enabled = has;
            _duplicate.Enabled = has;
            _delete.Enabled = edit;
            _delete.Text = has && _store.CanRevert(e) ? "Revert to built-in" : "Delete";
            _use.Enabled = has;

            _library.Items.Clear();
            foreach (var n in _store.LibraryNames().Where(n => n != "Office")) _library.Items.Add(n);
            if (!_library.Items.Contains("Custom")) _library.Items.Add("Custom");
            _category.Items.Clear();
            foreach (var c in _store.Entries.Select(x => x.Vehicle.Category).Where(c => !string.IsNullOrEmpty(c)).Distinct().OrderBy(c => c)) _category.Items.Add(c);

            if (has)
            {
                _name.Text = v.Name;
                _library.Text = e.LibraryName;
                _category.Text = v.Category;
                _description.Text = v.Description;
                _steer.Value = Clamp((decimal)v.MaxSteeringAngleDeg, _steer.Minimum, _steer.Maximum);
                _lockTime.Value = Clamp((decimal)v.LockToLockTimeSec, _lockTime.Minimum, _lockTime.Maximum);
            }
            else
            {
                _name.Text = _library.Text = _category.Text = _description.Text = "";
            }
            _removeTrailer.Enabled = edit && v.Units.Count > 1;
            _loading = false;
            FillGrid();
            RefreshFigures();
            _preview.Invalidate();
            UpdateStatus();
        }

        static decimal Clamp(decimal x, decimal lo, decimal hi) => Math.Max(lo, Math.Min(hi, x));

        static string SourceText(LibraryEntry e) =>
            e.Source == VehicleSource.BuiltIn ? "built-in, read-only" : e.Source == VehicleSource.Office ? "office library, read-only" : "your vehicle";

        void GeneralEdited()
        {
            if (_loading || _current == null || !_current.Editable) return;
            var v = _current.Vehicle;
            bool regroup = v.Name != _name.Text.Trim() || (v.Library ?? "") != _library.Text.Trim() || v.Category != _category.Text.Trim();
            v.Name = _name.Text.Trim();
            v.Library = string.IsNullOrWhiteSpace(_library.Text) ? "Custom" : _library.Text.Trim();
            v.Category = _category.Text.Trim();
            v.Description = _description.Text;
            v.MaxSteeringAngleDeg = (double)_steer.Value;
            v.LockToLockTimeSec = (double)_lockTime.Value;
            _title.Text = v.Name;
            _subtitle.Text = $"{_current.LibraryName}  ·  {v.Category}  ·  {SourceText(_current)}";
            if (regroup && _tree.SelectedNode?.Tag == _current)
            {
                _tree.SelectedNode.Text = v.Name;   // the tree is regrouped when the field loses focus
            }
            Changed();
        }

        void Changed()
        {
            _dirty = true;
            _save.Enabled = true;
            if (!Text.EndsWith("*")) Text += " *";
            RefreshFigures();
            _preview.Invalidate();
            UpdateStatus();
        }

        void UpdateStatus()
        {
            if (_current != null && _current.Editable)
            {
                var p = _store.Problems(_current);
                if (p.Count > 0) { SetStatus("⚠ " + p[0], true); return; }
            }
            SetStatus(_dirty ? "Unsaved changes." : $"{_store.Entries.Count} vehicles  ·  your file: {_store.UserPath}  ·  office library: {_store.SharedStatus}", false);
        }

        void SetStatus(string text, bool warn)
        {
            _status.Text = text;
            _status.ForeColor = warn ? Color.FromArgb(190, 60, 30) : Color.DimGray;
        }

        // ================================================================== figures (turning radii)

        void RefreshFigures()
        {
            _figures.SuspendLayout();
            _figures.Controls.Clear();
            var v = _current?.Vehicle;
            if (v != null)
            {
                try
                {
                    v.Validate();
                    var tc = TurningCircle.Compute(v);
                    Tile("Length", $"{v.OverallLengthMm / 1000:0.00} m");
                    Tile("Width", $"{v.Units.Max(u => u.BodyWidth) / 1000:0.00} m");
                    Tile("Height", v.MaxBodyHeightMm > 0 ? $"{v.MaxBodyHeightMm / 1000:0.00} m" : "–");
                    Tile("Max steer", $"{v.MaxSteeringAngleDeg:0.0}°");
                    Tile("Wall to wall", $"R {tc.OuterBodyRadius:0.00} m", "Outer body radius in a 180° full-lock turn (AASHTO method).", true);
                    Tile("Kerb to kerb", $"R {tc.OuterFrontTyreRadius:0.00} m", "Outer front tyre radius.");
                    Tile("Inner body", $"R {Math.Max(0, tc.InnerBodyRadius):0.00} m", "Inner body radius: the island / kerb the vehicle can turn round.");
                    Tile("Centreline", $"R {tc.CentrelineRadius:0.00} m", "Front axle centre radius.");
                }
                catch (Exception ex)
                {
                    _figures.Controls.Add(new Label { Text = "Turning radii not available: " + ex.Message, AutoSize = true, ForeColor = Color.FromArgb(190, 60, 30) });
                }
            }
            _figures.ResumeLayout();
        }

        void Tile(string label, string value, string tip = null, bool accent = false)
        {
            var p = new Panel { Width = 112, Height = 46, Margin = new Padding(0, 0, 6, 0), BackColor = accent ? Color.FromArgb(225, 242, 239) : Color.FromArgb(244, 246, 247) };
            var l = new Label { Text = label, AutoSize = false, Dock = DockStyle.Top, Height = 18, ForeColor = Color.DimGray, Padding = new Padding(6, 3, 0, 0) };
            var val = new Label { Text = value, AutoSize = false, Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), ForeColor = Color.FromArgb(38, 70, 83), Padding = new Padding(4, 0, 0, 0) };
            p.Controls.Add(val);
            p.Controls.Add(l);
            if (tip != null) { var tt = new ToolTip(); tt.SetToolTip(p, tip); tt.SetToolTip(l, tip); tt.SetToolTip(val, tip); }
            _figures.Controls.Add(p);
        }

        // ================================================================== events and actions

        void WireEvents()
        {
            _search.TextChanged += (s, e) => FillTree(_current?.Vehicle.Name);
            _tree.AfterSelect += (s, e) => { if (e.Node?.Tag is LibraryEntry le && le != _current) ShowEntry(le); };
            _tree.NodeMouseDoubleClick += (s, e) => { if (_pickMode && e.Node?.Tag is LibraryEntry) Use(); };
            _preview.Paint += (s, e) =>
            {
                if (_current == null) return;
                VehiclePlanRenderer.Draw(e.Graphics, new Rectangle(4, 4, _preview.Width - 8, _preview.Height - 8), _current.Vehicle, Font);
            };
            _preview.Resize += (s, e) => _preview.Invalidate();

            foreach (var c in new Control[] { _name, _library, _category, _description }) c.TextChanged += (s, e) => GeneralEdited();
            _steer.ValueChanged += (s, e) => GeneralEdited();
            _lockTime.ValueChanged += (s, e) => GeneralEdited();
            foreach (var c in new Control[] { _name, _library, _category }) c.Leave += (s, e) => { if (!_loading) FillTree(_current?.Vehicle.Name); };
            _grid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0) GridEdited(e.RowIndex, e.ColumnIndex); };

            var newMenu = new ContextMenuStrip();
            newMenu.Items.Add("Rigid vehicle (car, truck, bus)", null, (s, e) => AddNew(false));
            newMenu.Items.Add("Articulated vehicle (prime mover + trailer)", null, (s, e) => AddNew(true));
            _new.Click += (s, e) => newMenu.Show(_new, new Point(0, _new.Height));
            _duplicate.Click += (s, e) => Duplicate();
            _bannerButton.Click += (s, e) => Duplicate();
            _delete.Click += (s, e) => Delete();
            _fromRadius.Click += (s, e) => SetFromRadius();
            _addTrailer.Click += (s, e) => AddTrailer();
            _removeTrailer.Click += (s, e) =>
            {
                if (_current == null || _current.Vehicle.Units.Count < 2) return;
                _current.Vehicle.Units.RemoveAt(_current.Vehicle.Units.Count - 1);
                _removeTrailer.Enabled = _current.Vehicle.Units.Count > 1;
                FillGrid();
                Changed();
            };

            var more = new ContextMenuStrip();
            more.Items.Add("Import vehicles from a file…", null, (s, e) => Import());
            more.Items.Add("Export this vehicle…", null, (s, e) => Export(false));
            more.Items.Add("Export all my vehicles… (e.g. for the office library)", null, (s, e) => Export(true));
            more.Items.Add(new ToolStripSeparator());
            more.Items.Add("Open the library folder", null, (s, e) => Open(Path.GetDirectoryName(_store.UserPath)));
            more.Items.Add("Edit Vehicles.xml directly (advanced)", null, (s, e) => EditXml());
            _more.Click += (s, e) => more.Show(_more, new Point(0, -more.PreferredSize.Height));

            _save.Click += (s, e) => Save();
            _use.Click += (s, e) => Use();
            _close.Click += (s, e) => Close();
            FormClosing += (s, e) =>
            {
                if (!_dirty) return;
                var r = MessageBox.Show(this, "Save your changes to the vehicle library?", Text.TrimEnd(' ', '*'), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) e.Cancel = true;
                else if (r == DialogResult.Yes && !Save()) e.Cancel = true;
            };
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S) { Save(); e.Handled = true; }
                if (e.Control && e.KeyCode == Keys.F) { _search.Focus(); _search.SelectAll(); e.Handled = true; }
                if (e.Control && e.KeyCode == Keys.D) { Duplicate(); e.Handled = true; }
            };
        }

        void AddNew(bool articulated)
        {
            var e = _store.AddNew(articulated);
            _search.Text = "";
            FillTree(e.Vehicle.Name);
            ShowEntry(e);
            Changed();
            _tabs.SelectedIndex = 0;
            _name.Focus();
            _name.SelectAll();
        }

        void Duplicate()
        {
            if (_current == null) return;
            var e = _store.Duplicate(_current);
            _search.Text = "";
            FillTree(e.Vehicle.Name);
            ShowEntry(e);
            Changed();
            _tabs.SelectedIndex = 0;
            _name.Focus();
            _name.SelectAll();
        }

        void Delete()
        {
            if (_current == null || !_current.Editable) return;
            string name = _current.Vehicle.Name;
            bool revert = _store.CanRevert(_current);
            string q = revert ? $"Undo your changes to \"{name}\" and go back to the built-in version?" : $"Delete \"{name}\" from your library?";
            if (MessageBox.Show(this, q, Text.TrimEnd(' ', '*'), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            if (revert) _store.Revert(_current); else _store.Delete(_current);
            _current = null;
            FillTree(revert ? name : null);
            if (!revert) ShowEntry(null);
            Changed();
        }

        void AddTrailer()
        {
            if (_current == null) return;
            var v = _current.Vehicle;
            var last = v.Units[v.Units.Count - 1];
            if (Math.Abs(last.HitchOffset) < 1) last.HitchOffset = v.Units.Count == 1 ? -500 : 1000;
            var t = LibraryStore.NewArticulated().Units[1];
            t.Name = $"Trailer {v.Units.Count}";
            t.BodyWidth = v.Units[0].BodyWidth;
            t.TrackWidth = v.Units[0].TrackWidth;
            v.Units.Add(t);
            _removeTrailer.Enabled = true;
            FillGrid();
            Changed();
        }

        void SetFromRadius()
        {
            if (_current == null) return;
            double current = 0;
            try { current = TurningCircle.Compute(_current.Vehicle).OuterBodyRadius; } catch { }
            using (var f = new RadiusPrompt(current))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                double deg;
                try { deg = LibraryStore.SteeringForOuterRadius(_current.Vehicle, f.RadiusM); }
                finally { Cursor = Cursors.Default; }
                if (double.IsNaN(deg))
                {
                    MessageBox.Show(this, $"No steering angle between 5° and 60° gives a {f.RadiusM:0.00} m wall-to-wall radius for this vehicle. " +
                                          "Check the wheelbase and overhangs.", Text.TrimEnd(' ', '*'), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _steer.Value = Clamp((decimal)deg, _steer.Minimum, _steer.Maximum);
                if (!(_current.Vehicle.Description ?? "").Contains("calibrated"))
                    _description.Text = ($"{_current.Vehicle.Description} Steering lock calibrated to a {f.RadiusM:0.00} m wall-to-wall radius.").Trim();
                SetStatus($"Max steering angle set to {deg:0.0}° (wall-to-wall radius {f.RadiusM:0.00} m).", false);
            }
        }

        bool Save()
        {
            try
            {
                _store.Save();
                _dirty = false;
                Saved = true;
                _save.Enabled = false;
                Text = Text.TrimEnd(' ', '*');
                SetStatus($"Saved to {_store.UserPath}. New swept paths use the changes straight away.", false);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Not saved:\n" + ex.Message, Text.TrimEnd(' ', '*'), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        void Use()
        {
            if (_current == null) return;
            if (_dirty && !Save()) return;
            DialogResult = DialogResult.OK;
            Close();
        }

        void Import()
        {
            using (var d = new OpenFileDialog { Filter = "Vehicle library (*.xml)|*.xml", Title = "Import vehicles" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var added = _store.Import(d.FileName);
                    if (added.Count == 0) { SetStatus("No new vehicles in that file.", false); return; }
                    _search.Text = "";
                    FillTree(added[0].Vehicle.Name);
                    Changed();
                    SetStatus($"Imported {added.Count} vehicle(s). Click Save to keep them.", false);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not import:\n" + ex.Message, Text.TrimEnd(' ', '*'), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void Export(bool allMine)
        {
            var list = allMine ? _store.Entries.Where(e => e.Source == VehicleSource.Mine).Select(e => e.Vehicle).ToList()
                               : _current == null ? new List<Vehicle>() : new List<Vehicle> { _current.Vehicle };
            if (list.Count == 0) { SetStatus(allMine ? "You have no vehicles of your own yet." : "Select a vehicle first.", true); return; }
            string suggested = allMine ? "My vehicles.xml" : string.Concat(list[0].Name.Split(Path.GetInvalidFileNameChars())) + ".xml";
            using (var d = new SaveFileDialog { Filter = "Vehicle library (*.xml)|*.xml", FileName = suggested, Title = "Export vehicles" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { LibraryStore.Export(list, d.FileName); SetStatus($"Exported {list.Count} vehicle(s) to {d.FileName}", false); }
                catch (Exception ex) { MessageBox.Show(this, "Could not export:\n" + ex.Message, Text.TrimEnd(' ', '*'), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        void EditXml()
        {
            if (_dirty && MessageBox.Show(this, "Save your changes first?", Text.TrimEnd(' ', '*'), MessageBoxButtons.YesNo) == DialogResult.Yes && !Save()) return;
            Open(_store.UserPath);
            if (MessageBox.Show(this, "Edit and save Vehicles.xml, then click OK to reload it.", Text.TrimEnd(' ', '*'), MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            string keep = _current?.Vehicle.Name;
            try { _store.Reload(); _dirty = false; Saved = true; _save.Enabled = false; Text = Text.TrimEnd(' ', '*'); }
            catch (Exception ex) { MessageBox.Show(this, "Vehicles.xml could not be read:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            _current = null;
            FillTree(keep);
        }

        static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }

        // ================================================================== small helpers

        static Bitmap Dot(Color c)
        {
            var b = new Bitmap(12, 12);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(c)) g.FillEllipse(br, 2, 2, 8, 8);
            }
            return b;
        }

        static void SetCue(TextBox box, string cue)
        {
            // EM_SETCUEBANNER: grey placeholder text
            box.HandleCreated += (s, e) => { try { SendMessage(box.Handle, 0x1501, (IntPtr)1, cue); } catch { } };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
        }

        class RadiusPrompt : Form
        {
            readonly NumericUpDown _r = new NumericUpDown { Minimum = 2, Maximum = 60, DecimalPlaces = 2, Increment = 0.25m, Width = 90 };
            public double RadiusM => (double)_r.Value;

            public RadiusPrompt(double current)
            {
                Text = "Set steering from turning radius";
                Font = SystemFonts.MessageBoxFont;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = MinimizeBox = false;
                StartPosition = FormStartPosition.CenterParent;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                Padding = new Padding(12);
                ShowIcon = false;
                _r.Value = Clamp((decimal)(current > 0 ? Math.Round(current, 2) : 9), _r.Minimum, _r.Maximum);
                var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                flow.Controls.Add(new Label
                {
                    AutoSize = true, MaximumSize = new Size(380, 0),
                    Text = "Enter the wall-to-wall (outer body) turning radius from the manufacturer's data or the authority's " +
                           "requirement, e.g. 9 m for an NEA refuse truck. The steering lock is worked out to match it, using the " +
                           "AASHTO 180° turn method.",
                });
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                row.Controls.Add(new Label { Text = "Wall-to-wall radius (m):", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
                row.Controls.Add(_r);
                flow.Controls.Add(row);
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                flow.Controls.Add(buttons);
                Controls.Add(flow);
                AcceptButton = ok;
                CancelButton = cancel;
            }
        }
    }
}
