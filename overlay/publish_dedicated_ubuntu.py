"""Cross-publish a self-contained Ubuntu host against the released client content."""
from pathlib import Path
import argparse,hashlib,json,re,shutil,subprocess,zipfile
ROOT=Path(__file__).resolve().parent
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--rid',choices=('linux-x64','linux-arm64'),default='linux-x64')
parser.add_argument('--current-client',action='store_true',help='Use the current Windows and Android client release for a separate deployment')
parser.add_argument('--staging-root',type=Path,help='Place intermediate files and the Linux stage in this directory')
options=parser.parse_args()
if options.current_client and options.staging_root is None:
    parser.error('--current-client requires a separate --staging-root')
arch=options.rid.removeprefix('linux-')
staging_root=options.staging_root.resolve() if options.staging_root else ROOT/'Builds/.staging'
stage=staging_root/('UbuntuServer-'+arch)
work=staging_root/('UbuntuBuild-'+arch)
assert not stage.exists(),'Use an empty staging directory: '+str(stage)
work.mkdir(parents=True,exist_ok=True)
index=json.loads((ROOT/'Builds/latest-artifacts.json').read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
if options.current_client:
    basis=index['windows']
    archive_hash=basis['archiveSha256']
    data_prefix='BnsmLocal-Windows-x64/LocalServer/data/'
else:
    basis=index['windowsDedicated']
    archive_hash=basis['sha256']
    data_prefix='BnsmDedicatedServer-Windows-x64/LocalServer/data/'
assert sha(basis['archive'])==archive_hash
ps=shutil.which('pwsh')
assert ps,'PowerShell 7 is required for the Windows-side content extraction.'
extract=[ps,'-NoProfile','-File',str(ROOT/'Verification/extract_dedicated_ubuntu_content.ps1'),'-Destination',str(work/'content')]
if options.current_client:
    extraction=subprocess.check_output([*extract,'-ReportRulesRevision'],cwd=ROOT,creationflags=subprocess.CREATE_NO_WINDOW,text=True)
    match=re.search(r'^RulesRevision=(\d+)$',extraction,re.MULTILINE)
    assert match,extraction
    revision=int(match.group(1))
    source=(ROOT/'Project/Assets/Scripts/Assembly-CSharp/LocalContentHandshake.cs').read_text('utf-8-sig')
    assert f'RulesRevision = {revision};' in source,'The server source differs from the released client rules'
else:
    subprocess.run(extract,cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    revision=basis['clientContentRevision']
stage.mkdir()
subprocess.run(['dotnet','publish',str(ROOT/'ServerBuildSource/WindowsHost/Bnsm.WindowsHost.csproj'),'-c','Release','-r',options.rid,'--self-contained','true','--artifacts-path',str(work/'dotnet'),'-p:DebugType=None',f'-p:BnsmReleaseContentDirectory={work}/content','-o',str(stage/'Server')],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
assert (stage/'Server/Bnsm.LocalServer').read_bytes()[:4]==b'\x7fELF'
data=stage/'LocalServer/data';data.mkdir(parents=True)
with zipfile.ZipFile(basis['archive']) as package:
    for name in package.namelist():
        if name.startswith(data_prefix) and not name.endswith('/'):
            relative=Path(name.removeprefix(data_prefix));assert not relative.is_absolute() and '..' not in relative.parts
            destination=data/relative;destination.parent.mkdir(parents=True,exist_ok=True);destination.write_bytes(package.read(name))
assert (data/'packet-keys.json').is_file(), 'Release content is missing from the archive'
for source in (ROOT/'ServerBuildSource/WindowsHost/Ubuntu').iterdir():
    if source.is_file():
        (stage/source.name).write_bytes(source.read_bytes().replace(b'\r\n',b'\n'))
release=dict(product='BnsmDedicatedServer',target='Ubuntu',rid=options.rid,architecture=arch,clientVersion=basis['version'],rulesRevision=revision,
    selfContained=True,defaultBots=0,pvpBots=False,serverCoreSha256=sha(stage/'Server/Bnsm.ServerCore.dll'),hostAssemblySha256=sha(stage/'Server/Bnsm.LocalServer.dll'),
    sourceWindowsCoreSha256=index['windows']['serverCoreSha256'],sourceEmbeddedCoreSha256=index['integratedTrial']['embeddedCoreSha256'],
    content={p.relative_to(data).as_posix():sha(p) for p in sorted(data.rglob('*')) if p.is_file()})
(stage/'release.json').write_text(json.dumps(release,ensure_ascii=False,indent=2),'utf8')
print('Ubuntu stage ready: '+str(stage),flush=True)
