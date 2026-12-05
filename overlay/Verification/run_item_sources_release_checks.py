"""Verify native origin links and the existing inventory/collection pages in sequence."""
from pathlib import Path
import subprocess,json,time,hashlib
ROOT=Path(__file__).resolve().parents[1]
proof=ROOT/'Verification/item-sources-native-latest.json';deadline=time.monotonic()+900
current=hashlib.sha256((ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal_Data/Managed/Assembly-CSharp.dll').read_bytes()).hexdigest()
while not proof.exists() or not (data:=json.loads(proof.read_text('utf8'))).get('passed') or data['clientAssemblySha256']!=current:
    if time.monotonic()>deadline:raise RuntimeError('Native item-source gate did not pass')
    time.sleep(2)
checks=[]
for name,args in [('overview',['verify_equipment_overview_native.py']),('cards',['verify_native_cards.py']),('document',['verify_document_ui.py','--final']),('skin-shop',['verify_skin_shop_native.py']),('cosmetic',['verify_cosmetic_skin_native.py']),('native',['verify_windows_full_native.py']),('host',['verify_windows_full_host.py']),('launcher',['verify_windows_launcher_latest.py']),('water-note',['verify_water_note_native.py']),('external',['verify_server_connection.py']),('viewport',['verify_viewport_native.py','item-sources'])]:
    with (ROOT/f'Verification/item-sources-check-{name}.log').open('wb') as stream:
        result=subprocess.run(['python','Verification/'+args[0],*args[1:]],cwd=ROOT,stdout=stream,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    checks.append(dict(name=name,exitCode=result.returncode));print(name,result.returncode,flush=True)
    (ROOT/'Verification/item-sources-release-checks.json').write_text(json.dumps(dict(passed=len(checks)==11 and all(c['exitCode']==0 for c in checks),checks=checks),indent=2),'utf8')
    if result.returncode:raise SystemExit(result.returncode)
