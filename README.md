# MEP_Coor_Mep_Ver1

Revit 2023 external command for lowering a straight pipe or duct around a selected obstacle.

## Build and load

Build MEP_Coor_Element_ver1.csproj in Release with .NET Framework 4.8 and Revit 2023 installed in the default location. Load bin/Release/MEP_Coor_Element_ver1.dll with Revit Add-In Manager. Run Test-RoutePlan.ps1 in PowerShell to check the offset calculations without Revit.

## Workflow

1. Select an unpinned straight pipe or duct, horizontal or sloped. Vertical runs and curved paths are unsupported.
2. Choose the active model or a direct Revit Link to pick an obstacle. When loaded nested attachments are available, choose Nested Link to scan for solid intersections and select a result by element ID and placement path. The run must belong to the active model. Linked documents are read-only.
3. The command computes an elevation change in 100 mm steps up to 1500 mm and targets 50 mm clearance from the selected obstacle. It splits the original run at four points and uses four 45-degree elbows. For sloped runs the offset is normal to the original axis within the vertical plane.
4. A branch in the affected span stops the operation. The command checks original physical connections, elbow connections, size, type, insulation and lining types and thicknesses, and populated writable project/shared parameters on the segments before committing.

## Limitations and testing

The 50 mm clearance applies to the selected obstacle. The check uses projections of triangulated faces and may reject feasible routes near irregular obstacles. All five segments and four elbows are also checked for solid intersections in the active document, loaded direct RVT links and their loaded nested attachments, regardless of where the obstacle was picked. A secondary collision cancels the operation and reports the element and placement path. The command does not search for a different route.

The scan follows each placement separately and composes its transform with every parent transform. Direct overlays are included. Nested overlays, unavailable link documents and objects without usable solids are excluded. The scan is model-wide and does not follow view visibility settings.

For nested testing, attach a structural RVT inside an architectural RVT. Place the architectural RVT twice with different rotations in the host. Check that the Nested Link list identifies the correct placement of a beam. Verify that a secondary collision with a nested beam cancels a route even when the selected obstacle is in the host. Change the inner attachment to Overlay and reload to confirm exclusion.

For link testing, place the same RVT twice with different rotations and offsets. Pick a beam in one instance and verify clearance. Position another obstacle in the second instance at a proposed elbow and verify rollback and reported instance ID. Repeat with an active-model obstacle. Confirm that cancelling the model picker leaves the run unchanged.

Test in a model copy with round and rectangular ducts, sloped pipes, insulated runs, branches inside and outside the offset, insufficient fitting space, and a second obstacle at an elbow. Verify system membership, routing preferences, dimensions, tags, and rollback in Revit. The standalone tests cover the planner only.
