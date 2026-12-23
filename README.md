# MEP_Coor_Mep_Ver1

Revit 2023 external command for lowering a straight pipe or duct around a selected obstacle.

## Build and load

Build MEP_Coor_Element_ver1.csproj in Release with .NET Framework 4.8 and Revit 2023 installed in the default location. Load bin/Release/MEP_Coor_Element_ver1.dll with Revit Add-In Manager. Run Test-RoutePlan.ps1 in PowerShell to check the offset calculations without Revit.

## Workflow

1. Select an unpinned straight pipe or duct, horizontal or sloped. Vertical runs and curved paths are unsupported.
2. Click a host obstacle or a Revit Link. The tool detects the click and lets you select one or more primary obstacles in the matching model space. The run must belong to the active model. Linked documents are read-only.
3. Choose Up/Down to offset in Z, or Left/Right to offset in XY. Choose 45°, 90°, 30°, 60°, or a custom angle. The command computes an offset in 100 mm steps up to 1500 mm and targets 50 mm clearance from the selected obstacles. A 90-degree route uses two elbows; other angles use four. For sloped runs the offset direction is projected perpendicular to the original axis.
4. A branch in the affected span stops the operation. The command checks original physical connections, elbow connections, size, type, insulation and lining types and thicknesses, and populated writable project/shared parameters on the segments before committing.

## Limitations and testing

The 50 mm clearance applies only to the selected primary obstacles. Unselected clashes are intentionally left for separate operations. The check uses projections of triangulated faces and may reject feasible routes near irregular obstacles. The command does not search for a different route.

The scan follows each placement separately and composes its transform with every parent transform. Direct overlays are included. Nested overlays, unavailable link documents and objects without usable solids are excluded. The scan is model-wide and does not follow view visibility settings.

For nested testing, attach a structural RVT inside an architectural RVT. Place the architectural RVT twice with different rotations in the host. Check that a selected nested obstacle is mapped to the correct placement. Change the inner attachment to Overlay and reload to confirm exclusion.

For link testing, place the same RVT twice with different rotations and offsets. Pick a beam in one instance and verify clearance. Repeat with an active-model obstacle and multiple selected obstacles.

Test in a model copy with round and rectangular ducts, sloped pipes, insulated runs, branches inside and outside the offset, insufficient fitting space, and a second obstacle at an elbow. Verify system membership, routing preferences, dimensions, tags, and rollback in Revit. The standalone tests cover the planner only.
