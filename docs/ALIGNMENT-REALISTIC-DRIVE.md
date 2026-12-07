# Drive the actual Civil 3D design

Select an alignment in the Model tab and right-click **CE Tools > Drive - CE
Realistic**, or run `CE_ROADDRIVE`. The command is also on the Road Design
ribbon. This adds a CE viewer alongside Civil 3D's original Drive command; it
does not replace Autodesk commands or the existing CE geometry-review tools.

The setup popup selects actual alignments, associated profiles and final road
surfaces in the drawing. Pick can return to the drawing without losing input.
Choose the station range, metres/feet, lane offset (+right), sampling interval,
starting camera, height, Day/Night and a setting: Town, City, Rural town,
Informal, Industrial, Residential or Highway. Day/night is independent of the
setting. A final road surface supplies lane elevations including crossfall;
profile-only uses centreline levels. Missing design samples stop the drive.
No flat replacement road, centreline elevation guesses or generic road template
is generated. The native viewport renders the drawing's own corridors,
surfaces, grading, solids, buildings, trees and other visible model geometry.

The live control window provides Play/Pause/Restart, station scrubbing, speed,
reverse direction, Driver/Bonnet/Passenger/Truck driver/Chase/Side/Aerial views,
camera height, look-ahead, zoom/lens, pan and yaw/pitch orbit controls. Native
Pan/Orbit/Zoom buttons pause follow; Esc exits the navigation command and
Return to follow camera restores follow. Refresh from actual design rebuilds
the sampled route after edits. Commands pause playback to prevent competing
with editing or navigation. Playback runs only when the source drawing is
active and its editor is quiescent, with graphics capped at 20 updates/second.
Long pauses do not accumulate a jump when playback resumes.

Temporary context scenery is optional and illustrative. It adds pitched-roof
houses and trees, denser/taller city buildings, small informal structures,
industrial sheds/loading doors, or sparse highway vegetation outside the
chosen setback. Context density is bounded to a moving review window rather
than the whole road. Select a context terrain surface to place objects at
actual ground levels; uncovered positions are omitted. Without one, context
uses illustrative route-level ground. This setback is not an automatic parcel,
junction or utility-clearance check; increase it or hide context where it
obscures actual design. Source road geometry, sidewalks and markings are never
invented or overwritten. The optional rounded review vehicle is an illustrative
sedan, not a supplied/licensed model or a vehicle-dynamics simulation.

All scenery, vehicle and sky graphics are native transient objects, never
appended to the DWG. Native Realistic shading displays existing design
materials. Day/night changes the review sky and brightness, with warm window
and lamp colours at night; it is a visual preview, not a photometric lighting
study or ray-traced render. Texture/photo realism depends on actual model
geometry/materials and the installed AutoCAD graphics system. Civil objects
must have visible faces/solids in their own styles; wire-only designs cannot
become textured 3D roads through a camera change.

Close / restore view removes transient graphics and restores the captured
view, including perspective, visual style, zoom and brightness. Switching or
closing drawings ends the session. Engineering entities are read only. The
command does not save the DWG or alter layouts, viewports, design data or
persistent asset/layer/material definitions.

Automated checks cover path interpolation at large survey coordinates,
physical-speed/unit conversion, reverse/end clamping, nonfinite/invalid source
rejection, every camera preset at ends and bends, all themes, profile-dependent
popup choices, retained drawing-pick inputs, live controls and safe-close
requests in both themes at normal/scaled sizes. The native API is compiled
against Civil 3D/AutoCAD 2024 references. Interactive Civil 3D testing remains
required for native rendering, menu selection, all lifecycle/cleanup events,
materials, large models and performance on the user's actual drawing.
