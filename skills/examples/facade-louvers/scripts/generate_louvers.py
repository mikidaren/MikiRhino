# SPDX-License-Identifier: MIT
# Copyright (c) 2026 mikidaren
# Python 2.7/3 compatible. The host owns the atomic transaction and cancellation.
import json
import math
import Rhino
from System import Guid


def generate(doc, args):
    try:
        integer_types = (int, long)
        string_types = (basestring,)
    except NameError:
        integer_types = (int,)
        string_types = (str,)
    required = ("bayWidthM", "bayHeightM", "louverCount", "finDepthM", "layerName")
    allowed = required + ("orientation", "finThicknessM")
    if not isinstance(args, dict) or any(key not in allowed for key in args):
        raise ValueError("Expected an argument object with only the documented properties.")
    if any(key not in args for key in required):
        raise ValueError("Supply bayWidthM, bayHeightM, louverCount, finDepthM and layerName.")

    def dimension(name, minimum, maximum, fallback=None):
        value = args.get(name, fallback)
        if isinstance(value, bool) or not isinstance(value, integer_types + (float,)):
            raise ValueError(name + " must be a finite number in metres.")
        value = float(value)
        if math.isnan(value) or math.isinf(value) or value < minimum or value > maximum:
            raise ValueError(name + " is outside its documented metre bounds.")
        return value

    width_m = dimension("bayWidthM", 0.1, 100)
    height_m = dimension("bayHeightM", 0.1, 100)
    depth_m = dimension("finDepthM", 0.01, 5)
    thickness_m = dimension("finThicknessM", 0.001, 0.5, 0.05)
    count = args["louverCount"]
    if isinstance(count, bool) or not isinstance(count, integer_types) or not 1 <= count <= 200:
        raise ValueError("louverCount must be an integer from 1 to 200.")
    orientation = args.get("orientation", "horizontal")
    if orientation not in ("horizontal", "vertical"):
        raise ValueError("orientation must be horizontal or vertical.")
    layer_name = args["layerName"]
    if (not isinstance(layer_name, string_types) or not layer_name.strip() or
            layer_name != layer_name.strip() or len(layer_name) > 80 or
            any(ord(char) < 32 or 127 <= ord(char) <= 159 or char in ':<>/\\|?*"' for char in layer_name) or
            not Rhino.DocObjects.ModelComponent.IsValidComponentName(layer_name)):
        raise ValueError("layerName must be a plain top-level layer name of 1 to 80 characters.")
    if doc is None or doc.RuntimeSerialNumber == 0:
        raise ValueError("A bound live document is required.")
    units = doc.ModelUnitSystem
    if units in (getattr(Rhino.UnitSystem, "None"), Rhino.UnitSystem.CustomUnits, Rhino.UnitSystem.Unset):
        raise ValueError("The document must use a defined physical unit system.")
    scale = Rhino.RhinoMath.UnitScale(Rhino.UnitSystem.Meters, units)
    tolerance = doc.ModelAbsoluteTolerance
    if (math.isnan(scale) or math.isinf(scale) or scale <= 0 or
            math.isnan(tolerance) or math.isinf(tolerance) or tolerance <= 0):
        raise ValueError("The document unit scale and absolute tolerance must be finite and positive.")
    width, height, depth, thickness = [value * scale for value in (width_m, height_m, depth_m, thickness_m)]
    if min(width, height, depth, thickness) <= tolerance:
        raise ValueError("Every requested dimension must exceed the document absolute tolerance.")
    span = height if orientation == "horizontal" else width
    pitch = span / count
    if pitch - thickness <= tolerance:
        raise ValueError("Fin thickness leaves no clear gap above the document tolerance.")
    layer_index = doc.Layers.FindByFullPath(layer_name, -1)
    if layer_index >= 0:
        layer = doc.Layers[layer_index]
        if layer.IsLocked or not layer.IsVisible:
            raise ValueError("The output layer must be visible and unlocked.")

    geometry = []
    for index in range(count):
        start = (index + 0.5) * pitch - thickness / 2.0
        if orientation == "horizontal":
            lower, upper = (0, 0, start), (width, depth, start + thickness)
        else:
            lower, upper = (start, 0, 0), (start + thickness, depth, height)
        box = Rhino.Geometry.Box(Rhino.Geometry.BoundingBox(
            Rhino.Geometry.Point3d(*lower), Rhino.Geometry.Point3d(*upper)))
        solid = Rhino.Geometry.Extrusion.CreateBoxExtrusion(box, True)
        if solid is None or not solid.IsValid or not solid.IsSolid:
            raise RuntimeError("A valid closed fin extrusion could not be constructed.")
        geometry.append(solid)

    if layer_index < 0:
        layer = Rhino.DocObjects.Layer()
        layer.Name = layer_name
        layer_index = doc.Layers.Add(layer)
        if layer_index < 0:
            raise RuntimeError("The output layer could not be created.")
    ids = []
    for index, solid in enumerate(geometry):
        attributes = Rhino.DocObjects.ObjectAttributes()
        attributes.LayerIndex = layer_index
        attributes.Name = "Louver-{0}-{1:03d}".format(orientation, index + 1)
        attributes.SetUserString("miki:skill", "facade-louvers")
        attributes.SetUserString("miki:role", "shading")
        object_id = doc.Objects.AddExtrusion(solid, attributes)
        if object_id == Guid.Empty:
            raise RuntimeError("A fin could not be added; the host must roll back this batch.")
        ids.append(str(object_id))
    return {"createdIds": ids, "orientation": orientation, "count": count,
            "bayWidthM": width_m, "bayHeightM": height_m, "finDepthM": depth_m,
            "finThicknessM": thickness_m, "pitchM": pitch / scale,
            "expectedFinVolumeM3": (width_m if orientation == "horizontal" else height_m) * depth_m * thickness_m}


print(json.dumps(generate(__rhino_doc__, __miki_args__), sort_keys=True))
