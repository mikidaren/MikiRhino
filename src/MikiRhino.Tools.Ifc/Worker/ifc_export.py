# SPDX-License-Identifier: MIT
"""Isolated IFC4 writer. Only the caller's verified runtime supplies IfcOpenShell."""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import sys
import uuid


class GeometryError(ValueError):
    pass


class SemanticError(ValueError):
    pass


def xy(point):
    return point["x"], point["y"]


def ring(points):
    return [xy(p) for p in points]


def area(points):
    return abs(sum(a[0] * b[1] - b[0] * a[1]
                   for a, b in zip(points, points[1:] + points[:1]))) / 2


def cut_area(openings):
    """Union of opening rectangles in the local wall elevation."""
    rects = [(o["offsetM"], o["offsetM"] + o["clearWidthM"], o.get("sillHeightM", 0),
              o.get("sillHeightM", 0) + o["clearHeightM"]) for o in openings]
    xs = sorted({x for left, right, _, _ in rects for x in (left, right)})
    total = 0
    for x0, x1 in zip(xs, xs[1:]):
        intervals = sorted((lo, hi) for left, right, lo, hi in rects if left < x1 and right > x0)
        top = -math.inf
        for low, high in intervals:
            total += (x1 - x0) * max(0, high - max(top, low))
            top = max(top, high)
    return total


def landing(points):
    ys = sorted({p[1] for p in points})
    best, width = None, 0
    for y0, y1 in zip(ys, ys[1:]):
        y = (y0 + y1) / 2
        xs = sorted(x0 + (y - ya) * (x1 - x0) / (yb - ya)
                    for (x0, ya), (x1, yb) in zip(points, points[1:] + points[:1])
                    if (ya > y) != (yb > y))
        for x0, x1 in zip(xs[::2], xs[1::2]):
            if x1 - x0 > width:
                best, width = ((x0 + x1) / 2, y), x1 - x0
    if best is None:
        raise GeometryError()
    return best, width


def stair_profile(stair, spaces, elevations, tolerance):
    (start, aw), (end, bw) = [landing(ring(spaces[k]["vertices"])) for k in stair["landingSpaceIds"]]
    if math.dist(start, end) <= tolerance:
        start, end = (start[0] - aw / 4, start[1]), (end[0] + bw / 4, end[1])
    bottom, top = elevations[stair["fromLevelId"]], elevations[stair["toLevelId"]]
    if bottom > top:
        start, end, bottom, top = end, start, top, bottom
    run, rise, width = math.dist(start, end), top - bottom, stair["widthM"]
    steps = math.ceil(rise / 0.18)
    if min(run, rise, width) <= tolerance or not 1 <= steps <= 10000:
        raise GeometryError()
    ax, ay = (end[0] - start[0]) / run, (end[1] - start[1]) / run
    right = (ay, -ax, 0)
    origin = (start[0] - right[0] * width / 2, start[1] - right[1] * width / 2, bottom)
    points = [(0, 0)]
    for i in range(1, steps + 1):
        points.extend([((i - 1) * run / steps, rise * i / steps), (i * run / steps, rise * i / steps)])
    points.append((run, 0))
    return points, origin, right, (ax, ay, 0), width


def module_paths(root):
    root = root.resolve(strict=True)
    manifest = json.loads((root / "runtime-manifest.json").read_bytes())
    paths = manifest.get("moduleSearchPaths")
    if paths is None:
        paths = ["Lib/site-packages"]
    if not isinstance(paths, list) or not 1 <= len(paths) <= 8:
        raise ValueError()
    result = []
    for name in paths:
        relative = Path(name)
        if relative.is_absolute() or relative.drive or ".." in relative.parts:
            raise ValueError()
        path = (root / relative).resolve(strict=True)
        if root not in path.parents or not path.is_dir():
            raise ValueError()
        result.append(str(path))
    return result


class IfcWriter:
    def __init__(self, ios, project, tolerance):
        self.ios, self.project, self.tol = ios, project, tolerance
        self.file = ios.file(schema="IFC4")
        self.create = self.file.create_entity
        self.shapes = {}
        self.curves = {}
        self.voids = {}
        self.maps = {}
        self.guid_namespace = uuid.uuid5(uuid.NAMESPACE_URL, "MikiRhino:" + project["projectId"])
        self.world = self.axes((0, 0, 0))
        self.context = self.create("IfcGeometricRepresentationContext", ContextType="Model",
                                   CoordinateSpaceDimension=3, Precision=tolerance, WorldCoordinateSystem=self.world)

    def guid(self, key):
        return self.ios.guid.compress(uuid.uuid5(self.guid_namespace, key).hex)

    def point(self, coords):
        return self.create("IfcCartesianPoint", tuple(map(float, coords)))

    def direction(self, values):
        return self.create("IfcDirection", tuple(map(float, values)))

    def axes(self, origin, z=(0, 0, 1), x=(1, 0, 0)):
        return self.create("IfcAxis2Placement3D", self.point(origin), self.direction(z), self.direction(x))

    def polyline(self, points, closed=True):
        vertices = [self.point(p) for p in points]
        if closed:
            vertices.append(vertices[0])
        return self.create("IfcPolyline", vertices)

    def swept(self, points, depth, origin=(0, 0, 0), z=(0, 0, 1), x=(1, 0, 0)):
        profile = self.create("IfcArbitraryClosedProfileDef", "AREA", None, self.polyline(points))
        return self.create("IfcExtrudedAreaSolid", profile, self.axes(origin, z, x),
                           self.direction((0, 0, 1)), float(depth))

    def representation(self, item, kind="SweptSolid", label="Body"):
        return self.create("IfcShapeRepresentation", self.context, label, kind, [item])

    def product(self, kind, row, rep=None, origin=(0, 0, 0), x=(1, 0, 0), **attributes):
        geometry = self.create("IfcProductDefinitionShape", Representations=[rep]) if rep else None
        return self.create(kind, GlobalId=self.guid(kind + ":" + row["id"]), Name=row.get("name", row["id"]),
                           ObjectPlacement=self.create("IfcLocalPlacement", RelativePlacement=self.axes(origin, x=x)),
                           Representation=geometry, **attributes)

    def link(self, kind, **attributes):
        return self.create(kind, GlobalId=self.ios.guid.new(), **attributes)

    def aggregate(self, parent, children):
        if children:
            self.link("IfcRelAggregates", RelatingObject=parent, RelatedObjects=children)

    def curve_product(self, kind, row, points, level, closed=True, **attributes):
        coords = [(x, y, 0.0) for x, y in points]
        rep = self.representation(self.polyline(coords, closed), "Curve3D", "FootPrint" if closed else "Axis")
        obj = self.product(kind, row, rep, (0, 0, level), **attributes)
        self.curves[obj.GlobalId] = (coords + coords[:1] if closed else coords, level)
        return obj

    def solid(self, kind, row, item, volume, **placement):
        if not math.isfinite(volume) or volume <= 0:
            raise GeometryError()
        obj = self.product(kind, row, self.representation(item), **placement)
        self.shapes[obj.GlobalId] = volume
        return obj

    def build(self):
        p = self.project
        metre = self.create("IfcSIUnit", UnitType="LENGTHUNIT", Name="METRE")
        project = self.create("IfcProject", GlobalId=self.guid("project"), Name=p["name"],
                              RepresentationContexts=[self.context], UnitsInContext=self.create("IfcUnitAssignment", [metre]))
        building = self.product("IfcBuilding", {"id": "building", "name": p["name"]}, CompositionType="ELEMENT")
        self.aggregate(project, [building])
        elevations = {r["id"]: r["elevationM"] for r in p["levels"]}
        storeys = {r["id"]: self.curve_product("IfcBuildingStorey", r, ring(r["envelope"]), r["elevationM"],
                  CompositionType="ELEMENT", Elevation=float(r["elevationM"])) for r in p["levels"]}
        self.aggregate(building, list(storeys.values()))
        contained = {k: [] for k in storeys}
        spatial = {k: [] for k in storeys}
        spaces = {s["id"]: s for s in p.get("spaces", [])}
        for s in spaces.values():
            key = s["levelId"]
            obj = self.curve_product("IfcSpace", s, ring(s["vertices"]), elevations[key], CompositionType="ELEMENT")
            spatial[key].append(obj)
        for key, values in spatial.items():
            self.aggregate(storeys[key], values)
        guides = [self.curve_product("IfcAnnotation", g, [xy(g["start"]), xy(g["end"])], 0, closed=False)
                  for g in p.get("grids", [])]
        if guides:
            self.link("IfcRelContainedInSpatialStructure", RelatingStructure=building, RelatedElements=guides)
        for s in p.get("slabs", []):
            key, thickness, vertices = s["levelId"], s["thicknessM"], ring(s["vertices"])
            contained[key].append(self.solid("IfcSlab", s, self.swept(vertices, thickness),
                                  area(vertices) * thickness, origin=(0, 0, elevations[key] - thickness)))

        openings = {}
        for o in p.get("openings", []):
            openings.setdefault(o["hostWallId"], []).append(o)
        for w in p.get("walls", []):
            key, start, end = w["levelId"], xy(w["start"]), xy(w["end"])
            length, thickness, height = math.dist(start, end), w["thicknessM"], w["heightM"]
            ax = ((end[0] - start[0]) / length, (end[1] - start[1]) / length, 0)
            half = thickness / 2
            def strip(left, right):
                return [(left, -half), (right, -half), (right, half), (left, half)]
            cuts = openings.get(w["id"], [])
            origin = (*start, elevations[key])
            wall = self.solid("IfcWall", w, self.swept(strip(0, length), height),
                              (length * height - cut_area(cuts)) * thickness, origin=origin, x=ax)
            contained[key].append(wall)
            for o in cuts:
                left, width, high = o["offsetM"], o["clearWidthM"], o["clearHeightM"]
                cut = self.swept(strip(left, left + width), high, (0, 0, o.get("sillHeightM", 0)))
                opening = self.solid("IfcOpeningElement", o, cut, width * high * thickness,
                                     origin=origin, x=ax, ObjectType=o["kind"], PredefinedType="OPENING")
                self.link("IfcRelVoidsElement", RelatingBuildingElement=wall, RelatedOpeningElement=opening)
                self.voids[opening.GlobalId] = wall.GlobalId

        for s in p.get("stairs", []):
            points, origin, normal, axis, width = stair_profile(s, spaces, elevations, self.tol)
            stair = self.solid("IfcStair", s, self.swept(points, width, origin, normal, axis), area(points) * width)
            contained[s["fromLevelId"]].append(stair)
        types = {}
        typed = {}
        for t in p.get("componentTypes", []):
            w, d, h = t["widthM"], t["depthM"], t["heightM"]
            rep = self.representation(self.swept([(0, 0), (w, 0), (w, d), (0, d)], h))
            mapping = self.create("IfcRepresentationMap", self.world, rep)
            typ = self.create("IfcBuildingElementProxyType", GlobalId=self.guid("type:" + t["id"]),
                              Name=t["name"], RepresentationMaps=[mapping], PredefinedType="NOTDEFINED")
            types[t["id"]] = typ, mapping, w * d * h
            self.maps[typ.GlobalId] = w * d * h
        identity = self.create("IfcCartesianTransformationOperator3D", LocalOrigin=self.point((0, 0, 0)))
        for i in p.get("instances", []):
            typ, mapping, volume = types[i["typeId"]]
            key, angle = i["levelId"], math.radians(i.get("rotationDegrees", 0))
            rep = self.representation(self.create("IfcMappedItem", mapping, identity), "MappedRepresentation")
            obj = self.product("IfcBuildingElementProxy", i, rep, (*xy(i["position"]), elevations[key]),
                               (math.cos(angle), math.sin(angle), 0))
            self.shapes[obj.GlobalId] = volume
            typed.setdefault(typ.GlobalId, []).append(obj)
            contained[key].append(obj)
        for guid, instances in typed.items():
            self.link("IfcRelDefinesByType", RelatingType=self.file.by_guid(guid), RelatedObjects=instances)
        for key, elements in contained.items():
            if elements:
                self.link("IfcRelContainedInSpatialStructure", RelatingStructure=storeys[key], RelatedElements=elements)
        return self.file

    def verify(self, reopened):
        p = self.project
        expected = {"IfcProject": 1, "IfcBuilding": 1}
        collections = {"IfcBuildingStorey": "levels", "IfcSpace": "spaces", "IfcAnnotation": "grids",
                       "IfcWall": "walls", "IfcSlab": "slabs", "IfcOpeningElement": "openings",
                       "IfcStair": "stairs", "IfcBuildingElementProxyType": "componentTypes",
                       "IfcBuildingElementProxy": "instances", "IfcRelVoidsElement": "openings"}
        expected.update({kind: len(p.get(field, [])) for kind, field in collections.items()})
        expected["IfcRelDefinesByType"] = len({i["typeId"] for i in p.get("instances", [])})
        counts = {kind: len(reopened.by_type(kind, include_subtypes=False)) for kind in expected}
        if reopened.schema != "IFC4" or expected != counts:
            raise SemanticError()
        voids = {v.RelatedOpeningElement.GlobalId: v.RelatingBuildingElement.GlobalId
                 for v in reopened.by_type("IfcRelVoidsElement")}
        if voids != self.voids:
            raise SemanticError()
        for i in p.get("instances", []):
            obj = reopened.by_guid(self.guid("IfcBuildingElementProxy:" + i["id"]))
            if len(obj.IsTypedBy) != 1 or obj.IsTypedBy[0].RelatingType.GlobalId != self.guid("type:" + i["typeId"]):
                raise SemanticError()

        import ifcopenshell.geom as geom
        from ifcopenshell import ifcopenshell_wrapper as wrapper

        settings = geom.settings()
        settings.set("iterator-output", wrapper.NATIVE)
        settings.set("dimensionality", wrapper.CURVES_SURFACES_AND_SOLIDS)
        settings.set("disable-opening-subtractions", False)
        def shape(entity, rep=None):
            return geom.create_shape(settings, entity, repr=rep, geometry_library="opencascade")

        def volume_ok(native, expected_volume):
            # Hold the native element and its representation alive while reading OCC topology.
            compound = native.as_compound()
            actual = compound.volume().to_double()
            if not compound.is_manifold() or not math.isfinite(actual) or actual <= 0 or not math.isclose(
                    actual, expected_volume, rel_tol=1e-7, abs_tol=min(self.tol ** 3, expected_volume * 1e-6)):
                raise GeometryError()
        try:
            for guid, volume in self.shapes.items():
                element = shape(reopened.by_guid(guid))
                volume_ok(element.geometry, volume)
            for guid, volume in self.maps.items():
                mapping = reopened.by_guid(guid).RepresentationMaps[0]
                native = shape(mapping.MappedRepresentation)
                volume_ok(native, volume)
            for guid, (points, elevation) in self.curves.items():
                obj = reopened.by_guid(guid)
                rep = obj.Representation.Representations[0]
                polyline = rep.Items[0]
                actual = [tuple(v.Coordinates) for v in polyline.Points]
                z = obj.ObjectPlacement.RelativePlacement.Location.Coordinates[2]
                if not polyline.is_a("IfcPolyline") or len(actual) != len(points) or abs(z - elevation) > self.tol or any(
                        math.dist(a, b) > self.tol for a, b in zip(actual, points)):
                    raise GeometryError()
                element = shape(obj, rep)
                if element.geometry.as_compound().num_edges() < 1:
                    raise GeometryError()
        except Exception as exc:
            raise GeometryError() from exc
        return counts


def main():
    # Keep library diagnostics (including native stdout/stderr) out of the protocol.
    reply_fd = os.dup(sys.stdout.fileno())
    with open(os.devnull, "wb") as sink:
        os.dup2(sink.fileno(), sys.stdout.fileno())
        os.dup2(sink.fileno(), sys.stderr.fileno())
    result = {"success": False, "schema": "IFC4", "entityCounts": {}, "geometryVerified": False,
              "errors": ["ifc.workerFailed"], "projectSha256": None}
    created = None
    try:
        parser = argparse.ArgumentParser(add_help=False)
        for arg in ("runtime", "project", "output"):
            parser.add_argument("--" + arg, type=Path, required=True)
        args = parser.parse_args()
        if not (sys.flags.isolated and sys.flags.no_site and sys.dont_write_bytecode):
            raise ValueError()
        paths = module_paths(args.runtime)
        sys.path.extend(paths)
        import ifcopenshell
        package_file = Path(ifcopenshell.__file__).resolve(strict=True)
        if not any(Path(path) in package_file.parents for path in paths):
            raise ValueError()
        raw = args.project.read_bytes()
        result["projectSha256"] = hashlib.sha256(raw).hexdigest().upper()
        snapshot = json.loads(raw)
        tolerance = float(snapshot["toleranceM"])
        if not math.isfinite(tolerance) or tolerance <= 0:
            raise ValueError()
        writer = IfcWriter(ifcopenshell, snapshot["project"], tolerance)
        model = writer.build()
        payload = model.to_string().encode("utf-8")
        with args.output.open("xb") as stream:
            created = args.output
            stream.write(payload)
        reopened = ifcopenshell.open(str(args.output))
        counts = writer.verify(reopened)
        result.update(success=True, geometryVerified=True, errors=[], entityCounts=counts, ifcSha256=hashlib.sha256(payload).hexdigest().upper())
    except GeometryError:
        result["errors"] = ["ifc.geometryFailed"]
    except SemanticError:
        result["errors"] = ["ifc.semanticFailed"]
    except (Exception, SystemExit):
        result["errors"] = ["ifc.workerFailed"]
    finally:
        if created is not None and not result["success"]:
            try:
                created.unlink(missing_ok=True)
            except OSError:
                pass  # The parent also removes its owned staging directory.
        with os.fdopen(reply_fd, "w", encoding="ascii") as reply:
            print(json.dumps(result, separators=(",", ":")), file=reply)


if __name__ == "__main__":
    main()
