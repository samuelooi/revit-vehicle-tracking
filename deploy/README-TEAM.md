# Vehicle Tracking for Revit 1.6.1: team install

Swept paths, turning circles, 3D swept volumes and clash checks inside Revit 2021-2027.
Built-in vehicles: Singapore (12), AASHTO 2001 (20), Hong Kong HKTD 1994 (6), Austroads 2013 (3).
New in 1.5: the swept path is a Generic Model element by default (shows in every plan, section and 3D view),
and each vehicle outline is labelled with the vehicle name and library.

## Install (each user, no admin rights)
1. Close Revit.
2. Double-click **Install.cmd** in this folder.
3. Start Revit and click **Always Load** when asked. The **Vehicle Tracking** tab appears.

## Install for the whole PC (IT, admin)
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File install.ps1 -AllUsers [-SharedLibrary "\\server\BIM\VehicleTracking\Vehicles.xml"]
The exit code is 0 on success. Detection rule: C:\ProgramData\Autodesk\Revit\Addins\<year>\VehicleTracking-1.6.1\VehicleTracking.Revit.dll

## Office vehicle library (optional)
Copy Office-Vehicles-template.xml to a share, add vehicles (mm), then run:
    Install.cmd -SharedLibrary "\\server\BIM\VehicleTracking\Vehicles.xml"
Or set the VEHICLETRACKING_LIBRARY environment variable instead. Office vehicles show under "Office".

## Update / remove
- **Update:** in Revit, *Vehicle Tracking > Manage > Check for Updates* (Revit also asks once a day when a new version is out).
  Or run the new version's Install.cmd. Either way Revit can stay open; the new version loads at the next start.
- IT installs (-AllUsers) are not updated from Revit. Add -NoUpdateCheck to hide the prompt.
- **Remove:** Uninstall.cmd (per user), or install.ps1 -Uninstall -AllUsers (IT).

The results are low-speed kinematic checks, not certification. A qualified person should review submissions.
