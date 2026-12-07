#!/usr/bin/env python3
"""Verify the downloadable source kit's payload, checksums and safe installer."""
import ast,hashlib,json,pathlib,subprocess,sys,tempfile,zipfile
root=pathlib.Path(__file__).resolve().parents[1]
p=root/'downloads/CE-Tools-Production-Sewer-Refresh-Menu-UPDATED.zip'
with zipfile.ZipFile(p) as z:
 assert z.testzip() is None
 assert len(z.namelist())==len(set(z.namelist()))
 for name in z.namelist():
  path=pathlib.PurePosixPath(name)
  assert not path.is_absolute() and '..' not in path.parts
 hashes=json.loads(z.read('SHA256-2026-12-04.json'))
 for name,expected in hashes.items():assert hashlib.sha256(z.read(name)).hexdigest()==expected,name
 for name in ['PipeInvertCommands.cs','PipeInvertDialog.cs','InvertProfileGeometry.cs','SewerPipeConnections.cs','PipeInvertProfilePolylineCommands.cs','PipeInvertProfileScope.cs','ShadedPdfCommands.cs','ShadedPdfDialog.cs','ShadedPdfPolicy.cs','August11ProductionCentreCommands.cs','AlignmentDriveCommands.cs','AlignmentDriveDialogs.cs','AlignmentDriveMath.cs','AlignmentDriveScene.cs','FeatureLineDensifyCommands.cs','FeatureLineDensifyGeometry.cs','FeatureLineIntervalPlanner.cs']:
  assert z.read('COMMAND-UPDATES/'+name).decode('utf-8-sig').replace('\r\n','\n')==(root/'src/CE.Tools.Civil3D'/name).read_text(encoding='utf-8-sig'),name
 assert z.read('SCRIPT-UPDATES/Validate-October27CircleCentresAndFeatureLineIntervals.py').decode('utf-8-sig').replace('\r\n','\n')==(root/'scripts/Validate-October27CircleCentresAndFeatureLineIntervals.py').read_text(encoding='utf-8-sig')
 original=z.read('UPLOADED-REVISIONS/2026-12-04/PipeInvertProfilePolylineCommands.cs')
 assert hashlib.sha256(original).hexdigest()==json.loads(z.read('MANIFEST.json'))['original_pipe_invert_upload_sha256']
 # Keep the supplied invert/output semantics while allowing eligibility fixes.
 active=(root/'src/CE.Tools.Civil3D/PipeInvertProfilePolylineCommands.cs').read_text(encoding='utf-8-sig')
 for fragment in ['pipe.StartPoint.Z - pipe.InnerHeight * 0.5',
                  'pipe.EndPoint.Z - pipe.InnerHeight * 0.5',
                  'pline.ColorIndex = 3;', 'drop.ColorIndex = 1;',
                  'AddLevel(structureLevels, pipe.StartStructureId, startInvert)',
                  'AddLevel(structureLevels, pipe.EndStructureId, endInvert)',
                  'levels[0], lower = levels[levels.Count - 1]',
                  'new Point2d(xt, yt)', 'new Point2d(xb, yb)']:
  assert fragment in active, 'Supplied invert/output semantics missing: '+fragment
 assert 'PipeInvertProfileScope.MatchesView' in active
 assert 'PipeInvertProfileScope.ResolvePipes' in active
 assert 'GetProfileViewsDisplayingMe' in active
 assert 'DrawSeparateProfile' not in active
 for name in ['PipeInvertCommands.cs','PluginEntry.cs','FinalSewerProductionCommands.cs']:
  text=(root/'src/CE.Tools.Civil3D'/name).read_text(encoding='utf-8-sig')
  assert '"CE_DRAWPIPEINVERTS"' not in text and '"CE_DRAWPIPEINVERTS "' not in text, 'Removed command is still registered/exposed'
 ast.parse(z.read('APPLY-CE-TOOLS-UPDATE.py'))
 with tempfile.TemporaryDirectory() as work:
  z.extractall(work)
  subprocess.run([sys.executable,str(pathlib.Path(work)/'APPLY-CE-TOOLS-UPDATE.py'),str(root),'--check'],check=True)
print(f'Pipe invert source kit: CRC, {len(hashes)} SHA-256 checks, active source parity, original upload and idempotent installer passed.')
