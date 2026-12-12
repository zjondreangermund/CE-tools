#!/usr/bin/env python3
"""Refresh existing kit's source payload before verification and CI artifact upload."""
import hashlib,json,pathlib,zipfile
root=pathlib.Path(__file__).resolve().parents[1]
archive=root/'downloads/CE-Tools-Production-Sewer-Refresh-Menu-UPDATED.zip'
with zipfile.ZipFile(archive) as z:
    files={n:z.read(n) for n in z.namelist() if not n.endswith('/')}
names=['PipeInvertCommands.cs','PipeInvertDialog.cs','InvertProfileGeometry.cs','ProfileViewBatchCommands.cs','UniversalDynamicRefreshCommands.cs']
manifest=json.loads(files['MANIFEST.json'])
updates={x['target']:x for x in manifest['command_updates']}
for name in names:
    target='src/CE.Tools.Civil3D/'+name
    data=(root/target).read_bytes()
    files['COMMAND-UPDATES/'+name]=data
    updates[target]={'upload':name,'target':target,'sha256':hashlib.sha256(data).hexdigest()}
manifest['command_updates']=list(updates.values())
manifest['command_update_date']='2026-12-12'
manifest['source_validation']='Source update; native Civil 3D testing pending.'
files['MANIFEST.json']=(json.dumps(manifest,indent=2)+'\n').encode()
key='APPLY-CE-TOOLS-UPDATE.py'
installer=files[key].decode('utf-8-sig')
marker='    for filename in command_files:\n        supplied = payload / filename'
assert marker in installer
if "'ProfileViewBatchCommands.cs'" not in installer:
    installer=installer.replace(marker,"    command_files += ('ProfileViewBatchCommands.cs',)\n"+marker,1)
files[key]=installer.encode()
note=b'12 DECEMBER 2026: Fit pipe ends at target kinks with deviation review; profile length sorting. Native testing pending.\n'
if not files['README-FIRST.txt'].startswith(note): files['README-FIRST.txt']=note+files['README-FIRST.txt']
files.pop('SHA256-2026-12-04.json',None)
files['SHA256-2026-12-04.json']=(json.dumps({n:hashlib.sha256(v).hexdigest() for n,v in sorted(files.items())},indent=2)+'\n').encode()
with zipfile.ZipFile(archive,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for n,v in sorted(files.items()): z.writestr(n,v)
