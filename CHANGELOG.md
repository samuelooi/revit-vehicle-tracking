# Changelog

Each `## <version>` section becomes the release notes shown in Revit's update dialog.

## 1.6.2
- **Vehicle outlines are spaced out.** New default *Auto* spacing is 1.5 × the vehicle's length, at least 10 m:
  a car every 10 m, a 12 m bus every 18 m, the HLA 90 every 23.5 m. Untick *Auto* to set your own spacing.
- **Vehicle names are drawn at the start, end and reversing points only**, not on every outline.
- Label lettering is simplified (about 30% fewer lines per label).
- A typical 70 m car path now has about 60% fewer lines.

## 1.6.1
- **SCDF fire appliances** added to the Singapore library, one per Fire Code 2023 building-height band (cl. 4.2.2, Tables 4.2A/B):
  - *SG SCDF Pump Ladder*: buildings up to 10 m habitable height (8.0 m, 24 t)
  - *SG SCDF CPL 34 / AL 56*: over 10 m and up to 50 m (10.8 m, 30 t)
  - *SG SCDF HLA 90 / CPL 60*: over 50 m (15.6 m, 50 t, after the Bronto S90 HLA)
- Each one fits the Fire Code U-turn (Diagram 4.2.2e): tyres stay between R1 and R2 and the body stays within R3.
  Dimensions are indicative because SCDF does not publish appliance dimensions.

## 1.6.0
- **New Vehicle Library window.** Browse and search every vehicle, see a dimensioned plan, and see wall-to-wall,
  kerb-to-kerb and inner turning radii worked out live.
- Create, duplicate, edit and delete your own vehicles in a dimension table (mm) with explanations, plus add or remove trailers.
  Built-in and office vehicles are read-only: duplicate one to make your own version.
- **Set from turning radius:** enter the required wall-to-wall radius (e.g. 9 m NEA refuse truck) and the steering lock is worked out for you.
- Import and export vehicles as XML, e.g. to send them to the BIM manager for the office library.
- The Swept Path dialog's *Library…* button opens the same window and can pick a vehicle from it.
- **Check for Updates** button (Manage panel). Revit also checks once a day at start-up and offers to install a new version
  for your Windows account; no admin rights needed. The update takes effect the next time Revit starts.
- Downloads are verified against the release's SHA-256 checksum before anything is installed.
- install.ps1 keeps all settings when upgrading and gains `-UpdateRepo` and `-NoUpdateCheck`.

## 1.5.0
- The 2D swept path is a Generic Model element by default (visible in all plans, sections and 3D), with its own subcategories.
- Vehicle name and library are written along each vehicle outline.

## 1.4.1
- Per-user installer (no UAC), machine-wide option for IT, shared office vehicle library.

## 1.4.0
- Vehicle library built into the add-in: Singapore (9), AASHTO 2001 (20), Hong Kong HKTD 1994 (6), Austroads 2013 (3).
