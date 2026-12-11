"""Singapore design vehicle set (mm). Envelope limits from Singapore law / codes; running gear representative.
Writes the SG vehicles to argv[1]."""
import sys, xml.etree.ElementTree as ET
def unit(name, wb, fo, ro, w, h, track, ftyre, rtyre, dia, clr, hitch=0, artic=70):
    f, r, u = clr
    return dict(Name=name, Wheelbase=wb, FrontOverhang=fo, RearOverhang=ro, BodyWidth=w, TrackWidth=track,
                FrontTyreWidth=ftyre, RearTyreWidth=rtyre, TyreDiameter=dia, HitchOffset=hitch,
                MaxArticulationDeg=artic, BodyHeight=h, FrontOverhangClearance=f, RearOverhangClearance=r, UnderbodyClearance=u)
CARC, TRKC, BUSC, SEMC = (150, 200, 130), (300, 450, 250), (250, 300, 250), (1100, 1000, 400)
V = [
 ("SG Car (LTA 4.8 m lot)", "Car", 35.0, 4,
  "Largest car for LTA's 4.8 x 2.4 m car lot (COP Vehicle Parking 2019, 2.1.1). Large-saloon running gear, representative.",
  [unit("Car", 2850, 950, 1000, 1850, 1500, 1600, 225, 225, 680, CARC)]),
 ("SG Rigid goods vehicle 7.5 m", "Truck", 40.0, 4,
  "LTA heavy vehicle category 'rigid < 7.5 m' (COP Vehicle Parking 2019, 2.2.1). Light-truck running gear, representative.",
  [unit("Truck", 4175, 1100, 2225, 2300, 3200, 1700, 235, 470, 830, TRKC)]),
 ("SG Rigid goods vehicle 12 m", "Truck", 40.0, 5,
  "LTA category 'rigid > 7.5 m' at the legal maximum: 12 m long (RTA C&U Rules r.6(1)), 4.0 m high (r.56). 3-axle, wheelbase to tandem centre.",
  [unit("Truck", 6400, 1450, 4150, 2500, 4000, 1850, 300, 600, 1000, TRKC)]),
 ("SG Prime mover + 40ft container", "Articulated", 35.0, 6,
  "LTA category 'articulated' with a 40 ft ISO container (12.19 x 2.44 m, ISO 668) on a skeletal trailer. 6x4 prime mover. Height capped at 4.0 m (r.56).",
  [unit("Prime mover", 3875, 1450, 1000, 2500, 3500, 1950, 300, 600, 1000, (350, 600, 300), hitch=-500),
   unit("40ft trailer", 8700, 900, 2600, 2500, 4000, 1950, 300, 600, 1000, SEMC)]),
 ("SG Prime mover + 45ft container", "Articulated", 35.0, 6,
  "As the 40 ft combination with a 45 ft container (13.72 m). Overall length below the 18 m legal maximum for articulated vehicles (r.6(2)).",
  [unit("Prime mover", 3875, 1450, 1000, 2500, 3500, 1950, 300, 600, 1000, (350, 600, 300), hitch=-500),
   unit("45ft trailer", 10200, 900, 2620, 2500, 4000, 1950, 300, 600, 1000, SEMC)]),
 ("SG 12 m single-deck bus", "Bus", 50.0, 4,
  "LTA's '12 m standard bus' (LTA ADC Section 4). Low-floor city bus geometry, representative.",
  [unit("Bus", 5845, 2805, 3350, 2550, 3200, 2000, 300, 600, 1000, BUSC)]),
 ("SG 12 m double-deck bus", "Bus", 50.0, 4,
  "Double-deck city bus. Height 4.4 m, inside the 4.0-4.5 m band the Registrar may permit for double-deckers (RTA C&U Rules r.56(2)).",
  [unit("Bus", 6100, 2600, 3200, 2550, 4400, 2000, 300, 600, 1000, BUSC)]),
 ("SG 18 m articulated bus", "Bus", 50.0, 4,
  "LTA's '18 m articulated bus' (LTA ADC Section 4: 3.5 x 18.2 m lot; must not reverse in interchanges). Pusher layout, representative.",
  [unit("Front section", 5845, 2805, 1900, 2550, 3200, 2000, 300, 600, 1000, BUSC, hitch=1600),
   unit("Rear section", 5000, -400, 2690, 2550, 3200, 2000, 300, 600, 1000, BUSC, artic=52)]),
 ("SG Refuse collection vehicle", "Refuse", 40.0, 4,
  "Rear-end loader. Steering lock is set so the outer body turns on NEA's 9 m minimum turning radius (COPEH 1.6). Needs 4 m clear height (COPEH).",
  [unit("RCV", 4800, 1300, 2400, 2500, 3600, 1850, 300, 600, 1000, TRKC)]),
]
root = ET.Element("VehicleLibrary", {"Units": "mm"})
for name, cat, lock, l2l, desc, units in V:
    v = ET.SubElement(root, "Vehicle", {"Name": name, "Category": cat, "Description": desc,
        "MaxSteeringAngleDeg": str(lock), "LockToLockTimeSec": str(l2l)})
    for u in units: ET.SubElement(v, "Unit", {k: f"{val:g}" if isinstance(val, float) else str(val) for k, val in u.items()})
ET.indent(root); ET.ElementTree(root).write(sys.argv[1], encoding="utf-8", xml_declaration=True)
for name, *_ , units in V:
    pos = units[0]["FrontOverhang"]; back = pos + units[0]["Wheelbase"] + units[0]["RearOverhang"]
    for a, b in zip(units, units[1:]):
        pos += a["Wheelbase"] + a["HitchOffset"]; back = max(back, pos + b["Wheelbase"] + b["RearOverhang"])
    print(f"{name:34s} overall {back/1000:6.2f} m")
