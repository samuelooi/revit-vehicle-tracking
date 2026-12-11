using System.Linq;
using System.Windows.Forms;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>Links a "Library" filter combo to a "Vehicle" combo.</summary>
    public class VehicleChooser
    {
        public const string All = "All libraries";
        readonly ComboBox _lib, _veh;
        VehicleLibrary _library;
        bool _busy;

        public VehicleChooser(ComboBox library, ComboBox vehicle, VehicleLibrary lib)
        {
            _lib = library; _veh = vehicle; _library = lib;
            _lib.SelectedIndexChanged += (s, e) => { if (!_busy) FillVehicles(SelectedVehicle?.Name); };
        }

        public Vehicle SelectedVehicle => _veh.SelectedItem as Vehicle;

        public void SetLibrary(VehicleLibrary lib) { _library = lib; }

        /// <summary>Refills both lists and selects the named vehicle (switching the filter to its library if needed).</summary>
        public void Select(string vehicleName)
        {
            _busy = true;
            string current = _lib.SelectedItem as string;
            _lib.Items.Clear();
            _lib.Items.Add(All);
            foreach (var n in _library.LibraryNames()) _lib.Items.Add(n);
            var target = _library.Vehicles.FirstOrDefault(v => v.Name == vehicleName);
            string want = target != null ? LibOf(target) : current ?? _library.LibraryNames().FirstOrDefault() ?? All;
            if (current == All && target != null) want = All;       // keep "All" if the user chose it
            int i = _lib.Items.IndexOf(want);
            _lib.SelectedIndex = i >= 0 ? i : 0;
            _busy = false;
            FillVehicles(vehicleName);
        }

        static string LibOf(Vehicle v) => string.IsNullOrEmpty(v.Library) ? "Custom" : v.Library;

        void FillVehicles(string select)
        {
            string lib = _lib.SelectedItem as string ?? All;
            var list = _library.Vehicles.Where(v => lib == All || LibOf(v) == lib).ToList();
            _veh.Items.Clear();
            foreach (var v in list) _veh.Items.Add(v);
            int idx = list.FindIndex(v => v.Name == select);
            if (_veh.Items.Count > 0) _veh.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }
}
