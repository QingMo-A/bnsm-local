"""Run current native UI/regressions sequentially after the complete player build."""
import hashlib,json,pathlib,subprocess,time,sys
ROOT=pathlib.Path(__file__).resolve().parents[1]
build=ROOT/'Verification/cosmetic-skin-windows-build.log';until=time.monotonic()+1200
while 'Application will terminate with return code' not in build.read_text('utf-8-sig',errors='replace'):
    if time.monotonic()>until:raise RuntimeError('Windows build timed out')
    time.sleep(2)
assert 'return code 0' in build.read_text('utf-8-sig',errors='replace')
checks=[]
reusable={}
if '--resume' in sys.argv:
    with (ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal_Data/Managed/Assembly-CSharp.dll').open('rb') as stream:current=hashlib.file_digest(stream,'sha256').hexdigest()
    for name,report in [('cosmetic','cosmetic-skin-native-latest.json'),('skin-shop','skin-shop-native-latest.json'),('overview','equipment-overview-native-latest.json'),('viewport','viewport-latest.json')]:
        value=json.loads((ROOT/'Verification'/report).read_text('utf-8-sig'))
        if value['passed'] and value['clientAssemblySha256']==current:reusable[name]=True
for name,args in [
    ('cosmetic',['Verification/verify_cosmetic_skin_native.py']),
    ('skin-shop',['Verification/verify_skin_shop_native.py']),
    ('overview',['Verification/verify_equipment_overview_native.py']),
    ('viewport',['Verification/verify_viewport_native.py','cosmetic']),
    ('cards',['Verification/verify_native_cards.py']),
    ('document',['Verification/verify_document_ui.py','--final']),
    ('native',['Verification/verify_windows_full_native.py']),
    ('host',['Verification/verify_windows_full_host.py']),
    ('launcher',['Verification/verify_windows_launcher_latest.py']),
    ('water-note',['Verification/verify_water_note_native.py']),
    ('external',['Verification/verify_server_connection.py'])]:
    code=0
    if name not in reusable:
        with (ROOT/f'Verification/cosmetic-skin-check-{name}.log').open('wb') as stream:
            run=subprocess.run(['python',*args],cwd=ROOT,stdout=stream,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            code=run.returncode
    checks.append(dict(name=name,exitCode=code))
    (ROOT/'Verification/cosmetic-skin-release-checks.json').write_text(json.dumps(dict(checks=checks,passed=len(checks)==11 and all(c['exitCode']==0 for c in checks)),indent=2),'utf-8')
    print(name+': '+('PASS' if code==0 else 'FAIL'),flush=True)
    if code:raise SystemExit(code)
