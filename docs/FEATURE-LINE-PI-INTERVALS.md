# Feature-line PI interval fix

Run `CE_DENSIFYFEATURELINES`, enter the interval in metres, confirm drawing
coordinate units and choose PI vertices. Select one or multiple editable
feature lines, then review the exact new-point/promotion counts.

The command targets fixed horizontal chainages from each feature-line start:
for 0.5 m, insert at 0.5, 1.0, 1.5 m and so on. Chainage follows true plan arc
length, independent of slope. It does not divide the whole length into a
rounded number of equal parts or reset the grid at each existing vertex.
The terminal remainder can be shorter. Existing off-grid vertices stay where
they are, so the gaps between *all* vertices can be shorter than the requested
interval. This is densification, not deletion or redistribution of existing
geometry controls.

Previously the code used Length2D with the native Curve distance sampler and
skipped candidates near *any* existing point. In PI mode, that could leave
regularly spaced elevation-only points unconverted and produce an incomplete
PI grid. The fix uses an explicit horizontal PI/bulge plan, obtains native Z
by vertical projection onto the original feature line and distinguishes PI
points from elevation-only controls. Coincident elevation points are promoted
to PIs at their original XYZ. Elevation-only mode retains existing point types.

Targets are captured before editing and applied in reverse chainage order.
Arc splits retain the original included angle/radius through subsegment bulges.
Successful completion verifies interval PI positions, point counts, original
XYZ/relative-elevation state, total horizontal length and final arc bulges.
Unsupported native curve operations or a verification failure abort the whole
transaction rather than committing partial edits. Existing feature-line
ObjectIds, names, styles, layers, sites and links are retained; no replacement
feature line is created. Referenced, noneditable and locked-layer objects are
skipped before preview. Selection is deduplicated.

Drawing units can be metres, millimetres, feet or inches; confirm them when
INSUNITS is unspecified. Candidate counts are capped at 100,000 to prevent
unbounded edits. Multiplication by the grid index avoids cumulative floating
point stepping drift.

Automated tests cover fractional spacing, terminal remainders, off-grid PIs,
PI/elevation collisions and promotion, repeat-run idempotence, metre conversions,
steep grades, clockwise/counterclockwise/major arc splitting, invalid inputs
and point limits. The native command/geometry bridge compiles against Civil
3D 2024 reference assemblies. Actual insertion, relative-surface controls,
closed seams and site-intersection effects still require testing in Civil 3D
on the affected DWG; automated policy tests do not run the Civil geometry engine.
