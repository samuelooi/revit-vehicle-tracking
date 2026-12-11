# Changelog

Each `## <version>` section becomes the release notes shown in Revit's update dialog.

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
