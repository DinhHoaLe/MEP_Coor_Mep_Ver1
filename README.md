# MEP_Coor_Mep_Ver1

Revit 2023 add-in prototype for lowering a straight pipe or duct to avoid a selected clash.

## Build

Open `MEP_Coor_Element_ver1.slnx` or build `MEP_Coor_Element_ver1.csproj` with Visual Studio/MSBuild. The project references the Revit 2023 API from `C:\Program Files\Autodesk\Revit 2023`.

Load `bin/Release/MEP_Coor_Element_ver1.dll` with Revit Add-In Manager.

## Current scope

- Pick the element to adjust first, then the obstacle.
- First element must be a horizontal straight pipe or duct.
- The command searches downward up to 1500 mm and uses 50 mm clearance.
- The current route uses 45-degree transitions and attempts to reconnect fittings.

This is an early prototype. Test in a copy of a Revit model.
