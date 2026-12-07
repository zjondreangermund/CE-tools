#!/usr/bin/env python3
"""Extend the existing source update kit, preserving its previous payloads."""
import argparse, ast, hashlib, json, pathlib, re, subprocess, zipfile
p=argparse.ArgumentParser();p.add_argument('base_zip',type=pathlib.Path);p.add_argument('original_upload',type=pathlib.Path);p.add_argument('output',type=pathlib.Path);a=p.parse_args()
repo=pathlib.Path(__file__).resolve().parents[1];source=repo/'src/CE.Tools.Civil3D'
with zipfile.ZipFile(a.base_zip) as z:
 if z.testzip():raise RuntimeError('Base archive is damaged')
 files={name:z.read(name) for name in z.namelist() if not name.endswith('/')}
new_names=['PipeInvertProfilePolylineCommands.cs','PipeInvertCommands.cs','PipeInvertDialog.cs','InvertProfileGeometry.cs','SewerPipeConnections.cs','PipeInvertProfileScope.cs','ShadedPdfCommands.cs','ShadedPdfDialog.cs','ShadedPdfPolicy.cs','August11ProductionCentreCommands.cs','AlignmentDriveCommands.cs','AlignmentDriveDialogs.cs','AlignmentDriveMath.cs','AlignmentDriveScene.cs','FeatureLineDensifyCommands.cs','FeatureLineDensifyGeometry.cs','FeatureLineIntervalPlanner.cs']
for name in new_names:files['COMMAND-UPDATES/'+name]=(source/name).read_bytes()
# Retain the newer main-branch paper fitting fix when applying the older kit.
files['COMMAND-UPDATES/PaperSpaceMediaFitCommands.cs']=(source/'PaperSpaceMediaFitCommands.cs').read_bytes()
# Preserve the kit's custom first six sewer steps while adding the three invert tools.
key='COMMAND-UPDATES/FinalSewerProductionCommands.cs';text=files[key].decode('utf-8-sig')
text=''.join(line for line in text.splitlines(keepends=True) if '"CE_DRAWPIPEINVERTS"' not in line)
for line in (source/'FinalSewerProductionCommands.cs').read_text().splitlines():
 if any('"'+cmd+'"' in line for cmd in ['CE_PIPEINVERTPROFILE','CE_UPDATEPIPEINVERTS','CE_SHADEDPDF','CE_ROADDRIVE']):
  cmd=line.split('", "')[1]
  if '"'+cmd+'"' not in text:
   marker='                new DisciplineWorkflowAction("CE-Update Existing Sewer Structure Intervals"'
   if marker not in text:raise RuntimeError('Sewer menu anchor missing')
   text=text.replace(marker,line+'\n'+marker,1)
  else:
   text=''.join(line+'\n' if ('new DisciplineWorkflowAction(' in old and '"'+cmd+'"' in old) else old for old in text.splitlines(keepends=True))
files[key]=text.encode()
for name in ['SewerNetworkDynamicSequenceManager.cs','UniversalDynamicRefreshCommands.cs']:
 key='COMMAND-UPDATES/'+name;text=files[key].decode('utf-8-sig')
 text=text.replace('if (SewerStructureIntervalUpdateCommands.Editing) return;','if (SewerStructureIntervalUpdateCommands.Editing || PipeInvertCommands.Editing) return;')
 files[key]=text.encode()
key='APPLY-CE-TOOLS-UPDATE.py';text=files[key].decode('utf-8-sig')
# Replace the prior generated integration block instead of stacking old menus.
text=re.sub(r'    # Integrate invert tools without replacing the full ribbon owner\.\n.*?(?=    update\(path, text\)\n\n    path = root /)', '', text, flags=re.S)
text=''.join(line for line in text.splitlines(keepends=True) if not (line.lstrip().startswith('command_files +=') and 'PipeInvert' in line))
marker="    for filename in command_files:\n        supplied = payload / filename"
if marker not in text:raise RuntimeError('Payload installation anchor missing')
text=text.replace(marker,'    command_files += '+repr(tuple(new_names))+'\n'+marker,1)
# Targeted ribbon insertion keeps newer/full PluginEntry source intact.
marker="    update(path, text)\n\n    path = root / 'scripts' / 'Validate-RefreshAll.py'"
lines=[line for line in (source/'PluginEntry.cs').read_text().splitlines() if 'Cmd(' in line and any('"'+c+' "' in line for c in ['CE_PIPEINVERTPROFILE','CE_UPDATEPIPEINVERTS','CE_SHADEDPDF','CE_ROADDRIVE'])]
block='''    # Integrate invert tools without replacing the full ribbon owner.
    text = ''.join(line for line in text.splitlines(keepends=True) if '"CE_DRAWPIPEINVERTS "' not in line)
    if 'AlignmentDriveCommands.Initialize();' not in text:
        text = text.replace('            DynamicRefreshContextMenu.Attach();', '            DynamicRefreshContextMenu.Attach();\\n            AlignmentDriveCommands.Initialize();', 1)
    if 'AlignmentDriveCommands.Terminate();' not in text:
        text = text.replace('            DynamicRefreshContextMenu.Detach();', '            AlignmentDriveCommands.Terminate();\\n            DynamicRefreshContextMenu.Detach();', 1)
    for command_line in REPLACEMENT_LINES:
        command = command_line.split(', ')[1]
        if command in text: continue
        anchors = ('                        Cmd("Draw Sewer Networks - Multiple Profile Views",',
                   '                        Cmd("Production Tools",')
        anchor = next((value for value in anchors if value in text), None)
        if anchor is None: raise ValueError('Production ribbon anchor missing for invert tools')
        text = text.replace(anchor, command_line + '\\n' + anchor, 1)
'''.replace('REPLACEMENT_LINES',repr(lines))
validator_name='Validate-October27CircleCentresAndFeatureLineIntervals.py'
files['SCRIPT-UPDATES/'+validator_name]=(repo/'scripts'/validator_name).read_bytes()
block += "    update(root / 'scripts' / "+repr(validator_name)+", (Path(__file__).resolve().parent / 'SCRIPT-UPDATES' / "+repr(validator_name)+").read_text(encoding='utf-8-sig'))\n"
if marker not in text:raise RuntimeError('Ribbon integration anchor missing')
text=text.replace(marker,block+marker,1);ast.parse(text);files[key]=text.encode()
original=a.original_upload.read_bytes();files['UPLOADED-REVISIONS/2026-12-04/PipeInvertProfilePolylineCommands.cs']=original
readme='''7 DECEMBER 2026 — FEATURE-LINE PI INTERVAL FIX

CE_DENSIFYFEATURELINES now uses explicit horizontal arc chainage and typed
PI-point detection. Elevation-only points at requested PI grid positions are
promoted at their original XYZ instead of silently skipped. Supports drawing
unit conversion and verifies native points, relative elevations and arc bulges
before committing. Existing off-grid points remain; the last remainder may be
shorter. Native Civil 3D validation on the affected drawing is still required.
See docs/FEATURE-LINE-PI-INTERVALS.md in the complete source.

7 DECEMBER 2026 — ACTUAL-DESIGN REALISTIC DRIVE

CE_ROADDRIVE opens an alignment-based drive in the actual Civil 3D model.
Select an alignment and use CE Tools > Drive - CE Realistic on its shortcut
menu, or enter CE_ROADDRIVE. Includes real design profile/surface selection,
lane offset, driver/bonnet/passenger/truck/chase/side/aerial cameras, height,
pan/orbit/zoom, playback/speed/reverse/scrubbing and Day/Night with Town, City,
Rural town, Informal, Industrial, Residential and Highway settings. Optional
context and vehicle graphics are temporary and are removed on closing.
No generic road replaces design geometry. Native rendering/performance testing
is still required. See docs/ALIGNMENT-REALISTIC-DRIVE.md in the full source.

7 DECEMBER 2026 — CONCEPTUAL / REALISTIC PDF

CE_SHADEDPDF sets Conceptual or Realistic on model viewports in checked layouts
and optionally exports one PDF per layout. Includes layout tick boxes, Select
all/Clear all, PDF PC3 choice, 150/300/600 DPI, output-folder Browse and colour
plot-style control. Uncheck PDF export to update the layout display only.
Existing paper dimensions/orientation and viewport scales/positions are kept.
Existing PDFs are protected by numbered filenames. Native DWG/PDF validation
is still required. See docs/SHADED-LAYOUT-PDF.md in the complete source.

6 DECEMBER 2026 — PIPE INVERT PROFILE LONG-SECTION FIX

CE_PIPEINVERTPROFILE draws individual green pipe invert polylines and red
vertical drop connectors at structure centres, on CE-PIPE-INVERT-PROFILE
by default. The command uses the shared CE Tools light/dark popup, DPI-aware
layout, checked profile-view selector (Select all/Clear all/Done), part scope,
layer dropdown and drawing-pick buttons. Mixed pipe/structure/label selections
are recognized; unrelated objects are ignored. Layer and scope are remembered
for the next use. CE_UPDATEPIPEINVERTS remains. CE_DRAWPIPEINVERTS is removed.

Long-section matching now uses the pipe's actual displayed profile views;
a different or missing reference alignment no longer hides displayed pipes.
Reference alignment is a fallback only when display membership is unavailable.
Selected structures include their directly connected pipes, without recursively
selecting the network. Free pipe ends use their own XY when no structure exists.
Each checked view reports matching pipes, output and projection failures.
Failed native point conversions are reported instead of creating zero/invalid
coordinates. A no-output run shows an explanation and leaves no new layer.

The supplied endpoint invert math, green segments and red vertical drops are
retained. The exact original upload remains under UPLOADED-REVISIONS.

This is a SOURCE UPDATE KIT, not a compiled DLL or installer. Apply it to the
complete CE Tools source repository, then rebuild/install and restart Civil 3D:
  py -3 APPLY-CE-TOOLS-UPDATE.py "C:\\path\\to\\CE-tools-main" --dry-run
  py -3 APPLY-CE-TOOLS-UPDATE.py "C:\\path\\to\\CE-tools-main"

The previous kit contents and custom sewer production sequence are retained.
New/shared command source compiles against Civil 3D 2024 reference assemblies.
Native Civil 3D drawing validation is still needed.
'''
files['READ-ME-2026-12-04.md']=readme.encode();files['README-FIRST.txt']=readme.encode()+b'\n--- PREVIOUS KIT NOTES ---\n'+files['README-FIRST.txt']
files['CHANGELOG.txt']=readme.encode()+b'\n'+files.get('CHANGELOG.txt',b'')
manifest=json.loads(files['MANIFEST.json']);manifest['command_update_date']='2026-12-07';manifest['github_base_commit']=subprocess.check_output(['git','rev-parse','HEAD'],cwd=repo,text=True).strip()
manifest['source_validation']='Shaded PDF: AutoCAD 2024 API compile, paper/name policy and Windows popup regressions. Shared invert commands: Civil 3D 2024 API compile, geometry and Windows popup regressions. Native Civil 3D drawing testing pending.'
manifest['original_pipe_invert_upload_sha256']=hashlib.sha256(original).hexdigest()
updates={x['target']:x for x in manifest['command_updates']}
for name in new_names:
 target='src/CE.Tools.Civil3D/'+name
 updates[target]={'upload':name,'target':target,'sha256':hashlib.sha256(files['COMMAND-UPDATES/'+name]).hexdigest()}
for record in updates.values():
 key='COMMAND-UPDATES/'+pathlib.PurePosixPath(record['target']).name
 if key in files:record['sha256']=hashlib.sha256(files[key]).hexdigest()
manifest['command_updates']=list(updates.values());files['MANIFEST.json']=(json.dumps(manifest,indent=2)+'\n').encode()
files.pop('SHA256-2026-12-04.json',None)
files['SHA256-2026-12-04.json']=(json.dumps({name:hashlib.sha256(data).hexdigest() for name,data in sorted(files.items())},indent=2)+'\n').encode()
a.output.parent.mkdir(parents=True,exist_ok=True)
with zipfile.ZipFile(a.output,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
 for name,data in sorted(files.items()):
  info=zipfile.ZipInfo(name,date_time=(2026,12,4,0,0,0));info.compress_type=zipfile.ZIP_DEFLATED;info.external_attr=0o100644<<16;z.writestr(info,data)
with zipfile.ZipFile(a.output) as z:
 if z.testzip():raise RuntimeError('Output archive CRC failure')
print(f'Validated source kit: {a.output.resolve()} ({a.output.stat().st_size} bytes; {len(files)} files)')
