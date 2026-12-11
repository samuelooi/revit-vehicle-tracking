# Vehicle Tracking for Revit

Swept-path analysis inside Revit, modelled on the workflow of Autodesk Vehicle Tracking for AutoCAD:
choose a design vehicle, drive it along a path, and get the body envelope, tyre tracks, vehicle outlines
and steering checks drawn straight into your plan view.

## Install

1. Close Revit.
2. Right-click `install.ps1` → **Run with PowerShell**, or from a terminal:
   `powershell -ExecutionPolicy Bypass -File install.ps1` (all installed versions) or `... install.ps1 2025` (one version).
3. Start Revit. A **Vehicle Tracking** tab appears with three buttons.

| Revit | Build used |
|---|---|
| 2021 – 2024 | `bin\net48` |
| 2025 – 2026 | `bin\net8.0-windows` |

The first time Revit loads it, it will ask whether to trust the unsigned add-in. Choose **Always Load**.
To remove it, run `install.ps1 -Uninstall`.

## Use

1. Open a **plan view** (floor/site/area plan) or a **drafting view**.
2. Draw the path with **model or detail lines** (lines, arcs, splines). For a forward drive this is the
   path of the **centre of the front axle**, which is the same convention as Vehicle Tracking's drive
   mode.
3. Click **Swept Path**, then choose the vehicle, speed, outline spacing and what to draw.
4. Pick the path lines **in driving order**. Pick the first one near the end where the vehicle starts
   (with several lines, the start is detected automatically). Press **Esc** to finish.
5. The result is drawn as one **detail group** named `VT Swept Path - <vehicle> - <timestamp>`, and a
   report lists the maximum steering angle, steering rate, articulation, swept area and any problems.

**Clear Swept Paths** deletes the selected swept-path groups, or all of them in the view if none are
selected.
**Vehicle Library** lists the vehicles and opens `%APPDATA%\VehicleTracking\Vehicles.xml` for editing.

### What gets drawn

| Line style (Object Styles → Lines) | Content |
|---|---|
| `VT - Swept Envelope` | Outer boundary of everything the vehicle body passes over (the union of all body positions), plus an optional 45° hatch (filled region type `VT - Swept Envelope`) |
| `VT - Wheel Tracks` | Paths of the outside edge of every tyre. The innermost one shows the off-tracking |
| `VT - Vehicle Outline` | Body, wheels (front wheels turned to the steering angle), axles and a direction arrow, at the chosen spacing plus the start and end |
| `VT - Violation` | Red overlay on the path and a circle where a check fails |

You can change colours and weights in Object Styles, and they stick for later runs.

### 3D swept volume (Generic Model)

Tick **Create 3D swept volume** in the dialog (plan views only) to add a Generic Model DirectShape: the
swept envelope extruded upwards. The default height is **4.0 m**. Use it for headroom and soffit clash
checks in Revit or Navisworks. It is shaded with the semi-transparent material `VT - Swept Volume`, and
its Comments parameter names the swept path it belongs to.

- **Flat:** a clean extrusion from the level of the path lines.
- **Follow floors / ramps:** after picking the path, select the floors the vehicle drives on (ramp and
  landings) and click Finish. The underside follows the highest selected floor top. It is sampled on a
  0.5 m grid, so slopes and grade breaks are followed. The top is a constant height above the floor.
  Where the vehicle overhangs past the floor edge, the volume uses the height of the nearest floor point
  (the report says how many points this affected). The result is a closed solid, or a mesh if Revit
  can't make a solid from it.

**Clear Swept Paths** deletes the matching 3D volume together with its 2D group.
Limitation: where floors overlap in plan, such as a helical ramp, the highest floor wins. For those,
select only the floors for one turn at a time.

### Checks

- **Steering lock:** the front-axle steering angle exceeds the vehicle's maximum.
- **Steering rate:** the steering would have to turn faster than lock-to-lock time allows at the design
  speed. A straight line joined directly to a tight arc will trigger this. Lower the speed, add a
  transition, or untick the check.
- **Jack-knife:** the trailer articulation angle exceeds the unit's limit.

### Reverse manoeuvres

Choose **Reverse**. The path is then the centre of the **rear axle** and the vehicle drives backwards
along it, nose swinging out. This only works for rigid (single-unit) vehicles.

## New in 1.2

| Ribbon button | What it does |
|---|---|
| **Swept Path**: *Manoeuvre* | Forward (path = front axle) · Reverse (path = rear axle) · **Forward then reverse** / **Reverse then forward**: draw one continuous path for the rear axle. Wherever the path doubles back on itself (a turn sharper than 120°), the vehicle stops and changes direction. The vehicle outline is drawn at each reversing point, and a small circle marks the rear axle there. Reversing works for rigid vehicles only. |
| **Swept Path**: *Clearance (mm)* | Adds a buffer around the swept envelope. It is drawn as `VT - Clearance` lines and applied to the 3D volume. |
| **Swept Path**: *Use the vehicle's height* | Sets the 3D volume's height to the vehicle height from the library plus the clearance, instead of the fixed height. |
| **Swept Path**: ramp check | When *Follow floors* is on, reports the maximum gradient along the path. It also checks the front overhang, rear overhang and the underside between the axles against the floors you picked (the approach, departure and breakover checks), and marks any grounding points in red. |
| **Turn Path** | Pick an entry line and an exit line. It draws the front-axle path: straight, then a tangent arc at the radius you set (defaulting to the vehicle's minimum radius), then straight. It can then run Swept Path on that path straight away. |
| **Update** | Select a swept path or its 3D volume and click Update. It re-runs with the stored path lines, floors and settings, so move the kerb lines first. The settings dialog opens pre-filled, so you can also change the vehicle. |
| **Turning Circle** | Pick a point to draw a vehicle's full-lock turning circle: wall to wall, kerb to kerb, inner body and inner rear tyre radii, plus a text label with the dimensions. |
| **Check Clashes** | Finds walls, columns, beams, floors and soffits, ceilings, doors, MEP elements and other model elements that intrude into the 3D swept volumes. It ignores the floors the vehicle drives on, then selects the clashing elements and offers to isolate them. Linked models are not checked. |
| 3D volume Comments | `<swept path> | <vehicle> | PASS or n issue(s) | height | clearance`. You can schedule or filter on this. |

## Vehicle library

`%APPDATA%\VehicleTracking\Vehicles.xml` is created on first use. All dimensions are in **mm**. A unit is
the prime mover or a trailer:

```xml
<Vehicle Name="SU-9 Single Unit Truck" Category="Truck" MaxSteeringAngleDeg="31.7" LockToLockTimeSec="4">
  <Unit Name="Truck" Wheelbase="6100" FrontOverhang="1220" RearOverhang="1830" BodyWidth="2440"
        TrackWidth="1830" FrontTyreWidth="300" RearTyreWidth="600" TyreDiameter="1000" />
</Vehicle>
```

- **Prime mover:** `Wheelbase` runs from the front axle to the effective rear axle (the centre of a
  tandem group). `FrontOverhang` is measured from the front axle.
- **Trailer:** `Wheelbase` runs from the kingpin to the effective trailer axle. `FrontOverhang` is
  measured from the kingpin.
- `HitchOffset` (on the unit in front) puts the hitch behind its rear axle. Use a negative value for a
  fifth wheel ahead of the axle.
- `BodyHeight`, `FrontOverhangClearance`, `RearOverhangClearance`, `UnderbodyClearance` (mm, per unit) are used
  by the vehicle-height option and the ramp check. The underside heights are measured at the front end of the body,
  the back end of the body, and the lowest point between the axles. A value of 0 means unknown, and that check is
  skipped.
- `MaxSteeringAngleDeg` is the bicycle-model angle of the front-axle centreline. If you only know the
  minimum centreline turning radius *R*, use `asin(wheelbase / R)`.

> **The bundled vehicles are indicative only**: approximations loosely based on AASHTO design vehicles.
> Before you rely on the results, replace or check them against the standard that applies to your
> project (for example LTA / SCDF requirements in Singapore, AASHTO, or DB32).

## How it works

`VehicleTracking.Core` is a Revit-independent kinematic engine:

- **Forward:** the front-axle centre follows the path exactly. Each following axle (rear axle, kingpin,
  trailer axle) is dragged along a **tractrix** with no lateral tyre slip. This is the low-speed model
  that swept-path tools like Vehicle Tracking and AutoTURN use. The path is resampled at 50 mm and
  integrated at 5 mm.
- **Reverse:** the rear-axle heading follows the path tangent exactly.
- **Envelope:** the convex hulls of consecutive body poses (every 0.2 m) are unioned with Clipper2. This
  gives the true outer boundary and any unswept islands, not just corner traces.

The engine is checked against the analytical steady-state turn. On a 12 m radius circle the rear axle
radius is within 1 mm of √(R² − L²) and the steering angle within 0.1° of asin(L/R). Run the tests with:

```
dotnet run --project tests/VehicleTracking.Tests -- out
```

This also writes SVG previews of example manoeuvres to `out/`.

## Build from source

You need the .NET 8 SDK. Revit does **not** need to be installed: the API reference assemblies come from
the `Nice3point.Revit.Api` NuGet packages.

```
dotnet build src/VehicleTracking.Revit -c Release
```

## Not included (compared with Vehicle Tracking for AutoCAD)

Interactive "drive with the mouse" mode, automatic arc/kerb-return path generation, animation,
multi-axle tandem scrub and steered trailer axles, aircraft, and parking layout tools. The engine is
structured so any of these can be added.

## 1.5.0
- **2D output as a Generic Model** (default). The swept path, wheel tracks, outlines, clearance line, violations and labels are one DirectShape
  (Generic Models, ApplicationId `VehicleTracking.Path`). It shows in every plan, section and 3D view. The linework sits 10 mm above the level,
  or is draped on the picked floors when *Follow floors* is on. Each kind of line has its own Generic Models subcategory
  (VT - Swept Envelope / Wheel Tracks / Vehicle Outline / Violation / Clearance / Vehicle Label), so Visibility/Graphics and filters control it.
  The old output is still available: *2D output: Detail lines + hatch*. The hatch is only available with that output.
- **Vehicle labels.** The vehicle name and library are written along the longest body unit of every outline, like AutoTURN, and never upside down.
  In model output the letters are line outlines (Arial via GDI+). In detail output they are rotated text notes.
- Update, Clear Swept Paths and Check Clashes recognise both outputs. Turning Circle follows the last 2D output choice.

## Updates and releases (1.6.0+)

The add-in updates itself from **GitHub Releases** of `samuelooi/revit-vehicle-tracking`. The repository must be **public**,
so the add-in can download without a login.

**For users**
- *Vehicle Tracking > Manage > Check for Updates* checks now. Revit also checks once a day at start-up, in the background.
- *Install now* downloads the team package, verifies its SHA-256 and runs `install.ps1` for the current Windows account (no admin rights).
  It installs into a new versioned folder, so Revit can stay open; the new version loads at the next Revit start.
- Machine-wide (ProgramData) installs are not updated from Revit; the dialog tells the user to ask IT.
- Settings in `VehicleTracking.settings.xml` (next to the add-in):
  `<UpdateRepo>owner/name</UpdateRepo>` points at another repository (a fork or test repo);
  `<CheckForUpdates>false</CheckForUpdates>` turns off the start-up check. The env var `VEHICLETRACKING_UPDATE_REPO` overrides the repository.
  The installer can set them: `install.ps1 -UpdateRepo owner/name`, `install.ps1 -NoUpdateCheck`.

**For the maintainer: publishing an update**
1. Make the changes and add a `## <version>` section at the top of `CHANGELOG.md`. It becomes the "What's new" text in Revit.
2. Commit and push to `main`.
3. Start the release, either way:
   - **On the GitHub website:** *Actions* tab > *Release* > *Run workflow*, type the version (e.g. `1.6.1`), *Run*.
   - **With git:** `git tag v1.6.1` then `git push origin v1.6.1`.
4. The *Release* workflow builds both targets, runs the tests, packages `VehicleTracking-<version>-team.zip` (+ `.sha256`)
   and publishes the GitHub Release. Users get the prompt within a day, or straight away with *Check for Updates*.

The version number comes from the tag (`-p:Version`). A tag with a suffix (`v1.7.0-beta`) becomes a GitHub pre-release,
which the add-in ignores, so you can test a release on your own PC first.
To build a package locally: `tools/package.sh 1.6.1` (writes `dist/`).

## Vehicle Library window (1.6.0+)
*Vehicle Tracking > Manage > Vehicle Library* (or *Library…* in the Swept Path dialog).
- Left: all vehicles grouped by library, with search (Ctrl+F). Grey dot = built-in, blue = office, green = yours.
- Right: dimensioned plan, key figures (length, width, height, steering lock, wall-to-wall / kerb-to-kerb / inner / centreline radii,
  computed with the AASHTO 180° method) and the editor (General tab, Dimensions table: one column per unit).
- New (rigid / articulated templates), Duplicate (Ctrl+D), Delete, or *Revert to built-in* for a built-in you changed by hand.
  Save (Ctrl+S) writes `%APPDATA%\VehicleTracking\Vehicles.xml` (a `.bak` is kept). Office vehicles are never copied into it.
- *Set from turning radius…* finds the steering lock for a required wall-to-wall radius by bisection.
- *More*: import or export XML, open the folder, edit the XML directly.
Logic lives in `VehicleTracking.Core/LibraryStore.cs` (tested headless); drawing in `VehiclePlanRenderer.cs`; the window in `VehicleLibraryForm.cs`.
