from pathlib import Path
from zipfile import ZipFile
import hashlib,json,shutil

root=Path(__file__).resolve().parents[2]
project=Path('C:/BnsmModernBuildCache/InProcessProbe/UnityProject')
assets=project/'Assets';plugins=assets/'Plugins/Server';plugins.mkdir(parents=True,exist_ok=True)
for item in (root/'Research/AndroidInProcess/UnityProbeAssets').rglob('*'):
    if item.is_file():target=assets/item.relative_to(root/'Research/AndroidInProcess/UnityProbeAssets');target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(item,target)
build=root/'Research/AndroidInProcess/Compatibility/bin/Release/netstandard2.1'
libraries=[build/name for name in ['Bnsm.ServerCore.UnityResearch.dll','Bnsm.ServerGameModel.dll','Bnsm.ServerLegacyEngine.dll','protobuf-net.dll']]
manifest=json.loads((root/'Research/AndroidInProcess/Compatibility/obj/project.assets.json').read_text())
for package,values in manifest['targets']['netstandard2.1'].items():
    for relative in values.get('runtime',{}):
        if relative.endswith('.dll'):libraries.append(Path.home()/'.nuget/packages'/manifest['libraries'][package]['path']/relative)
libraries+=[root/'Project/Assets/Plugins'/name for name in ['Live2DUnity.dll','Ionic.Zlib.CF.dll','MoonSharp.Interpreter.dll']]
for item in libraries:
    target=plugins/item.name;shutil.copyfile(item,target)
    explicit=0 if item.name=='Bnsm.ServerCore.UnityResearch.dll' else 1
    guid=hashlib.sha256(item.name.encode()).hexdigest()[:32]
    Path(str(target)+'.meta').write_text(f'''fileFormatVersion: 2
guid: {guid}
PluginImporter:
  externalObjects: {{}}
  serializedVersion: 2
  iconMap: {{}}
  executionOrder: {{}}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: {explicit}
  validateReferences: 0
  platformData:
  - first:
      Any:
    second:
      enabled: 1
      settings: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
''','utf-8')
shutil.copyfile(root/'Research/AndroidInProcess/Compatibility/obj/Isolated/link.xml',assets/'link.xml')
for name in ['CryptTool.cs','FLOAT.cs','DOUBLE.cs']:shutil.copyfile(root/'Project/Assets/Scripts/Assembly-CSharp/BscTable'/name,assets/name)
(assets/'StreamingAssets').mkdir(exist_ok=True)
with ZipFile(root/'Builds/PhoneServer/apk/local.bnsm.serverhost-Signed.apk') as apk:(assets/'StreamingAssets/server-content.zip').write_bytes(apk.read('assets/server-content.zip'))
(project/'Packages').mkdir(exist_ok=True)
(project/'Packages/manifest.json').write_text(json.dumps({'dependencies':{'com.unity.modules.androidjni':'1.0.0','com.unity.modules.unitywebrequest':'1.0.0','com.unity.modules.jsonserialize':'1.0.0'}}),'utf-8')
(project/'ProjectSettings').mkdir(exist_ok=True)
(project/'ProjectSettings/ProjectVersion.txt').write_text('m_EditorVersion: 6000.3.27f1\n','utf-8')
print(json.dumps(dict(project=str(project),libraries=[x.name for x in libraries],serverContentBytes=(assets/'StreamingAssets/server-content.zip').stat().st_size)))
