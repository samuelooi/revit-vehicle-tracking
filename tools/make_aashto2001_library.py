"""AASHTO 2001 design vehicles -> Vehicle Tracking library XML (mm).
Lock angle, length, tractor wheelbase, trailer body length: user's AutoTURN 'AASHTO 2001 (US)' library (screenshot).
Overhangs, widths, heights, kingpin-to-axle, S, T, WB3/WB4: AASHTO 2001 Green Book Exhibit 2-1 (via NCHRP Report 505 Table 19).
Tyres, track, lock-to-lock time, underside clearances: indicative defaults (not in either source)."""
import sys, xml.etree.ElementTree as ET
FT = 304.8
def mm(ft): return round(ft * FT)

# indicative running gear / clearance presets (mm)
CAR   = dict(TrackWidth=1830, FrontTyreWidth=200, RearTyreWidth=200, TyreDiameter=650,  FrontOverhangClearance=180, RearOverhangClearance=220, UnderbodyClearance=140)
BUS   = dict(TrackWidth=1950, FrontTyreWidth=300, RearTyreWidth=600, TyreDiameter=1000, FrontOverhangClearance=250, RearOverhangClearance=300, UnderbodyClearance=250)
SBUS  = dict(TrackWidth=1830, FrontTyreWidth=280, RearTyreWidth=560, TyreDiameter=1000, FrontOverhangClearance=250, RearOverhangClearance=300, UnderbodyClearance=250)
TRUCK = dict(TrackWidth=1830, FrontTyreWidth=300, RearTyreWidth=600, TyreDiameter=1000, FrontOverhangClearance=300, RearOverhangClearance=450, UnderbodyClearance=250)
TRAC  = dict(TrackWidth=1950, FrontTyreWidth=300, RearTyreWidth=600, TyreDiameter=1000, FrontOverhangClearance=350, RearOverhangClearance=600, UnderbodyClearance=300)
SEMI  = dict(TrackWidth=1950, FrontTyreWidth=300, RearTyreWidth=600, TyreDiameter=1000, FrontOverhangClearance=1100, RearOverhangClearance=1000, UnderbodyClearance=400)
DOLLY = dict(TrackWidth=1950, FrontTyreWidth=300, RearTyreWidth=600, TyreDiameter=1000, FrontOverhangClearance=300, RearOverhangClearance=300, UnderbodyClearance=300)
MH    = dict(TrackWidth=1830, FrontTyreWidth=250, RearTyreWidth=500, TyreDiameter=800,  FrontOverhangClearance=200, RearOverhangClearance=250, UnderbodyClearance=200)
LTRL  = dict(TrackWidth=1830, FrontTyreWidth=200, RearTyreWidth=200, TyreDiameter=650,  FrontOverhangClearance=300, RearOverhangClearance=300, UnderbodyClearance=250)

def U(name, wb, fo, ro, w, h, kit, hitch=0.0, artic=70):
    d = dict(Name=name, Wheelbase=mm(wb), FrontOverhang=mm(fo), RearOverhang=mm(ro), BodyWidth=mm(w),
             BodyHeight=mm(h) if h else 0, HitchOffset=mm(hitch), MaxArticulationDeg=artic)
    d.update(kit)
    if w * FT < d["TrackWidth"] + d["RearTyreWidth"]:          # keep tyres inside narrow bodies
        d["TrackWidth"] = round(w * FT - d["RearTyreWidth"])
    return d

V = []  # (symbol, class, lock, lock-to-lock s, units, expected length ft, AutoTURN length ft)
def add(sym, cls, lock, units, at_len, l2l=6.0, desc=""):
    V.append((sym, cls, lock, l2l, units, at_len, desc))

# --- single units: length = FO + WB + RO
add("P", "Passenger Vehicle", 31.6, [U("Car", 11, 3, 5, 7, 4.25, CAR)], 19.0, 4.0)
add("SU", "Commercial Truck", 31.8, [U("Truck", 20, 4, 6, 8, 13.5, TRUCK)], 30.0)
add("BUS-40", "Bus", 39.3, [U("Bus", 25.85, 6, 8.15, 8.5, 12, BUS)], 40.0)          # WB to tandem centre (24 + 3.7/2)
add("BUS-45", "Bus", 44.3, [U("Bus", 28.5, 6, 10.5, 8.5, 12, BUS)], 45.0)           # 26.5 + 4.0/2
add("CITY-BUS", "Bus", 41.4, [U("Bus", 25, 7, 8, 8.5, 10.5, BUS)], 40.0)
add("S-BUS-36", "Bus", 37.6, [U("School bus", 21.3, 2.5, 12, 8, 10.5, SBUS)], 35.8)
add("S-BUS-40", "Bus", 34.4, [U("School bus", 20, 7, 13, 8, 10.5, SBUS)], 40.0)
add("MH", "Recreational", 33.8, [U("Motor home", 20, 4, 6, 8, 12, MH)], 30.0)

# --- articulated bus: S = 6.2 (rear axle to joint), T = 13.2 (joint to rear axle); rear section 21.2 long
add("A-BUS", "Bus", 38.3, [U("Front section", 22, 8.6, 7.2, 8.5, 11, BUS, hitch=6.2),
                            U("Rear section", 13.2, -2.0, 10, 8.5, 11, BUS, artic=55)], 60.0)

# --- car / motor home with trailers (S = hitch behind rear axle, T = hitch to trailer axle)
add("P-T", "Recreational", 21.5, [U("Car", 11, 3, 5, 7, 4.25, CAR, hitch=5),
                                  U("Camper trailer", 19, -2.7, 10.7, 8, 10, LTRL)], 48.7, 4.0)
add("P-B", "Recreational", 31.6, [U("Car", 11, 3, 5, 7, 4.25, CAR, hitch=5),
                                  U("Boat trailer", 15, -3, 8, 8, 0, LTRL)], 42.0, 4.0)
add("MH-B", "Recreational", 25.8, [U("Motor home", 20, 4, 6, 8, 12, MH, hitch=6),
                                   U("Boat trailer", 15, -3, 8, 8, 0, LTRL)], 53.0)

# --- tractor-semitrailers: kingpin over the tractor tandem (hitch 0); trailer FO = body - KCRA - RO
def semi(sym, lock, wb1, kcra, fo, ro, w, body, at_len):
    add(sym, "Transport Truck", lock,
        [U("Tractor", wb1, fo, 2.0, w, 11.5, TRAC, hitch=0),
         U("Semitrailer", kcra, body - kcra - ro, ro, w, 13.5, SEMI)], at_len)
semi("WB-40", 20.3, 12.5, 27.5, 3, 2.5, 8.0, 33.0, 45.5)
semi("WB-50", 17.7, 12.5, 37.5, 3, 2.0, 8.5, 42.5, 55.0)
semi("WB-62", 28.4, 19.5, 42.5, 4, 2.5, 8.5, 48.0, 68.5)
semi("WB-65", 28.4, 19.5, 45.5, 4, 4.5, 8.5, 53.0, 73.5)
semi("WB-67", 28.4, 19.5, 47.5, 4, 2.5, 8.5, 53.0, 73.5)

# --- doubles / triples: trailer -> (S) pintle -> (T) converter dolly axle; fifth wheel over dolly axle
def dolly(t): return U("Converter dolly", t, 0.5, 1.0, 8.0, 0, DOLLY, hitch=0, artic=70)
add("WB-67D", "Transport Truck", 15.6,
    [U("Tractor", 11, 2.33, 2.0, 8.5, 11.5, TRAC, hitch=0),
     U("Trailer 1", 23, 28.5 - 23 - 3, 3, 8.5, 13.5, SEMI, hitch=3), dolly(7),
     U("Trailer 2", 23, 28.5 - 23 - 3, 3, 8.5, 13.5, SEMI)], 72.33)
add("WB-100T", "Transport Truck", 15.6,
    [U("Tractor", 11, 2.33, 2.0, 8.5, 11.5, TRAC, hitch=0),
     U("Trailer 1", 22.5, 28.5 - 22.5 - 3, 3, 8.5, 13.5, SEMI, hitch=3), dolly(7),
     U("Trailer 2", 23, 28.5 - 23 - 3, 3, 8.5, 13.5, SEMI, hitch=3), dolly(7),
     U("Trailer 3", 23, 28.5 - 23 - 3, 3, 8.5, 13.5, SEMI)], 104.83)
add("WB-109D", "Transport Truck", 12.6,
    [U("Tractor", 12.2, 2.33, 2.0, 8.5, 11.5, TRAC, hitch=-2.5),
     U("Trailer 1", 42.5, 48 - 42.5 - 2.5, 2.5, 8.5, 13.5, SEMI, hitch=2.5), dolly(10),
     U("Trailer 2", 44.5, 48 - 44.5 - 2.5, 2.5, 8.5, 13.5, SEMI)], 114.03)

root = ET.Element("VehicleLibrary", {"Units": "mm"})
for sym, cls, lock, l2l, units, at_len, desc in V:
    # overall length check against AutoTURN (front of unit 0 to the furthest rear body edge)
    pos = units[0]["FrontOverhang"]; back = pos + units[0]["Wheelbase"] + units[0]["RearOverhang"]
    for a, b in zip(units, units[1:]):
        pos = pos + a["Wheelbase"] + a["HitchOffset"]
        back = max(back, pos + b["Wheelbase"] + b["RearOverhang"])
    diff = back / FT - at_len
    print(f"{sym:9s} length {back/FT:7.2f} ft  AutoTURN {at_len:7.2f}  diff {diff:+.2f}")
    if abs(diff) > 0.05: sys.exit(f"length mismatch for {sym}")
    v = ET.SubElement(root, "Vehicle", {
        "Name": f"AASHTO 2001 {sym}", "Category": cls,
        "Description": "AASHTO 2001 (US) design vehicle, matched to AutoTURN library (lock angle, length, wheelbase). "
                       "Tyres, lock-to-lock time and underside clearances are indicative.",
        "MaxSteeringAngleDeg": str(lock), "LockToLockTimeSec": str(l2l)})
    for u in units:
        ET.SubElement(v, "Unit", {k: (str(val) if not isinstance(val, float) else f"{val:g}") for k, val in u.items()})

# keep the placeholder fire appliance until SCDF data is supplied
fa = ET.SubElement(root, "Vehicle", {"Name": "Fire Appliance (indicative)", "Category": "Emergency",
    "Description": "Generic 8.7 m fire appliance - replace with your fire authority's vehicle.",
    "MaxSteeringAngleDeg": "40", "LockToLockTimeSec": "4"})
ET.SubElement(fa, "Unit", dict(Name="Appliance", Wheelbase="4600", FrontOverhang="1500", RearOverhang="2600", BodyWidth="2500",
    TrackWidth="1900", FrontTyreWidth="300", RearTyreWidth="600", TyreDiameter="1000", HitchOffset="0", MaxArticulationDeg="70",
    BodyHeight="3300", FrontOverhangClearance="300", RearOverhangClearance="350", UnderbodyClearance="280"))
ET.indent(root)
ET.ElementTree(root).write(sys.argv[1], encoding="utf-8", xml_declaration=True)
print("vehicles:", len(root))
