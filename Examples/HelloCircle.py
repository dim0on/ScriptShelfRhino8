#! python 2
# @title: Add a circle
# @description: Creates a Rhino circle from a picked center and radius.
# @category: Geometry

import rhinoscriptsyntax as rs
import scriptcontext as sc
import Rhino
import System

radius = rs.GetReal("Circle radius", 10.0, 0.001)
if radius is not None:
    center = rs.GetPoint("Circle center")
    if center is not None:
        circle = Rhino.Geometry.Circle(center, radius)
        circle_id = sc.doc.Objects.AddCircle(circle)
        if circle_id != System.Guid.Empty:
            sc.doc.Views.Redraw()
