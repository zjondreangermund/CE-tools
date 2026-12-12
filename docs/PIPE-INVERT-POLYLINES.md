# Supplied pipe invert profile command

`CE_PIPEINVERTPROFILE` uses the same CE Tools light/dark popup, profile-view
checkboxes, scope selection, layer dropdown and mixed-object picking as the
existing invert tools. It preserves the uploaded command's output: individual
green pipe invert segments and red vertical drop connectors at structure
centres. The default layer is `CE-PIPE-INVERT-PROFILE`; layer and scope are
remembered for the next invocation. Native network objects are read only.
The supplied original is preserved in the update ZIP under UPLOADED-REVISIONS
and is not compiled a second time. The command is registered in Production
and Final Sewer Production / Existing Network Maintenance.

The updated source kit is `downloads/CE-Tools-Production-Sewer-Refresh-Menu-UPDATED.zip`.
Apply its updater to the complete repository, rebuild/install and restart Civil 3D.

## Long-section coverage fix (6 December 2026)

The previous drawing loop silently discarded pipes whose reference alignment
was missing or differed from the checked profile view, even when Civil 3D
actually displayed them there. It could report recognized parts followed by
zero output and zero skipped. Actual `GetProfileViewsDisplayingMe()` membership
now takes priority. Reference alignment is used only when membership is empty
or unavailable; membership in a different view never authorizes drawing here.

Selecting a structure now adds its directly connected pipes and deduplicates
pipes also selected directly or through labels. It does not traverse the whole
network. Structure centres remain the endpoint locations; an unconnected end
uses the pipe endpoint XY. Invert elevation math and drop colours are retained.
Each checked view reports matched pipes, segments, drops, parts outside its
scope and projection failures. Failed native point conversions are rejected
with pipe/structure handles and a reason. A zero-output run shows a themed
explanation and rolls back the unused output layer.

# Pipe invert polylines

`CE_DRAWPIPEINVERTS` is removed from registration and menus. The remaining
profile drawing command is `CE_PIPEINVERTPROFILE`, using the supplied file's
endpoint-invert calculation, per-pipe green segments and red vertical-drop
creation. Settings/selection use the shared popup. Long-section eligibility
uses actual display membership, as described below.

`CE_UPDATEPIPEINVERTS` updates the actual Civil 3D gravity network from selected
target polylines, across multiple profile views. Both commands are in Production
and the Final Sewer Production workflow under Existing Network Maintenance.

1. Expand the profile-view checklist and tick individual views, Select all or Clear all.
   It opens inside the same popup so Civil 3D modal ownership cannot hide a
   separate floating menu. Use Done or the header again to collapse the list.
2. Choose the target layer filter and View border tolerance (default 5.000
   plotted drawing units), then pick multiple target polylines in the drawing.
3. Pick multiple pipes, structures or their native plan/profile labels. Other
   selected objects (including profile-view frames) are skipped without an
   interrupting popup; counts appear in the CAD command history. Use the scope
   dropdown to explicitly include all displayed parts when needed.
4. Set connected-structure inclusion, sump offset and rim movement in the popup.
5. Review the proposed pipe elevations and counts, then Apply.

Drawing pick buttons temporarily close the popup and restore all its settings
after selection. Changing the checked view scope clears previous selections.
No numeric, layer or scope inputs require command-line entry.
Apply/Draw and Cancel remain pinned below the scrolling settings.

## Geometry and structure behavior

- Conversion calibrates station/elevation axes from three interior native
  profile-view points, including exaggeration and axis direction. The resulting
  transform can read polyline vertices beyond the grid; drawing Y is never
  treated as a real elevation.
- Pipe Z coordinates include half the pipe's inner height above its invert.
  Endpoints with wall offsets are evaluated on the centre-to-centre target grade.
- At a drop, each pipe samples the target segment on its own side of the structure.
  Drawing direction and pipe start/end ordering do not change the result.
- Pipe slopes follow the new target. Matching an arbitrary target cannot also
  preserve the old slope. Pipe diameters, plan coordinates and connections are
  retained; rules are not reapplied.
- Included structure sumps follow the lowest updated connected invert minus the
  requested offset (default zero). Rims retain their current elevations by
  default. Optional rim movement applies the sump delta and disables automatic
  rim surface adjustment on those structures.
- Native labels read the changed model after regeneration. Static text is not
  rewritten, and label styles/text sizes are not changed.
- Coincident overlapping targets are accepted when they produce the same pipe
  inverts within the existing numeric precision. Conflicting targets, uncovered selected
  pipes, referenced parts, locked part layers and incompatible structure
  constraints stop the update. All changes share one transaction and roll back
  on failure. Endpoint and structure checks reject unintended changes to other
  parts. The command does not queue a redesign from its own object writes.

## Supported target scope

Use open, straight-segment lightweight polylines crossing a checked, unsplit
profile view or its chosen tolerance margin. End vertices may extend past any
view border; even a segment with both ends outside can match its intervening
overlap. The entire target still defines the selected pipe ends, including
ends outside the plotted range. Multiple disjoint targets can belong to one view.
When view borders overlap, assignment prefers the greatest actual grid
intersection and then selected-part coverage. Equally strong assignments are
checked for conflicting pipe elevations before any edit.
The border tolerance expands only view association, not invert precision or
target coverage: it does not invent a grade beyond the target's own endpoints.
Targets may be drawn in either direction but cannot backtrack in station.
Polyline bends or vertical drops inside a single pipe are rejected because a
straight pipe cannot match them: put a structure at that location first.

Split profile views, closed/curved polylines and crossing pipes without a
station span require separate handling. A standalone vertical target does not
define a pipe grade; use a connected target run for updating drops. If an
unselected connected pipe prevents the requested sump elevation, include that
pipe in the edit or lower the target. Civil 3D may impose additional catalogue
geometry constraints, especially at wall-offset connections.

## Validation

- `dotnet run --project tests/CE.Tools.PipeInverts.Tests`: geometry, outside-grid
  transforms, clipping, tolerance, mixed-reference selection, displayed-view
  membership precedence and structure-to-pipe expansion checks.
- `dotnet build tests/CE.Tools.PipeInverts.ApiCompile.Tests`: Civil 3D 2024
  API compile check, including the popup controls.
- `dotnet run --project tests/CE.Tools.PipeInverts.Ui.Tests` (Windows): exercises
  the actual dialog and theme with CAD identity doubles; checks expansion,
  individual ticks, Select all/Clear all, selection invalidation, reopened
  dialog state, overlap tolerance persistence and fixed action buttons in both
  commands and both themes.
- `dotnet run --project tests/CE.Tools.CSharpSyntax.Tests -- .`: repository
  syntax, shared alias and modal-dialog owner checks.
- CI repeats geometry and API checks on Windows. Interactive Civil 3D drawing
  validation remains required, including undo, two-view matching, different
  vertical exaggerations, branch junctions, rim controls and catalogue resizing.

## 12 December: target kinks and profile length sorting
In CE_UPDATEPIPEINVERTS select Fit pipe ends (allow intermediate kinks), the default, to match the orange target at each pipe's structure-centre stations. True drops exactly at structure stations retain distinct incoming/outgoing inverts. Where an intermediate kink falls inside one existing straight pipe, the pipe follows the endpoint chord, not the intermediate vertex; the review lists affected pipes and maximum vertical deviation. Exact grade only retains strict rejection. No automatic structure insertion or topology changes. Check slope, cover and design before Apply. Existing rim and rollback rules remain. Profile checklist supports sorting by length without losing picks; CE_PROFILEVIEWARRANGE supports physical horizontal/vertical/grid arrangement longest-to-shortest or shortest-to-longest by displayed station span. Native drawing verification pending.

### Connected incoming pipes
The default Match all incoming / outgoing connected pipes option fits the connected ends of branch and crossing pipes at target junctions, including those outside checked views. Full compatible own-profile targets take priority. Other physical endpoints remain unchanged unless another matched junction supplies a target. For an unmatched crossing branch at a vertical drop, use the lowest target connection level. Sumps sit at or below the lowest resulting connection; rims remain fixed unless requested. Review automatic changes and grades (0.65% warning) before applying. No network-wide recursive changes. Native Civil 3D testing pending.
