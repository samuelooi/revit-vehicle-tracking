"""Hong Kong (HKTD 1994) and Austroads 2013 vehicles relevant to Singapore (mm).
Lock angle, overall length, wheelbase, trailer body length: AutoTURN library list (user's screenshots).
Width/height: HK TPDM Vol 2 Table 2.2.2.1 / Austroads 2013 design vehicle sheets.
Austroads front overhang + wheelbase: Austroads 2013 (via TfNSW GRD Part 3 supplement table / Austroads template sheet).
HKTD front/rear overhang split and all tyre/clearance values: assumed (marked in Description)."""
import sys, xml.etree.ElementTree as ET
FT = 304.8
def ft(x): return round(x * FT)
def U(name, wb, fo, ro, w, h, track, ft_, rt, dia, clr, hitch=0, artic=70):
    f, r, u = clr
    return dict(Name=name, Wheelbase=wb, FrontOverhang=fo, RearOverhang=ro, BodyWidth=w, TrackWidth=track, FrontTyreWidth=ft_,
                RearTyreWidth=rt, TyreDiameter=dia, HitchOffset=hitch, MaxArticulationDeg=artic, BodyHeight=h,
                FrontOverhangClearance=f, RearOverhangClearance=r, UnderbodyClearance=u)
CAR, TRK, BUS, SEMI = (150, 200, 130), (300, 450, 250), (250, 300, 250), (1100, 1000, 400)
HK, AU = "Hong Kong HKTD 1994 (HK)", "Austroads 2013 (AU)"
HKN = "HK TPDM design width/height; lock, length and wheelbase match AutoTURN HKTD 1994. Front/rear overhang split assumed."
V = [
 # --- Hong Kong
 (HK, "HKTD Private car", "Car", 26.1, [U("Car", ft(8.99), 850, ft(14.99) - ft(8.99) - 850, 1700, 1500, 1450, 200, 200, 650, CAR)], HKN),
 (HK, "HKTD Goods vehicle", "Truck", 29.8, [U("Truck", ft(14.01), 1200, ft(25.03) - ft(14.01) - 1200, 2500, 4000, 1850, 300, 600, 1000, TRK)], HKN),
 (HK, "HKTD Bus (Fleetline, double deck)", "Bus", 43.5, [U("Bus", ft(19.03), 2100, ft(32.84) - ft(19.03) - 2100, 2500, 4400, 1950, 300, 600, 1000, BUS)], HKN),
 (HK, "HKTD Metro bus (double deck)", "Bus", 43.6, [U("Bus", ft(22.31), 2300, ft(37.57) - ft(22.31) - 2300, 2500, 4400, 1950, 300, 600, 1000, BUS)], HKN),
 (HK, "HKTD Fire appliance", "Emergency", 33.9, [U("Appliance", ft(18.30), 1600, ft(38.71) - ft(18.30) - 1600, 2500, 3600, 1950, 300, 600, 1000, TRK)],
  HKN + " Height assumed."),
 (HK, "HKTD Articulated container vehicle", "Articulated", 18.5,
  [U("Prime mover", ft(11.81), 1400, 900, 2500, 3500, 1950, 300, 600, 1000, (350, 600, 300), hitch=-200),
   U("40ft trailer", 8600, 1000, 2600, 2500, 4600, 1950, 300, 600, 1000, SEMI)],
  "HK TPDM 16 m articulated container vehicle (2.5 x 4.6 m). Lock, tractor wheelbase and 12.2 m trailer match AutoTURN. Kingpin and trailer axle positions assumed."),
 # --- Austroads 2013
 (AU, "Austroads B99 car (5.2 m)", "Car", 33.6, [U("Car", 3050, 950, 1200, 1940, 1800, 1650, 225, 225, 680, CAR)],
  "Austroads 2013 / AS 2890.1 B99 design car: 5.2 x 1.94 m, front overhang 0.95 m, wheelbase 3.05 m. Lock from AutoTURN."),
 (AU, "Austroads service vehicle (8.8 m)", "Truck", 38.7, [U("Truck", 5000, 1500, 2300, 2500, 4300, 1850, 300, 600, 1000, TRK)],
  "Austroads 2013 service vehicle: 8.8 x 2.5 x 4.3 m, front overhang 1.5 m, wheelbase 5.0 m. Lock from AutoTURN."),
 (AU, "Austroads single unit truck/bus (12.5 m)", "Truck", 36.6, [U("Truck", 6850, 2200, 3450, 2500, 4300, 1950, 300, 600, 1000, TRK)],
  "Austroads 2013 single unit truck/bus: 12.5 x 2.5 x 4.3 m, front overhang 2.2 m, wheelbase 6.85 m. 0.5 m longer than Singapore's 12 m rigid limit. Lock from AutoTURN."),
]
root = ET.Element("VehicleLibrary", {"Units": "mm"})
for lib, name, cat, lock, units, desc in V:
    v = ET.SubElement(root, "Vehicle", {"Name": name, "Category": cat, "Library": lib, "Description": desc,
        "MaxSteeringAngleDeg": str(lock), "LockToLockTimeSec": "4" if cat == "Car" else "6"})
    for u in units: ET.SubElement(v, "Unit", {k: str(val) for k, val in u.items()})
    pos = units[0]["FrontOverhang"]; back = pos + units[0]["Wheelbase"] + units[0]["RearOverhang"]
    for a, b in zip(units, units[1:]):
        pos += a["Wheelbase"] + a["HitchOffset"]; back = max(back, pos + b["Wheelbase"] + b["RearOverhang"])
    print(f"{name:42s} overall {back/1000:6.2f} m")
ET.indent(root); ET.ElementTree(root).write(sys.argv[1], encoding="utf-8", xml_declaration=True)
