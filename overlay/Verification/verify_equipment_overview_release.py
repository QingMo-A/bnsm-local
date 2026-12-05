"""Run native clients sequentially; the Windows game is single-instance."""
import datetime, json, pathlib, subprocess, time
ROOT=pathlib.Path(__file__).resolve().parents[1]
log=ROOT/'Verification/equipment-overview-windows-build.log'
until=time.monotonic()+900
while 'Application will terminate with return code' not in log.read_text('utf-8-sig',errors='replace'):
    if time.monotonic()>until: raise RuntimeError('Windows build timed out')
    time.sleep(2)
assert 'return code 0' in log.read_text('utf-8-sig',errors='replace')
checks=[]
for name,args in [
    ('overview',['Verification/verify_equipment_overview_native.py']),
    ('viewport',['Verification/verify_viewport_native.py','equipment-overview']),
    ('cards',['Verification/verify_native_cards.py']),
    ('document',['Verification/verify_document_ui.py','--final']),
    ('native',['Verification/verify_windows_full_native.py']),
    ('host',['Verification/verify_windows_full_host.py']),
    ('launcher',['Verification/verify_windows_launcher_latest.py']),
    ('water-note',['Verification/verify_water_note_native.py'])]:
    with (ROOT/f'Verification/equipment-overview-check-{name}.log').open('wb') as stream:
        run=subprocess.run(['python',*args],cwd=ROOT,stdout=stream,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    checks.append(dict(name=name,exitCode=run.returncode))
    (ROOT/'Verification/equipment-overview-release-checks.json').write_text(json.dumps(dict(checks=checks,passed=run.returncode==0 and len(checks)==8),indent=2),'utf-8')
    print(name+': '+('PASS' if run.returncode==0 else 'FAIL'),flush=True)
    if run.returncode: raise SystemExit(run.returncode)
