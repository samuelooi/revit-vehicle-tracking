using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    public class App : IExternalApplication
    {
        public const string TabName = "Vehicle Tracking";
        public const string GroupPrefix = "VT Swept Path";
        public const string TurningCirclePrefix = "VT Turning Circle";

        public static string AssemblyDir => Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        /// <summary>User-editable vehicle library: %APPDATA%\VehicleTracking\Vehicles.xml</summary>
        public static string LibraryPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VehicleTracking", "Vehicles.xml");

        /// <summary>
        /// Optional office-wide library (e.g. on a network share). Set by the VEHICLETRACKING_LIBRARY environment
        /// variable, or by &lt;SharedLibrary&gt; in VehicleTracking.settings.xml next to the add-in (written by install.ps1 -SharedLibrary).
        /// </summary>
        public static string SharedLibraryPath
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("VEHICLETRACKING_LIBRARY");
                if (!string.IsNullOrWhiteSpace(env)) return Environment.ExpandEnvironmentVariables(env.Trim());
                try
                {
                    string settings = Path.Combine(AssemblyDir, "VehicleTracking.settings.xml");
                    if (!File.Exists(settings)) return null;
                    var x = System.Xml.Linq.XDocument.Load(settings).Root?.Element("SharedLibrary")?.Value;
                    return string.IsNullOrWhiteSpace(x) ? null : Environment.ExpandEnvironmentVariables(x.Trim());
                }
                catch { return null; }
            }
        }

        /// <summary>Result of the last attempt to read the shared library (shown by the Vehicle Library button).</summary>
        public static string SharedLibraryStatus { get; private set; } = "not configured";

        /// <summary>Built-in vehicles + the user's own Vehicles.xml + the office library (office vehicles win on name clashes).</summary>
        public static VehicleLibrary LoadLibrary()
        {
            var lib = VehicleLibrary.LoadOrCreate(LibraryPath);
            string shared = SharedLibraryPath;
            if (shared == null) { SharedLibraryStatus = "not configured"; return lib; }
            try
            {
                if (!File.Exists(shared)) { SharedLibraryStatus = $"not found: {shared}"; return lib; }
                var office = VehicleLibrary.Load(shared);
                foreach (var v in office.Vehicles)
                {
                    if (string.IsNullOrEmpty(v.Library) || v.Library == "Custom") v.Library = "Office";
                    lib.Vehicles.RemoveAll(x => x.Name == v.Name);
                    lib.Vehicles.Add(v);
                }
                SharedLibraryStatus = $"{office.Vehicles.Count} vehicle(s) from {shared}";
            }
            catch (Exception ex) { SharedLibraryStatus = $"could not be read ({ex.Message}): {shared}"; }
            return lib;
        }

        public Result OnStartup(UIControlledApplication app)
        {
            try { app.CreateRibbonTab(TabName); } catch { /* tab already exists */ }
            string asm = Assembly.GetExecutingAssembly().Location;

            var p1 = app.CreateRibbonPanel(TabName, "Swept Path");
            AddButton(p1, "VT_SweptPath", "Swept\nPath", asm, typeof(SweptPathCommand).FullName, "SweptPath",
                "Drive a design vehicle along a chain of model/detail lines and draw its swept path (2D + optional 3D volume).",
                "1. Choose a vehicle, manoeuvre, clearance and drawing options.\n" +
                "2. Pick the path lines in order, starting with the line where the vehicle starts " +
                "(pick it near its starting end). Press Esc to finish.\n" +
                "3. If 'Follow floors' is ticked, select the ramp/landing floors and click Finish.\n" +
                "Forward: the path is the centre of the front axle. Reverse and forward/reverse: the centre of the rear axle; " +
                "the vehicle changes direction wherever the path doubles back on itself.");
            AddButton(p1, "VT_TurnPath", "Turn\nPath", asm, typeof(TurnPathCommand).FullName, "TurnPath",
                "Draw a front-axle path from an entry line, round a tangent arc, to an exit line - then optionally run Swept Path on it.", null);
            AddButton(p1, "VT_Update", "Update", asm, typeof(UpdateSweptPathCommand).FullName, "Update",
                "Re-run a swept path after moving its path lines or floors. Select the swept path (or its 3D volume) first, or pick it.", null);

            var p2 = app.CreateRibbonPanel(TabName, "Analysis");
            AddButton(p2, "VT_TurningCircle", "Turning\nCircle", asm, typeof(TurningCircleCommand).FullName, "TurningCircle",
                "Draw a vehicle's full-lock turning circle (wall to wall, kerb to kerb, inner radii) with a label.", null);
            AddButton(p2, "VT_Clashes", "Check\nClashes", asm, typeof(CheckClashesCommand).FullName, "Clash",
                "Find walls, columns, beams, soffits, MEP and other elements that intrude into the 3D swept volumes " +
                "(selected volumes, or all in the model).", null);

            var p3 = app.CreateRibbonPanel(TabName, "Manage");
            AddButton(p3, "VT_Clear", "Clear\nSwept Paths", asm, typeof(ClearSweptPathsCommand).FullName, "Clear",
                "Delete swept paths, turning circles and their 3D volumes in the active view (or only the selected ones).", null);
            AddButton(p3, "VT_Library", "Vehicle\nLibrary", asm, typeof(VehicleLibraryCommand).FullName, "Library",
                "Browse the design vehicles with a dimensioned plan and turning radii; create, duplicate and edit your own.",
                "Built-in (Singapore, AASHTO, Hong Kong, Austroads) and office vehicles are read-only: duplicate one to make your own version. " +
                "'Set from turning radius' works out the steering lock that gives a required wall-to-wall radius.");
            AddButton(p3, "VT_CheckUpdates", "Check for\nUpdates", asm, typeof(CheckForUpdatesCommand).FullName, "CheckUpdates",
                $"Installed version {Updater.CurrentVersion}. Check GitHub ({Updater.Repo}) for a newer version and install it for your account.",
                "Revit also checks automatically once a day when it starts. To turn that off, add <CheckForUpdates>false</CheckForUpdates> " +
                "to VehicleTracking.settings.xml next to the add-in.");

            UpdatePrompt.StartBackgroundCheck(app);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        static void AddButton(RibbonPanel panel, string name, string text, string asm, string cls, string icon, string tip, string longTip)
        {
            var data = new PushButtonData(name, text, asm, cls) { ToolTip = tip };
            if (!string.IsNullOrEmpty(longTip)) data.LongDescription = longTip;
            data.LargeImage = LoadImage(icon + "32.png");
            data.Image = LoadImage(icon + "16.png");
            panel.AddItem(data);
        }

        static BitmapImage LoadImage(string file)
        {
            try
            {
                string path = Path.Combine(AssemblyDir, "Resources", file);
                if (!File.Exists(path)) return null;
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(path);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                return img;
            }
            catch { return null; }
        }
    }
}
