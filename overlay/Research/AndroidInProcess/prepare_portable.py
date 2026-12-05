"""Generate API-only compatibility inputs; never edit the authoritative business files."""
from pathlib import Path
import hashlib,json
root=Path(__file__).resolve().parents[2]
destination=Path(__file__).resolve().parent/'Compatibility/obj/PortableSources'
destination.mkdir(parents=True,exist_ok=True)
files=[p for p in (root/'ServerBuildSource/LocalServer').glob('*.cs') if p.name not in ['Program.cs','DebugApi.cs','TableExtractor.cs'] and not p.stem.endswith(('Test','Audit'))]
files+=list((root/'ServerBuildSource/ServerCore').glob('*.cs'))
transforms={
 'System.Security.Cryptography.SHA256.HashData(':'Bnsm.UnityCompat.Api.Sha256(',
 'SHA256.HashData(':'Bnsm.UnityCompat.Api.Sha256(',
 'Convert.ToHexString(':'Bnsm.UnityCompat.Api.ToHexString(',
 'RandomNumberGenerator.GetHexString(':'Bnsm.UnityCompat.Api.GetHexString(',
 'Random.Shared':'Bnsm.UnityCompat.Api.Random',
 'Environment.ProcessId':'System.Diagnostics.Process.GetCurrentProcess().Id',
 'Enum.GetValues<':'Bnsm.UnityCompat.Api.EnumValues<',
 'Enum.IsDefined(':'Bnsm.UnityCompat.Api.EnumDefined(',
 'File.Move(':'Bnsm.UnityCompat.Api.Move(',
 'new ZLibStream(':'new Bnsm.UnityCompat.CheckedZLibStream(',
}
manifest=[]
for p in files:
    raw=p.read_bytes();text=raw.decode('utf-8-sig');counts={}
    for old,new in transforms.items():
        count=text.count(old)
        if count:counts[old]=count;text=text.replace(old,new)
    target=destination/p.name;target.write_text(text,encoding='utf-8')
    manifest.append(dict(source=str(p.relative_to(root)),sha256=hashlib.sha256(raw).hexdigest(),apiChanges=counts))
(destination/'sources.json').write_text(json.dumps(manifest,indent=2),'utf-8')
print(json.dumps(dict(files=len(files),apiReplacements=sum(sum(x['apiChanges'].values()) for x in manifest))))
