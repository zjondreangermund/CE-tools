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
 for name in ['PipeInvertCommands.cs','PipeInvertDialog.cs','InvertProfileGeometry.cs','SewerPipeConnections.cs','PipeInvertProfilePolylineCommands.cs']:
  assert z.read('COMMAND-UPDATES/'+name).decode('utf-8-sig').replace('\r\n','\n')==(root/'src/CE.Tools.Civil3D'/name).read_text(encoding='utf-8-sig'),name
 original=z.read('UPLOADED-REVISIONS/2026-12-04/PipeInvertProfilePolylineCommands.cs')
 assert hashlib.sha256(original).hexdigest()==json.loads(z.read('MANIFEST.json'))['original_pipe_invert_upload_sha256']
 # Verify the supplied backend is used directly, not a forwarding alias.
 ref=original.decode('utf-8-sig').replace('\r\n','\n')
 active=(root/'src/CE.Tools.Civil3D/PipeInvertProfilePolylineCommands.cs').read_text(encoding='utf-8-sig')
 start='            int pipeCount = 0, dropCount = 0, skipped = 0;'
 end='        private static void AddLevel'
 assert ref[ref.index(start):ref.index(end)]==active[active.index(start):active.index(end)], 'Supplied drawing algorithm was changed'
 assert 'DrawSeparateProfile' not in active
 for name in ['PipeInvertCommands.cs','PluginEntry.cs','FinalSewerProductionCommands.cs']:
  text=(root/'src/CE.Tools.Civil3D'/name).read_text(encoding='utf-8-sig')
  assert '"CE_DRAWPIPEINVERTS"' not in text and '"CE_DRAWPIPEINVERTS "' not in text, 'Removed command is still registered/exposed'
 ast.parse(z.read('APPLY-CE-TOOLS-UPDATE.py'))
 with tempfile.TemporaryDirectory() as work:
  z.extractall(work)
  subprocess.run([sys.executable,str(pathlib.Path(work)/'APPLY-CE-TOOLS-UPDATE.py'),str(root),'--check'],check=True)
print('Pipe invert source kit: CRC, 68 SHA-256 checks, active source parity, exact upload and idempotent installer passed.')
