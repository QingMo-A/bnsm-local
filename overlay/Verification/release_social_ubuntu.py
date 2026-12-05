"""Build and validate the Linux counterpart after the matching clients publish."""
from pathlib import Path
import hashlib,json,subprocess,time,shlex,re,shutil
from ubuntu_package import archive
from ubuntu_vm import ssh,WORK

ROOT=Path(__file__).resolve().parents[1]
LOGS=ROOT/'Verification/social-release'

def run(name,args):
    with (LOGS/(name+'.log')).open('wb') as log:
        r=subprocess.run(['python',*args],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT)
    print(name,r.returncode,flush=True)
    assert r.returncode==0,LOGS/(name+'.log')

def main():
    assert json.loads((ROOT/'Verification/social-release-publication.json').read_text())['version']=='1.105.0'
    stage=ROOT/'Builds/.staging/UbuntuServer-x64'
    if stage.exists():
        release=json.loads((stage/'release.json').read_text())
        assert release['clientVersion']=='1.105.0' and release['rulesRevision']==15
        for relative,want in release['content'].items():
            with (stage/'LocalServer/data'/relative).open('rb') as stream:assert hashlib.file_digest(stream,'sha256').hexdigest()==want
        with (stage/'Server/Bnsm.ServerCore.dll').open('rb') as stream:assert hashlib.file_digest(stream,'sha256').hexdigest()==release['serverCoreSha256']
    else:run('ubuntu-build',['publish_dedicated_ubuntu.py'])
    state=json.loads((WORK/'vm-state.json').read_text())
    assert state.get('ready') and not state.get('stopped'),'Disposable Ubuntu VM is not ready'
    provision=ssh('cloud-init status --format json',capture_output=True,timeout=60)
    assert provision.returncode in (0,2),provision.stderr
    status=json.loads(provision.stdout)
    assert status['status']=='done' and not status['errors'],status
    for phase in ('init','init-local','modules-config','modules-final'):
        assert not status[phase]['errors'],status
    # The existing fixture completed before its empty vendor-data was given a
    # cloud-config header. Accept only that recorded harmless vendor warning.
    assert all('Unhandled non-multipart' in message and '{}' in message for messages in status.get('recoverable_errors',{}).values() for message in messages),status
    (LOGS/'ubuntu-provisioning-status.json').write_text(json.dumps(status,indent=2),'utf8')
    with (LOGS/'ubuntu-dependencies.log').open('wb') as log:
        r=ssh('dpkg-query -W -f=\'${Status}\\n\' libicu74 libgssapi-krb5-2 2>/dev/null | grep -c "install ok installed" | grep -qx 2 || (sudo apt-get update -qq && sudo env DEBIAN_FRONTEND=noninteractive apt-get install -y -qq libicu74 libgssapi-krb5-2)',stdout=log,stderr=subprocess.STDOUT,timeout=600)
    assert r.returncode==0,LOGS/'ubuntu-dependencies.log'
    payload=ROOT/'Builds/.staging/UbuntuBuild-x64/native-test.tar.gz'
    if not payload.exists():archive(stage,payload,'BnsmDedicatedServer-Ubuntu-x64')
    dest='/home/bnsmtest/Server Test'
    # Use the fixture's loopback-only seed HTTP server for bulk runtime bytes.
    # Software-emulated SSH encryption is very slow; SSH still executes and
    # authenticates every control/verification command.
    port=int(re.search(r'http://10\.0\.2\.2:(\d+)/',status['detail'])[1])
    shutil.copyfile(payload,WORK/'seed/native-test.tar.gz')
    url=f'http://10.0.2.2:{port}/native-test.tar.gz'
    download='import urllib.request;urllib.request.urlretrieve('+repr(url)+',"/tmp/bnsm-native-test.tar.gz")'
    command='test ! -e '+shlex.quote(dest+'/ServerData')+' && python3 -c '+shlex.quote(download)+' && mkdir -p '+shlex.quote(dest)+' && tar -xzf /tmp/bnsm-native-test.tar.gz --strip-components=1 -C '+shlex.quote(dest)
    r=ssh(command,capture_output=True,timeout=600)
    assert r.returncode==0,(r.stdout,r.stderr)
    run('ubuntu-native',['Verification/verify_dedicated_ubuntu.py'])
    run('ubuntu-deployment',['Verification/verify_ubuntu_deployment.py'])
    run('ubuntu-migration',['Verification/verify_ubuntu_migration.py'])
    run('ubuntu-publication',['finalize_dedicated_ubuntu.py'])
    run('ubuntu-stop',['Verification/ubuntu_vm.py','stop'])
    deadline=time.monotonic()+60
    while not json.loads((WORK/'vm-state.json').read_text()).get('stopped'):
        assert time.monotonic()<deadline,'Ubuntu shutdown timed out'
        time.sleep(1)
    print('Ubuntu 1.105.0 validated, published and fixture stopped.',flush=True)

if __name__=='__main__':main()
