using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace VehicleTracking.Core
{
    /// <summary>
    /// One rigid body of a design vehicle: the prime mover (first unit) or a towed trailer.
    /// All dimensions are in millimetres.
    /// For the first unit the reference point is the centre of the steered (front) axle.
    /// For a trailer the reference point is the kingpin / hitch.
    /// </summary>
    public class VehicleUnit
    {
        [XmlAttribute] public string Name { get; set; } = "Unit";

        /// <summary>Front axle (or kingpin) to effective rear axle centre (centre of tandem group).</summary>
        [XmlAttribute] public double Wheelbase { get; set; }

        /// <summary>Front axle (or kingpin) to the front of the body.</summary>
        [XmlAttribute] public double FrontOverhang { get; set; }

        /// <summary>Effective rear axle to the back of the body.</summary>
        [XmlAttribute] public double RearOverhang { get; set; }

        [XmlAttribute] public double BodyWidth { get; set; }

        /// <summary>Distance between wheel (or dual-set) centres.</summary>
        [XmlAttribute] public double TrackWidth { get; set; }

        [XmlAttribute] public double FrontTyreWidth { get; set; } = 250;

        /// <summary>Width of a rear tyre, or of a dual-tyre set.</summary>
        [XmlAttribute] public double RearTyreWidth { get; set; } = 250;

        [XmlAttribute] public double TyreDiameter { get; set; } = 800;

        /// <summary>
        /// Position of the hitch for the NEXT unit, measured behind this unit's rear axle.
        /// Negative = ahead of the rear axle (typical fifth wheel). Ignored for the last unit.
        /// </summary>
        [XmlAttribute] public double HitchOffset { get; set; }

        /// <summary>Maximum articulation angle between this unit and the one in front (trailers only).</summary>
        [XmlAttribute] public double MaxArticulationDeg { get; set; } = 70;

        /// <summary>Overall body height above the road. 0 = unknown.</summary>
        [XmlAttribute] public double BodyHeight { get; set; }

        /// <summary>Height of the underside at the front end of the body (approach). 0 = unknown.</summary>
        [XmlAttribute] public double FrontOverhangClearance { get; set; }

        /// <summary>Height of the underside at the back end of the body (departure). 0 = unknown.</summary>
        [XmlAttribute] public double RearOverhangClearance { get; set; }

        /// <summary>Lowest underside height between the axles (breakover). 0 = unknown.</summary>
        [XmlAttribute] public double UnderbodyClearance { get; set; }

        [XmlIgnore] public bool HasClearances => FrontOverhangClearance > 0 && RearOverhangClearance > 0 && UnderbodyClearance > 0;

        public double LengthMm => FrontOverhang + Wheelbase + RearOverhang;
    }

    public class Vehicle
    {
        [XmlAttribute] public string Name { get; set; } = "Vehicle";
        [XmlAttribute] public string Category { get; set; } = "General";

        /// <summary>Which standard / set the vehicle belongs to (e.g. "Singapore (SG)"). Built-in vehicles set it; your own default to "Custom".</summary>
        [XmlAttribute] public string Library { get; set; } = "Custom";
        [XmlAttribute] public string Description { get; set; } = "";

        /// <summary>Maximum steering angle of the front axle centreline (bicycle model), degrees.</summary>
        [XmlAttribute] public double MaxSteeringAngleDeg { get; set; } = 35;

        /// <summary>Time to turn the steering from full lock left to full lock right, seconds.</summary>
        [XmlAttribute] public double LockToLockTimeSec { get; set; } = 4;

        [XmlElement("Unit")] public List<VehicleUnit> Units { get; set; } = new List<VehicleUnit>();

        [XmlIgnore] public bool IsArticulated => Units.Count > 1;

        [XmlIgnore] public VehicleUnit PrimeMover => Units[0];

        /// <summary>Tallest unit, mm (0 if unknown).</summary>
        [XmlIgnore] public double MaxBodyHeightMm => Units.Count == 0 ? 0 : Units.Max(u => u.BodyHeight);

        [XmlIgnore] public bool HasClearances => Units.Count > 0 && Units.All(u => u.HasClearances);

        /// <summary>Overall length in mm (front of the first unit to the back of the last).</summary>
        [XmlIgnore]
        public double OverallLengthMm
        {
            get
            {
                if (Units.Count == 0) return 0;
                // positions measured backwards from the front of the first body
                double refPos = Units[0].FrontOverhang; // front axle
                double maxBack = refPos + Units[0].Wheelbase + Units[0].RearOverhang;
                for (int i = 1; i < Units.Count; i++)
                {
                    var prev = Units[i - 1];
                    double hitch = refPos + prev.Wheelbase + prev.HitchOffset;
                    refPos = hitch;
                    maxBack = Math.Max(maxBack, refPos + Units[i].Wheelbase + Units[i].RearOverhang);
                }
                return maxBack;
            }
        }

        /// <summary>Kerb-to-kerb style minimum radius of the front axle centre (bicycle model), metres.</summary>
        [XmlIgnore]
        public double MinCentrelineRadiusM =>
            Units.Count == 0 ? 0 : Units[0].Wheelbase / 1000.0 / Math.Sin(MaxSteeringAngleDeg * Math.PI / 180.0);

        public string Summary()
        {
            var u = PrimeMover;
            string s = $"Length {OverallLengthMm / 1000:0.00} m, width {Units.Max(x => x.BodyWidth) / 1000:0.00} m, " +
                       $"wheelbase {u.Wheelbase / 1000:0.00} m, max steer {MaxSteeringAngleDeg:0.0}°, " +
                       $"min centreline radius {MinCentrelineRadiusM:0.00} m";
            if (MaxBodyHeightMm > 0) s += $", height {MaxBodyHeightMm / 1000:0.00} m";
            if (IsArticulated) s += $", {Units.Count - 1} trailer(s)";
            return s;
        }

        public override string ToString() => Name;

        public void Validate()
        {
            if (Units.Count == 0) throw new InvalidDataException($"Vehicle '{Name}' has no units.");
            foreach (var u in Units)
            {
                if (u.Wheelbase <= 0) throw new InvalidDataException($"Vehicle '{Name}' unit '{u.Name}': wheelbase must be > 0.");
                if (u.BodyWidth <= 0) throw new InvalidDataException($"Vehicle '{Name}' unit '{u.Name}': body width must be > 0.");
            }
            if (MaxSteeringAngleDeg <= 0 || MaxSteeringAngleDeg >= 89)
                throw new InvalidDataException($"Vehicle '{Name}': max steering angle must be between 0 and 89°.");
        }
    }

    [XmlRoot("VehicleLibrary")]
    public class VehicleLibrary
    {
        [XmlAttribute] public string Units { get; set; } = "mm";
        [XmlElement("Vehicle")] public List<Vehicle> Vehicles { get; set; } = new List<Vehicle>();

        public static VehicleLibrary Load(string path)
        {
            var ser = new XmlSerializer(typeof(VehicleLibrary));
            using (var fs = File.OpenRead(path))
            {
                var lib = (VehicleLibrary)ser.Deserialize(fs);
                foreach (var v in lib.Vehicles) v.Validate();
                return lib;
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var ser = new XmlSerializer(typeof(VehicleLibrary));
            using (var fs = File.Create(path)) ser.Serialize(fs, this);
        }

        /// <summary>Loads the library at path, creating it with the default vehicles if it does not exist.</summary>
        public static VehicleLibrary LoadOrCreate(string path)
        {
            if (!File.Exists(path))
            {
                var lib = CreateDefault();
                lib.Save(path);
                return lib;
            }
            var loaded = Load(path);
            loaded.FillMissingFromDefaults();
            loaded.AddMissingBuiltIns();
            return loaded;
        }

        /// <summary>Built-in standard vehicles are always available: add any the user's file does not have (matched by name).</summary>
        public void AddMissingBuiltIns()
        {
            var have = new HashSet<string>(Vehicles.Select(v => v.Name));
            foreach (var v in CreateDefault().Vehicles)
                if (!have.Contains(v.Name)) Vehicles.Add(v);
        }

        /// <summary>The distinct library names, built-in standards first, then Custom.</summary>
        public List<string> LibraryNames() =>
            Vehicles.Select(v => string.IsNullOrEmpty(v.Library) ? "Custom" : v.Library).Distinct()
                .OrderBy(n => n == "Custom" ? 3 : n.StartsWith("Singapore") ? 0 : n == "Office" ? 1 : 2).ThenBy(n => n).ToList();

        /// <summary>Libraries saved by older versions lack heights/clearances: take them from the matching default vehicle.</summary>
        public void FillMissingFromDefaults()
        {
            var defaults = CreateDefault().Vehicles.ToDictionary(v => v.Name);
            foreach (var v in Vehicles)
            {
                if (!defaults.TryGetValue(v.Name, out var d) || d.Units.Count != v.Units.Count) continue;
                if (string.IsNullOrEmpty(v.Library) || v.Library == "Custom") v.Library = d.Library;
                for (int i = 0; i < v.Units.Count; i++)
                {
                    var u = v.Units[i]; var du = d.Units[i];
                    if (u.BodyHeight <= 0) u.BodyHeight = du.BodyHeight;
                    if (u.FrontOverhangClearance <= 0) u.FrontOverhangClearance = du.FrontOverhangClearance;
                    if (u.RearOverhangClearance <= 0) u.RearOverhangClearance = du.RearOverhangClearance;
                    if (u.UnderbodyClearance <= 0) u.UnderbodyClearance = du.UnderbodyClearance;
                }
            }
        }

        /// <summary>
        /// Indicative design vehicles loosely based on AASHTO "Green Book" design vehicles.
        /// Verify against the design standard that applies to your project (e.g. LTA, SCDF, AASHTO, DB32)
        /// before relying on results.
        /// </summary>
        public static VehicleLibrary CreateDefault()
        {
            // 1. an optional DefaultVehicles.override.xml next to the add-in (for office-wide standards)
            try
            {
                string dir = Path.GetDirectoryName(typeof(VehicleLibrary).Assembly.Location);
                string over = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "DefaultVehicles.override.xml");
                if (over != null && File.Exists(over)) return Load(over);
            }
            catch { /* fall through */ }
            // 2. the Singapore + AASHTO 2001 sets compiled into the add-in
            try
            {
                using (var s = typeof(VehicleLibrary).Assembly.GetManifestResourceStream("VehicleTracking.Core.BuiltInVehicles.xml"))
                {
                    if (s != null)
                    {
                        var lib = (VehicleLibrary)new XmlSerializer(typeof(VehicleLibrary)).Deserialize(s);
                        foreach (var v in lib.Vehicles) v.Validate();
                        if (lib.Vehicles.Count > 0) return lib;
                    }
                }
            }
            catch { /* fall through */ }
            // 3. last resort: the original indicative set
            return BuiltIn();
        }

        static VehicleLibrary BuiltIn()
        {
            var lib = new VehicleLibrary();

            lib.Vehicles.Add(new Vehicle
            {
                Name = "P - Passenger Car", Category = "Car",
                Description = "Indicative passenger car (after AASHTO P). 5.8 m long.",
                MaxSteeringAngleDeg = 31.6, LockToLockTimeSec = 3,
                Units = { new VehicleUnit { Name = "Car", BodyHeight = 1500, FrontOverhangClearance = 180, RearOverhangClearance = 220, UnderbodyClearance = 140, Wheelbase = 3350, FrontOverhang = 910, RearOverhang = 1520,
                    BodyWidth = 2130, TrackWidth = 1830, FrontTyreWidth = 200, RearTyreWidth = 200, TyreDiameter = 650 } }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "SU-9 Single Unit Truck", Category = "Truck",
                Description = "Indicative 9.1 m rigid truck (after AASHTO SU-30).",
                MaxSteeringAngleDeg = 31.7, LockToLockTimeSec = 4,
                Units = { new VehicleUnit { Name = "Truck", BodyHeight = 3500, FrontOverhangClearance = 300, RearOverhangClearance = 450, UnderbodyClearance = 250, Wheelbase = 6100, FrontOverhang = 1220, RearOverhang = 1830,
                    BodyWidth = 2440, TrackWidth = 1830, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000 } }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "SU-12 Single Unit Truck", Category = "Truck",
                Description = "Indicative 12.0 m rigid truck (after AASHTO SU-40).",
                MaxSteeringAngleDeg = 31.9, LockToLockTimeSec = 4,
                Units = { new VehicleUnit { Name = "Truck", BodyHeight = 3700, FrontOverhangClearance = 300, RearOverhangClearance = 450, UnderbodyClearance = 250, Wheelbase = 7620, FrontOverhang = 1220, RearOverhang = 3200,
                    BodyWidth = 2440, TrackWidth = 1830, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000 } }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "BUS-12 Rigid Bus", Category = "Bus",
                Description = "Indicative 12.2 m single-deck bus.",
                MaxSteeringAngleDeg = 38.6, LockToLockTimeSec = 4,
                Units = { new VehicleUnit { Name = "Bus", BodyHeight = 3200, FrontOverhangClearance = 250, RearOverhangClearance = 300, UnderbodyClearance = 250, Wheelbase = 7620, FrontOverhang = 2130, RearOverhang = 2440,
                    BodyWidth = 2590, TrackWidth = 1900, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000 } }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "Fire Appliance (indicative)", Category = "Emergency",
                Description = "Generic 8.7 m fire appliance - replace with your fire authority's vehicle.",
                MaxSteeringAngleDeg = 40, LockToLockTimeSec = 4,
                Units = { new VehicleUnit { Name = "Appliance", BodyHeight = 3300, FrontOverhangClearance = 300, RearOverhangClearance = 350, UnderbodyClearance = 280, Wheelbase = 4600, FrontOverhang = 1500, RearOverhang = 2600,
                    BodyWidth = 2500, TrackWidth = 1900, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000 } }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "WB-12 Semitrailer", Category = "Articulated",
                Description = "Indicative 13.9 m tractor-semitrailer (after AASHTO WB-40).",
                MaxSteeringAngleDeg = 28, LockToLockTimeSec = 6,
                Units =
                {
                    new VehicleUnit { Name = "Tractor", BodyHeight = 3300, FrontOverhangClearance = 350, RearOverhangClearance = 600, UnderbodyClearance = 300, Wheelbase = 3810, FrontOverhang = 1220, RearOverhang = 600,
                        BodyWidth = 2440, TrackWidth = 1900, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000,
                        HitchOffset = -300 },
                    new VehicleUnit { Name = "Trailer", BodyHeight = 4100, FrontOverhangClearance = 1100, RearOverhangClearance = 1000, UnderbodyClearance = 400, Wheelbase = 7770, FrontOverhang = 900, RearOverhang = 1370,
                        BodyWidth = 2440, TrackWidth = 1830, RearTyreWidth = 600, TyreDiameter = 1000, MaxArticulationDeg = 70 }
                }
            });

            lib.Vehicles.Add(new Vehicle
            {
                Name = "WB-19 Interstate Semitrailer", Category = "Articulated",
                Description = "Indicative 21 m tractor-semitrailer (after AASHTO WB-62).",
                MaxSteeringAngleDeg = 28, LockToLockTimeSec = 6,
                Units =
                {
                    new VehicleUnit { Name = "Tractor", BodyHeight = 3500, FrontOverhangClearance = 350, RearOverhangClearance = 600, UnderbodyClearance = 300, Wheelbase = 5940, FrontOverhang = 1220, RearOverhang = 900,
                        BodyWidth = 2590, TrackWidth = 1950, FrontTyreWidth = 300, RearTyreWidth = 600, TyreDiameter = 1000,
                        HitchOffset = -1100 },
                    new VehicleUnit { Name = "Trailer", BodyHeight = 4100, FrontOverhangClearance = 1100, RearOverhangClearance = 1000, UnderbodyClearance = 400, Wheelbase = 12500, FrontOverhang = 910, RearOverhang = 2740,
                        BodyWidth = 2590, TrackWidth = 1950, RearTyreWidth = 600, TyreDiameter = 1000, MaxArticulationDeg = 70 }
                }
            });

            return lib;
        }
    }
}
