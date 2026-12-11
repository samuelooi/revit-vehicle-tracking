using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;

namespace VehicleTracking.Core
{
    public enum VehicleSource
    {
        /// <summary>Shipped with the add-in, unchanged. Read-only (duplicate it to change it).</summary>
        BuiltIn,
        /// <summary>From the office library on the network. Read-only here (the BIM manager maintains that file).</summary>
        Office,
        /// <summary>The user's own vehicle (or a built-in they changed), stored in %APPDATA%\VehicleTracking\Vehicles.xml.</summary>
        Mine,
    }

    public class LibraryEntry
    {
        public Vehicle Vehicle;
        public VehicleSource Source;
        public bool Editable => Source == VehicleSource.Mine;
        public string LibraryName => string.IsNullOrEmpty(Vehicle.Library) ? "Custom" : Vehicle.Library;
        public override string ToString() => Vehicle.Name;
    }

    /// <summary>
    /// The vehicle library as the Library window sees it: built-in, office and own vehicles, with the rules for
    /// what can be edited and how the user's file is written.
    /// </summary>
    public class LibraryStore
    {
        public readonly List<LibraryEntry> Entries = new List<LibraryEntry>();
        public string UserPath { get; }
        public string SharedPath { get; }
        public string SharedStatus { get; private set; } = "not configured";
        readonly Dictionary<string, string> _builtInXml;

        public LibraryStore(string userPath, string sharedPath)
        {
            UserPath = userPath;
            SharedPath = sharedPath;
            _builtInXml = VehicleLibrary.CreateDefault().Vehicles.ToDictionary(v => v.Name, Xml);
            Reload();
        }

        public void Reload()
        {
            Entries.Clear();
            var user = VehicleLibrary.LoadOrCreate(UserPath);
            foreach (var v in user.Vehicles)
                Entries.Add(new LibraryEntry
                {
                    Vehicle = v,
                    Source = _builtInXml.TryGetValue(v.Name, out var x) && x == Xml(v) ? VehicleSource.BuiltIn : VehicleSource.Mine,
                });

            if (string.IsNullOrWhiteSpace(SharedPath)) { SharedStatus = "not configured"; return; }
            try
            {
                if (!File.Exists(SharedPath)) { SharedStatus = "not found: " + SharedPath; return; }
                var office = VehicleLibrary.Load(SharedPath);
                foreach (var v in office.Vehicles)
                {
                    if (string.IsNullOrEmpty(v.Library) || v.Library == "Custom") v.Library = "Office";
                    Entries.RemoveAll(e => e.Vehicle.Name == v.Name);   // office wins, as in Revit
                    Entries.Add(new LibraryEntry { Vehicle = v, Source = VehicleSource.Office });
                }
                SharedStatus = $"{office.Vehicles.Count} vehicle(s) from {SharedPath}";
            }
            catch (Exception ex) { SharedStatus = $"could not be read ({ex.Message})"; }
        }

        public List<string> LibraryNames() =>
            new VehicleLibrary { Vehicles = Entries.Select(e => e.Vehicle).ToList() }.LibraryNames();

        public bool IsBuiltInName(string name) => _builtInXml.ContainsKey(name);

        /// <summary>A built-in that the user has changed can go back to the shipped version.</summary>
        public bool CanRevert(LibraryEntry e) => e.Source == VehicleSource.Mine && IsBuiltInName(e.Vehicle.Name);

        public LibraryEntry Revert(LibraryEntry e)
        {
            var original = VehicleLibrary.CreateDefault().Vehicles.First(v => v.Name == e.Vehicle.Name);
            e.Vehicle = original;
            e.Source = VehicleSource.BuiltIn;
            return e;
        }

        public string UniqueName(string wanted, LibraryEntry except = null)
        {
            string name = wanted.Trim();
            if (name.Length == 0) name = "New vehicle";
            if (!Taken(name, except)) return name;
            string stem = name;
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*) \((?:copy|\d+)\)$");
            if (m.Success) stem = m.Groups[1].Value;
            for (int i = 2; ; i++)
            {
                string n = i == 2 ? $"{stem} (copy)" : $"{stem} ({i})";
                if (!Taken(n, except)) return n;
            }
        }

        public bool Taken(string name, LibraryEntry except = null) =>
            Entries.Any(e => e != except && string.Equals(e.Vehicle.Name, name, StringComparison.OrdinalIgnoreCase));

        public LibraryEntry Duplicate(LibraryEntry source)
        {
            var v = Clone(source.Vehicle);
            v.Name = UniqueName(v.Name + " (copy)");
            v.Library = "Custom";
            if (!string.IsNullOrEmpty(source.Vehicle.Library) && source.Vehicle.Library != "Custom")
                v.Description = $"Based on {source.Vehicle.Name} ({source.Vehicle.Library}). " + v.Description;
            var e = new LibraryEntry { Vehicle = v, Source = VehicleSource.Mine };
            Entries.Add(e);
            return e;
        }

        public LibraryEntry AddNew(bool articulated)
        {
            var v = articulated ? NewArticulated() : NewRigid();
            v.Name = UniqueName(v.Name);
            var e = new LibraryEntry { Vehicle = v, Source = VehicleSource.Mine };
            Entries.Add(e);
            return e;
        }

        public bool Delete(LibraryEntry e)
        {
            if (!e.Editable) return false;
            Entries.Remove(e);
            // deleting a changed built-in brings back the shipped one (built-ins always exist)
            if (IsBuiltInName(e.Vehicle.Name))
                Entries.Add(new LibraryEntry { Vehicle = VehicleLibrary.CreateDefault().Vehicles.First(v => v.Name == e.Vehicle.Name), Source = VehicleSource.BuiltIn });
            return true;
        }

        /// <summary>Validation messages for one vehicle (empty = OK).</summary>
        public List<string> Problems(LibraryEntry e)
        {
            var list = new List<string>();
            var v = e.Vehicle;
            if (string.IsNullOrWhiteSpace(v.Name)) list.Add("The vehicle needs a name.");
            else if (Taken(v.Name, e)) list.Add($"Another vehicle is already called \"{v.Name}\".");
            try { v.Validate(); } catch (Exception ex) { list.Add(ex.Message); }
            foreach (var u in v.Units)
            {
                if (u.TrackWidth > u.BodyWidth + 1) list.Add($"{u.Name}: track width is wider than the body.");
                if (u.FrontOverhang < 0 || u.RearOverhang < 0) list.Add($"{u.Name}: overhangs cannot be negative.");
            }
            return list;
        }

        /// <summary>Writes the user's file: every built-in (as shipped) plus the user's own vehicles. Office vehicles are not copied.</summary>
        public void Save()
        {
            var bad = Entries.Where(e => e.Editable).Select(e => new { e, p = Problems(e) }).FirstOrDefault(x => x.p.Count > 0);
            if (bad != null) throw new InvalidDataException($"{bad.e.Vehicle.Name}: {bad.p[0]}");
            var lib = new VehicleLibrary();
            var mine = Entries.Where(e => e.Source == VehicleSource.Mine).Select(e => e.Vehicle).ToList();
            var mineNames = new HashSet<string>(mine.Select(v => v.Name));
            lib.Vehicles.AddRange(VehicleLibrary.CreateDefault().Vehicles.Where(v => !mineNames.Contains(v.Name)));
            lib.Vehicles.AddRange(mine);
            if (File.Exists(UserPath)) File.Copy(UserPath, UserPath + ".bak", true);
            lib.Save(UserPath);
        }

        /// <summary>Adds the vehicles of another library file as the user's own. Returns how many were added.</summary>
        public List<LibraryEntry> Import(string path)
        {
            var lib = VehicleLibrary.Load(path);
            var added = new List<LibraryEntry>();
            foreach (var v in lib.Vehicles)
            {
                if (_builtInXml.TryGetValue(v.Name, out var x) && x == Xml(v)) continue; // already have it
                v.Name = UniqueName(v.Name);
                var e = new LibraryEntry { Vehicle = v, Source = VehicleSource.Mine };
                Entries.Add(e);
                added.Add(e);
            }
            return added;
        }

        public static void Export(IEnumerable<Vehicle> vehicles, string path) =>
            new VehicleLibrary { Vehicles = vehicles.Select(Clone).ToList() }.Save(path);

        // ------------------------------------------------------------------ helpers

        public static Vehicle Clone(Vehicle v)
        {
            var ser = new XmlSerializer(typeof(Vehicle));
            using (var ms = new MemoryStream())
            {
                ser.Serialize(ms, v);
                ms.Position = 0;
                return (Vehicle)ser.Deserialize(ms);
            }
        }

        static string Xml(Vehicle v)
        {
            var ser = new XmlSerializer(typeof(Vehicle));
            var sb = new StringBuilder();
            using (var w = new StringWriter(sb)) ser.Serialize(w, v);
            return sb.ToString();
        }

        public static Vehicle NewRigid() => new Vehicle
        {
            Name = "New rigid vehicle", Category = "Truck", Library = "Custom",
            Description = "Edit the dimensions to match the manufacturer's drawing.",
            MaxSteeringAngleDeg = 38, LockToLockTimeSec = 4,
            Units = { new VehicleUnit { Name = "Truck", Wheelbase = 5000, FrontOverhang = 1300, RearOverhang = 2000, BodyWidth = 2500,
                TrackWidth = 2000, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000, BodyHeight = 3500,
                FrontOverhangClearance = 300, RearOverhangClearance = 400, UnderbodyClearance = 250 } },
        };

        public static Vehicle NewArticulated() => new Vehicle
        {
            Name = "New articulated vehicle", Category = "Articulated", Library = "Custom",
            Description = "Prime mover + semitrailer. Edit the dimensions to match the manufacturer's drawing.",
            MaxSteeringAngleDeg = 35, LockToLockTimeSec = 5,
            Units =
            {
                new VehicleUnit { Name = "Prime mover", Wheelbase = 3800, FrontOverhang = 1400, RearOverhang = 900, BodyWidth = 2500,
                    TrackWidth = 2000, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1050, HitchOffset = -400, BodyHeight = 3500,
                    FrontOverhangClearance = 350, RearOverhangClearance = 500, UnderbodyClearance = 250 },
                new VehicleUnit { Name = "Semitrailer", Wheelbase = 9500, FrontOverhang = 1200, RearOverhang = 2700, BodyWidth = 2500,
                    TrackWidth = 2000, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000, MaxArticulationDeg = 70, BodyHeight = 4100,
                    FrontOverhangClearance = 0, RearOverhangClearance = 400, UnderbodyClearance = 250 },
            },
        };

        /// <summary>
        /// The steering lock that gives the wanted wall-to-wall (outer body) radius in a 180° turn, by bisection.
        /// Returns NaN if the radius cannot be reached between 5° and 60°.
        /// </summary>
        public static double SteeringForOuterRadius(Vehicle v, double radiusM)
        {
            var test = Clone(v);
            double R(double deg) { test.MaxSteeringAngleDeg = deg; return TurningCircle.Compute(test).OuterBodyRadius; }
            double lo = 5, hi = 60;                     // radius falls as the lock rises
            if (radiusM > R(lo) || radiusM < R(hi)) return double.NaN;
            for (int i = 0; i < 30 && hi - lo > 0.01; i++)
            {
                double mid = (lo + hi) / 2;
                if (R(mid) > radiusM) lo = mid; else hi = mid;
            }
            return Math.Round((lo + hi) / 2, 1);
        }
    }
}
