# Conceptual / Realistic paper-space display and PDF

Run `CE_SHADEDPDF`, or use Project > Project Setup > Conceptual / Realistic PDF,
or Production Centre > Deliver. All inputs use the standard light/dark CE popup.

1. Tick the required paper-space layouts (Select all / Clear all supported).
2. Choose Conceptual or Realistic.
3. Leave Export PDFs checked to export one PDF per layout, or clear it to fix
   the paper-space display only.
4. Choose an installed PDF PC3, 150/300/600 DPI shaded quality, and output folder.
5. Leave Use layout CTB/STB plot styles clear for object/material colours.
   Enable it when the page's plot-style colour/lineweight overrides are intended.
6. Apply / export. Output names include drawing, layout and style; numbered
   suffixes protect existing PDFs. Read command history for each sheet's result.

Model-space visual style does not control a layout's floating viewports.
The command assigns the selected VisualStyleId and explicit visual-style
ShadePlot settings to each model viewport in the checked layouts. It clears
legacy hidden-line plotting, sets layout shade plotting to AsDisplayed, and
uses Custom shaded quality instead of Draft (wireframe). It does not change
viewport scale, camera, position, clipping, layer visibility or engineering data.

Display changes remain in the drawing (save the DWG to retain them). PDF output
uses an in-memory page setup with the original physical paper dimensions and
rotation. It outputs the complete paper layout at 1:1 paper scale; viewport
scales remain unchanged. No fit-to-paper shrinking occurs. The command stops
before changing display if the selected PDF device lacks matching paper.
Full-bleed/printable margins still belong to the chosen PC3; check Plot Preview
for title-block content near margins. Existing CTB/STB references are retained.

PDFs are generated in the foreground using AutoCAD's native plot engine. Each
file is staged and checked for a PDF header before being moved to its final
name. Existing files are never overwritten. Plot cancellation stops the batch;
already completed PDFs and display changes remain. Plot failures are reported
per layout. The original active layout/viewport and BACKGROUNDPLOT setting are
restored in finally, and temporary files are cleaned up.

Conceptual/Realistic can shade visible faces, meshes and solids. A Civil surface
shown only as contours/triangles or a corridor code-set hiding its shapes will
still need suitable Civil 3D styles; the command does not manufacture shaded
geometry or assign materials. Realistic displays existing materials. Shaded
viewport PDF content can be rasterized by AutoCAD at the selected DPI; it is
not a guarantee of all-vector output or photorealistic rendering.

Validation: API compilation against AutoCAD 2024 references; policy regressions
for paper-size preservation and filename collisions; actual dialog tests in
both themes at normal/scaled sizes. Native Civil 3D screen/PDF validation in the
affected DWG is still required, including mixed paper sizes, clipped viewports,
materials, cancellation and a failed/missing PDF driver.
