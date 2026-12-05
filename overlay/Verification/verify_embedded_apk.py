"""Inspect the single-APK trial and bind it to its tested embedded input set."""
from pathlib import Path
import argparse,hashlib,json,re,struct,subprocess,zipfile,io
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
CACHED_APK=Path('C:/BnsmModernBuildCache/IntegratedAndroid/GradleExport/launcher/build/outputs/apk/release/launcher-release.apk')
APK=CACHED_APK if CACHED_APK.exists() else ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk'
TOOLS=Path('C:/Android/build-tools/36.0.0')
JAVA=Path('I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/java.exe')
OUT=ROOT/'Verification/android-integrated-phone'
parser=argparse.ArgumentParser()
parser.add_argument('--apk',type=Path)
parser.add_argument('--require-branding',action='store_true')
parser.add_argument('--require-login-branding',action='store_true')
parser.add_argument('--require-water-note',action='store_true')
parser.add_argument('--require-equipment-overview',action='store_true')
parser.add_argument('--require-cosmetic-skins',action='store_true')
parser.add_argument('--require-item-sources',action='store_true')
parser.add_argument('--require-shop-edges',action='store_true')
parser.add_argument('--require-export-performance',action='store_true')
parser.add_argument('--require-helper-costumes',action='store_true')
parser.add_argument('--require-adventure-drop',action='store_true')
parser.add_argument('--require-story',action='store_true')
parser.add_argument('--require-hong-forge',action='store_true')
parser.add_argument('--require-content-handshake',action='store_true')
parser.add_argument('--require-castle-raid-friends',action='store_true')
parser.add_argument('--require-universal-fragment-policy',action='store_true')
parser.add_argument('--require-shared-card-catalog',action='store_true')
parser.add_argument('--require-story-closed',action='store_true')
parser.add_argument('--require-chain-battle',action='store_true')
parser.add_argument('--require-qin-skin',action='store_true')
parser.add_argument('--require-qingmo',action='store_true')
parser.add_argument('--require-pvp-reserve-deaths',action='store_true')
parser.add_argument('--require-social-repair',action='store_true')
parser.add_argument('--require-fivefold',action='store_true')
parser.add_argument('--require-portrait-editor',action='store_true')
options=parser.parse_args()
if options.apk is not None:
    APK=options.apk.resolve()
    assert APK.is_file()
inputs=json.loads((ROOT/'Verification/android-embedded-inputs.json').read_text())
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def command(args):return subprocess.check_output(list(map(str,args)),stderr=subprocess.STDOUT).decode('utf-8',errors='replace')

native=[]
branding=False
with zipfile.ZipFile(APK) as apk:
    assert apk.testzip() is None
    names=apk.namelist()
    assert sorted({n.split('/')[1] for n in names if n.startswith('lib/') and n.endswith('.so')})==['arm64-v8a']
    assert not any('monodroid' in n or 'libcoreclr' in n for n in names)
    content=next(n for n in names if n=='assets/embedded-server.zip')
    assert hashlib.sha256(apk.read(content)).hexdigest()==inputs['contentSha256']
    metadata=apk.read(next(n for n in names if n.endswith('/global-metadata.dat')))
    if options.require_fivefold:
        assert all(marker in metadata for marker in [
            b'LocalFivefoldPanel', b'FinalFamilies', b'exhibitionFinalEnemy',
            b'LocalWorldWarReadyPart', b'fullCardStatus',
        ]), 'The APK is missing the hard trials or the world-war health sync'
    if options.require_qingmo:
        assert all(marker in metadata for marker in [b'LocalQingMoIdentity',b'LocalQingMoPortrait',b'PostSourceNotice',b'LocalBotLineup',b'RosterVersion'])
    if options.require_pvp_reserve_deaths:
        assert all(marker in metadata for marker in [b'LocalRankBattleWave',b'HasReviveTrigger',b'get_CardAssignment'])
    if options.require_qin_skin:
        assert all(name.encode() in metadata for name in ('LocalQinSkin','LocalQinCangyan','LocalQinCangyanCutout'))
        report=json.loads((ROOT/'Verification/compact-android.json').read_text(encoding='utf-8-sig'))
        packed={asset['path'] for asset in report['largest']}
        assert {'Assets/Resources/LocalQinSkin/LocalQinCangyan.png',
                'Assets/Resources/LocalQinSkin/LocalQinCangyanCutout.png'} <= packed
        bundle='assets/bin/Data/data.unity3d'
        exported=CACHED_APK.parents[5]/'unityLibrary/src/main'/bundle
        with apk.open(bundle) as release, exported.open('rb') as editor:
            assert hashlib.file_digest(release,'sha256').digest()==hashlib.file_digest(editor,'sha256').digest()
    assert b'AndroidBotSaveRecovery' in metadata,'Numeric recovery is missing from the compiled embedded core'
    assert b'ExportForSupport' in metadata,'Host-gated console snapshot capture is missing from the compiled core'
    if options.require_chain_battle:
        assert all(marker in metadata for marker in [b'HandleChainBattle',b'EndChainBattle',b'LocalChainBattleStartOk',b'LocalChainBattleEndRequest'])
    if options.require_castle_raid_friends:
        assert all(marker in metadata for marker in [b'CastleRaidBotDamage',b'LocalCastleRaidHelpRequest',b'OpenBotHelpPicker']), 'Castle raid bot assistance is missing from the compiled game or server'
    if options.require_universal_fragment_policy:
        assert all(marker in metadata for marker in [b'AllowsUniversalFragments',b'GetUsableUniversalFragments',b'OriginalFamiliesRequiringOwnFragments']), 'The per-family universal fragment policy is missing from the compiled game or server'
    if options.require_shared_card_catalog:
        assert all(marker in metadata for marker in [b'CardCatalog',b'FindExtensionForCard',b'TranscendenceRows']), 'The shared card registry is missing from the compiled game or server'
    if options.require_hong_forge:
        assert all(marker in metadata for marker in (b'LocalEquipmentForge', b'PreviewEquipmentForge', b'EquipmentCraftRequest'))
    if options.require_content_handshake:
        assert all(marker in metadata for marker in (b'LocalContentHandshake',b'SelectionHash',b'ContentVerified',b'VersionReport'))
    if options.require_story_closed:
        assert b'IsBlockedStage' in metadata and any('江湖篇章暂未开放。'.encode(encoding) in metadata
                                                   for encoding in ('utf-8', 'utf-16le'))
    if options.require_story:
        assert all(marker in metadata for marker in [b'LocalStoryChapter',b'LocalStoryMap',b'CloseForBattlePreview',b'SettleStory',b'LocalHongCard',b'STalentWeight',b'LocalCardRegistry',b'CardFacePath',b'FramedPortrait',b'GetCardBookIds',b'FindMarketPreview',b'LocalHongRelations',b'LocalHongEquipment',b'ApplyPortrait',b'CoverPortrait',b'ShowSelectedPortrait',b'CreateEnchantGroups',b'CreateExtraEnchantEffect',b'TranscendenceRows',b'TryShowHongRainPortrait',b'StoryProgress',b'SweepStory',b'AcknowledgeStoryIntro',b'introSeen'])
        resources = ROOT / 'Project/Assets/Resources'
        story_resources = apk.read(next(n for n in names if n.endswith('/Bnsm.EmbeddedServer.dll-resources.dat')))
        for name in ('LocalStoryCatalog.json', 'LocalContent/Hong.json', 'LocalContent/Profile.json'):
            assert name.encode() in story_resources and (resources / name).read_bytes() in story_resources, name
    if options.require_shop_edges:
        assert b'ArrangeShopArrow' in metadata and b'get_GoodsArea' in metadata,'Shared shop edge layout is missing from IL2CPP output'
    if options.require_export_performance:
        assert b'lastSupportExport' in metadata,'Host export timing capture is missing from IL2CPP output'
    if options.require_helper_costumes:
        assert all(name in metadata for name in [b'LocalHelperCostumeDefinition',b'LocalHelperCostumeTables',b'CraftHelperCostume',b'LoadModel']), 'Shared helper wardrobe or native crafting is missing from IL2CPP output'
    if options.require_adventure_drop:
        assert b'AdventureDropChanceMultiplier' in metadata and b'LocalAdventureDropRules' in metadata and b'BscEnterStageRewardListItem' in metadata,'Adventure multiplier is missing from IL2CPP output'
    dex=b''.join(apk.read(n) for n in names if re.fullmatch(r'classes\d*\.dex',n))
    if options.require_portrait_editor:
        assert all(marker in dex for marker in (b'qingmo.portrait-editor', b'gameContentSettings')), 'Android mod entry is missing'
        assert all(marker in metadata for marker in (b'LocalPortraitEditor', b'ProcessTouches', b'UpdateCollectionFade')), 'Compiled portrait editor is missing'
    assert all(marker in dex for marker in (b'ContentMods',b'modImport',b'modDisable',b'modRemove'))
    assert all(marker in metadata for marker in (b'UseRuntimeSelection',b'FirstSkillDamagePercent'))
    assert b'JsonDocumentPatch' in dex and b'logsOnly' in dex,'Lossless queue or startup log export is missing from Java output'
    assert b'SaveArchiveReader' in dex and b'receiveImport' in dex and b'importProfile' in dex,'Offline manager import bridge missing from Java output'
    assert b'bundleInfo' in dex and b'saveOmissionReason' in dex,'Verified export content summary is missing from Java output'
    if options.require_export_performance:
        assert all(x in dex for x in [b'putStoredSnapshot',b'exportPerformance',b'snapshotElapsedMs',b'saveValidationMs',b'exportProgress']),'Fast streamed export or timing stages are missing from Java output'
    branding=all(text.encode('utf-8') in metadata or text.encode('utf-16le') in metadata
        for text in ['LocalBranding','QQ群:1135026866','移植与维护：QingMo','QingMo'])
    if options.require_branding:assert branding,'Branding missing from the packaged IL2CPP metadata'
    if options.require_login_branding:
        assert b'ApplyLoginCredit' in metadata and any('QingMo复活'.encode(encoding) in metadata for encoding in ('utf-8','utf-16le'))
    if options.require_water_note:
        assert all(name in metadata for name in (b'LocalWaterNoteActivity',b'LocalWaterNoteState',b'BuyWaterNotePackage',b'BscEventBodyPackage',b'WaterNoteBought'))
        assert any('水之纸条礼包（每日）'.encode(encoding) in metadata for encoding in ('utf-8','utf-16le'))
        native_proof=json.loads((ROOT/'Verification/water-note-native-latest.json').read_text('utf8'))
        core_proof=json.loads((ROOT/'Verification/water-note-protocol-embedded-latest.json').read_text('utf8'))
        assert native_proof['passed'] and native_proof['persistedPurchaseVerified'] and core_proof['passed']
        assert core_proof['coreSha256']==sha(ROOT/'Project/Assets/Plugins/EmbeddedServer/Bnsm.EmbeddedServer.dll')
    for name in names:
        if not name.startswith('lib/') or not name.endswith('.so'):continue
        with apk.open(name) as stream:
            header=stream.read(64);assert header[:6]==b'\x7fELF\x02\x01'
            offset=struct.unpack_from('<Q',header,32)[0];size,count=struct.unpack_from('<HH',header,54)
            stream.seek(offset);program=stream.read(size*count)
        alignments=[struct.unpack_from('<IIQQQQQQ',program,i*size)[7] for i in range(count) if struct.unpack_from('<I',program,i*size)[0]==1]
        assert alignments and min(alignments)>=16384,(name,alignments)
        native.append(dict(file=name,loadAlignments=alignments))
command([TOOLS/'zipalign.exe','-c','-P','16','4',APK])
signature=command([JAVA,'-jar',TOOLS/'lib/apksigner.jar','verify','--verbose','--print-certs',APK])
badging=command([TOOLS/'aapt.exe','dump','badging',APK])
assert "package: name='local.bnsm.integratedtest'" in badging
assert "targetSdkVersion:'36'" in badging
version_code=int(re.search(r"versionCode='(\d+)'",badging).group(1))
version_name=re.search(r"versionName='([^']+)'",badging).group(1)
if options.require_water_note: assert version_code>=88
if options.require_equipment_overview:
    assert version_code>=90
    assert all(marker in metadata for marker in (b'LocalEquipmentOverview',b'LocalEquipmentOverviewHeader',b'DoModalOverview',b'ToggleOverviewVersions',b'BaseName'))
    overview=json.loads((ROOT/'Verification/equipment-overview-native-latest.json').read_text('utf8'))
    assert overview['passed'] and overview['serverReadOnly'] and overview['errors']==0
if options.require_cosmetic_skins:
    assert version_code>=91
    assert all(marker in metadata for marker in (b'LocalCosmeticSkins',b'LocalPizidaoNightMaid'))
    assert any('立绘换装，无战斗属性加成'.encode(encoding) in metadata for encoding in ('utf-8','utf-16le'))
    packed=json.loads((ROOT/'Verification/compact-android.json').read_text('utf-8-sig'))
    assert any(asset['path']=='Assets/Resources/LocalCosmeticSkins/LocalPizidaoNightMaid/LocalPizidaoNightMaid.png' for asset in packed['largest'])
    exported=APK.parents[5]/'unityLibrary/src/main/assets/bin/Data/data.unity3d'
    with zipfile.ZipFile(APK) as package, package.open('assets/bin/Data/data.unity3d') as included, exported.open('rb') as source:
        assert hashlib.file_digest(included,'sha256').digest()==hashlib.file_digest(source,'sha256').digest()
    cosmetic=json.loads((ROOT/'Verification/cosmetic-skin-native-latest.json').read_text('utf8'))
    assert cosmetic['passed'] and cosmetic['errors']==0 and cosmetic['persistedPurchaseAndOriginal']
if options.require_item_sources:
    assert version_code>=92
    assert all(marker in metadata for marker in (b'LocalItemSourceRoutes',b'FindPurchasableItem',b'FocusItem',b'localShopItemId'))
    origins=json.loads((ROOT/'Verification/item-sources-native-latest.json').read_text('utf8'))
    assert origins['passed'] and all(case['passed'] and case['errors']==0 and all(case['checks'].values()) for case in origins['cases'].values())
assert version_code>=62
app_label=re.search(r"application-label:'([^']*)'",badging).group(1)
icons=json.loads((ROOT/'GameBranding/icons.json').read_text('utf-8'))
icon_sources={}
for item in icons['entries']:
    path=ROOT/'GameBranding'/item['path'];assert sha(path)==item['sha256']
    with Image.open(path) as picture:icon_sources[picture.size]=picture.convert('RGBA').tobytes()
resolved_icons=[]
with zipfile.ZipFile(APK) as package:
    for density,name in re.findall(r"application-icon-(\d+):'([^']+)'",badging):
        assert name.endswith('.png'),'Launcher still resolves to generated adaptive XML'
        with Image.open(io.BytesIO(package.read(name))) as picture:
            assert picture.size in icon_sources and picture.convert('RGBA').tobytes()==icon_sources[picture.size],name
            resolved_icons.append(dict(density=int(density),size=picture.size,path=name))
assert len(resolved_icons)>=5,'Game launcher icon density variants missing'
if options.require_branding:
    assert version_code>=30 and app_label=='战斗吧剑灵 · 内置服体验'
if options.require_qin_skin:
    assert version_code>=66, 'The release skin update requires Android version code 66 or later'
regression=json.loads((ROOT/'Verification/android-embedded-regressions/result.json').read_text())
assert regression['passed'] and len(regression['checks'])>=15 and any(x['name']=='world-war-test' and x['exitCode']==0 for x in regression['checks'])
if options.require_chain_battle:
    assert any(x['name']=='chain-test' and x['exitCode']==0 for x in regression['checks'])
if options.require_qingmo:
    assert {'world-chat-test','pvp-difficulty-test'} <= {x['name'] for x in regression['checks'] if x['exitCode']==0}
core=next(x for x in inputs['libraries'] if x['file']=='Bnsm.EmbeddedServer.dll')['sha256']
assert regression['coreSha256']==core
numeric=json.loads((ROOT/'Verification/android-manager-contract/numeric-result.json').read_text())
java=json.loads((ROOT/'Verification/android-manager-contract/java-result.json').read_text())
assert numeric['passed'] and numeric['coreSha256']==core and len(numeric['checks'])>=14
assert java['passed'] and java['losslessBotQueue'] and java['jsonRuntime'].startswith('Android AOSP')
console_export=json.loads((ROOT/'Verification/android-manager-contract/console-export-result.json').read_text())
assert console_export['passed'] and console_export['checks']>=11 and console_export['coreSha256']==core
adapter=(ROOT/'Project/Assets/Scripts/Assembly-CSharp/LocalEmbeddedServer.cs').read_text('utf-8')
export_command=adapter[adapter.index('else if (command == "export")'):adapter.index('else if (command.StartsWith("import:"')]
assert 'ExportForSupport(snapshot)' in export_command and 'if(!Ready)' not in export_command and 'if (!Ready)' not in export_command
for source in inputs['sourceManifest']:assert sha(ROOT/source['source'])==source['sha256']
export=APK.parents[5] if APK.name=='launcher-release.apk' and (APK.parents[5]/'unityLibrary').is_dir() else Path('C:/BnsmModernBuildCache/IntegratedAndroid/GradleExport')
if export.exists():
    for name in ['LocalSupport.java','EmbeddedService.java','SaveBridge.java','SharedWorkspace.java','JsonDocumentPatch.java','SaveArchiveReader.java','ExportProvider.java','ManagementActions.java','SaveManagerGateway.java','ConnectionSettings.java']:
        assert sha(ROOT/'Project/Assets/Plugins/Android'/name)==sha(export/'unityLibrary/src/main/java/local/bnsm/bridge'/name)
result=dict(passed=True,apk=str(APK),package='local.bnsm.integratedtest',version=version_name,versionCode=version_code,appLabel=app_label,bytes=APK.stat().st_size,
    sha256=sha(APK),embeddedCoreSha256=core,contentSha256=inputs['contentSha256'],signatureVerified=True,
    arm64Only=True,elf16KiBAligned=True,apk16KiBAligned=True,nativeLibraries=native,
    authoritativeSourceFilesVerified=len(inputs['sourceManifest']),portableRegressionCases=len(regression['checks']),
    javaExportSourceVerified=export.exists(),brandingVerified=branding,gameLauncherIconVerified=True,launcherIcons=resolved_icons,
    losslessBotQueueVerified=True,botStartupRecoveryChecks=len(numeric['checks']),androidAospContractChecks=java['checks'],
    consoleExportChecks=console_export['checks'],hostGatedSupportExport=True,verifiedNestedSave=True)
if options.require_fivefold:
    assert version_code >= 94
    assert {'fivefold-test', 'world-war-test'} <= {case['name'] for case in regression['checks'] if case['exitCode'] == 0}
    result.update(fivefoldHardCompiled=True, worldWarHealthSyncCompiled=True)
if options.require_social_repair:
    assert version_code>=93
    assert all(marker in metadata for marker in (b'LocalFriendQuickActions',b'LocalGuildRankSettlement',b'RewardedWeek',b'GuildBotContributionPoints',b'CheckSocialActions'))
    assert {'social-repair-test','faction-test','stamina-friend-test','guild-bots-test','guild-battle-test','hong-air-test','document-test','content-handshake-test'} <= {c['name'] for c in regression['checks'] if c['exitCode']==0}
    result.update(socialRepairCompiled=True,guildRankRewardsCompiled=True,guildBotContributionsCompiled=True,friendQuickActionsCompiled=True,socialRepairDeviceVerified=False)
if options.require_login_branding:
    login=json.loads((ROOT/'Verification/login-branding-native-latest.json').read_text('utf-8'))
    assert version_code>=87 and login['passed'] and login['originalPixelsOutsideSealUnchanged']
    assert login['logoSha256']==sha(ROOT/'Project/Assets/Texture2D/Title03_BI_512.png')
    result.update(loginBrandingCompiled=True,loginLogoSha256=login['logoSha256'],loginBrandingDeviceVerified=False)
if options.require_qin_skin:
    result.update(qinSkinPackaged=True,qinSkinAndroidDeviceVerified=False)
if options.require_helper_costumes:
    native=json.loads((ROOT/'Verification/helper-costume-native-latest.json').read_text())
    portable=json.loads((ROOT/'Verification/helper-costume-portable-latest.json').read_text())
    assert version_code>=40 and native['passed'] and native['persistedPlusTen'] and portable['passed']
    assert portable['serverCoreSha256']==core
    assert native['definitionSha256']==sha(ROOT/'Project/Assets/Scripts/Assembly-CSharp/LocalHelperCostumeDefinition.cs')
    assert native['iconSha256']==sha(ROOT/'Project/Assets/Resources/helper/LocalNightSakura/icons.png')
    with zipfile.ZipFile(APK) as outer,zipfile.ZipFile(io.BytesIO(outer.read('assets/embedded-server.zip'))) as content:
        assert hashlib.sha256(content.read('LocalServer/data/activities.json')).hexdigest()==native['activityConfigSha256']==portable['activityConfigSha256']
    result.update(helperCostumeVerified=True,helperCostumeMaxEnchant=10,helperCostumeSharedByThree=True,
        helperCostumeDefinitionSha256=native['definitionSha256'],helperCostumeIconSha256=native['iconSha256'],
        helperCostumeAndroidDeviceVerified=False)
if options.require_adventure_drop:
    drop=json.loads((ROOT/'Verification/adventure-drop-portable-latest.json').read_text('utf8'))
    assert version_code>=43 and drop['passed'] and drop['dropRule']=='probability' and not drop['productionSaveUsed'] and drop['serverCoreSha256']==core
    with zipfile.ZipFile(APK) as outer,zipfile.ZipFile(io.BytesIO(outer.read('assets/embedded-server.zip'))) as content:
        attendance=content.read('LocalServer/data/attendance.json')
    assert hashlib.sha256(attendance).hexdigest()==drop['attendanceConfigSha256']==sha(ROOT/'WindowsPreview/LocalServer/data/attendance.json')
    operations=json.loads(attendance)['operations']['items']
    assert all(next(x['value'] for x in operations if x['type']==mode+'_BATTLE_ITEM_DROP')==150 for mode in ['NORMAL','HARD','LEGEND'])
    result.update(adventureDropVerified=True,adventureDropChanceMultiplier=150,adventureDropDeviceVerified=False)
if options.require_story:
    story=json.loads((ROOT/'Verification/story-protocol-latest.json').read_text('utf8'))
    assert version_code>=52 and story['passed'] and story['storyChecks']>=86 and story['hongPackChecks']>=36 and story['coreSha256']['android']==core
    result.update(storyChapterVerified=True,storyMapCompiled=True,storyFullPageCompiled=True,hongGrowthCompiled=True,cardRegistryCompiled=True,storyCatalogSha256=sha(ROOT/'Project/Assets/Resources/LocalStoryCatalog.json'),storyProtocolChecks=story['storyChecks'],hongPackChecks=story['hongPackChecks'],gachaChecks=story['gachaChecks'],storyDeviceVerified=False)
    if version_code>=64:
        assert story['maknaePublicChecks']>=43
        assert all(marker in metadata for marker in (b'LocalAdventureChapter53', b'LocalBirchBattleBackdrop', b'get_MaknaeStoryEnabled'))
        result.update(publicStoryRoutesCompiled=True,maknaePublicProtocolChecks=story['maknaePublicChecks'])
    if version_code>=65:
        assert all(marker in metadata for marker in (b'SetLocalStoryIcon', b'StoryTownIcon'))
        result['storyTownIconCompiled'] = True
if options.require_hong_forge:
    forge=json.loads((ROOT/'Verification/equipment-forge-protocol/portable/crafting-protocol-test.json').read_text())
    assert version_code>=77 and forge['passed'] and forge['coreSha256']==core
    assert forge['refineCount']>=7600 and forge['awakeCount']>=2000 and forge['gemCount']>=80
    result.update(equipmentForgeCompiled=True, equipmentForgeProtocolChecks=forge['checkCount'])
if options.require_content_handshake:
    report=json.loads((ROOT/'Verification/content-handshake-latest.json').read_text('utf-8'))
    assert version_code>=78 and report['passed'] and report['android']['coreSha256']==core and report['android']['checks']>=25
    result.update(externalContentHandshakeCompiled=True,contentHandshakeChecks=report['android']['checks'])
if options.require_shop_edges:
    shop=json.loads((ROOT/'Verification/shop-edges-native-latest.json').read_text())
    build=json.loads((ROOT/'Verification/shop-edge-android-build-inputs.json').read_text())
    source=sha(ROOT/'Project/Assets/Scripts/Assembly-CSharp/LocalShopNativeUI.cs')
    assert shop['passed'] and shop['errors']==0 and not shop['overlapReproduced'] and shop['checks']['bossShopGuttersUnchanged']
    assert build['passed'] and build['sourceSha256']==shop['sourceSha256']==source
    assert build['apkSha256']==sha(APK) and build['versionCode']==version_code
    result.update(sharedShopEdgesVerified=True,shopLayoutSourceSha256=source,shopNativeChecks=len(shop['checks']),
        shopEdgeAndroidDeviceVerified=False,shopEdgeVerificationScope='Shared compiled layout and desktop native geometry/input; Android device not connected')
if options.require_export_performance:
    assert version_code>=39
    performance=json.loads((ROOT/'Verification/android-manager-contract/export-performance.json').read_text())
    baseline=json.loads((ROOT/'Verification/android-manager-contract/export-performance-baseline.json').read_text())
    build=json.loads((ROOT/'Verification/android-export-performance-build.json').read_text())
    assert performance['passed'] and performance['checks']>=42 and not performance['phoneUsed']
    assert performance['documentBytes']==baseline['documentBytes'] and performance['logBytes']==baseline['logBytes']
    assert build['passed'] and build['apkSha256']==sha(APK) and build['versionCode']==version_code
    for group in [performance['sourceSha256'],build['sourceSha256']]:
        for name,want in group.items():assert sha(ROOT/name)==want,name
    update=adapter[adapter.index('private void Update()'):adapter.index('private void OnApplicationPause')]
    assert 'bundleExport' not in update and 'AndroidJNI.AttachCurrentThread()' in export_command and '"bundleExport"' in export_command
    assert console_export['checks']>=13
    result.update(exportPerformanceVerified=True,exportPerformanceChecks=performance['checks'],
        exportPerformanceSourceSha256=build['sourceSha256'],workerExportHandoffSourceAndBuildVerified=True,
        exportTimingsIncluded=True,storedNestedSnapshot=True,exportPerformanceDeviceVerified=False,
        desktopSyntheticExportComparison=dict(jsonBytes=performance['documentBytes'],logBytes=performance['logBytes'],
            beforeBundleMs=baseline['bundleMs'],afterBundleMs=performance['bundleMs'],
            beforeValidationMs=baseline['validationMs'],afterValidationMs=performance['validationMs'],
            beforeBundleBytes=baseline['bundleBytes'],afterBundleBytes=performance['bundleBytes']))
if options.require_qingmo:
    result['qingMoAndCoordinatedBotsVerified']=True
if options.require_pvp_reserve_deaths:
    assert any(x['name']=='manual-pvp-test' and x['exitCode']==0 for x in regression['checks'])
    result['pvpReserveDeathContinuityCompiled']=True
OUT.mkdir(exist_ok=True)
if options.require_equipment_overview:
    result.update(equipmentOverviewCompiled=True,equipmentOverviewReadOnly=True,equipmentOverviewDeviceVerified=False)
if options.require_item_sources:
    protocol=json.loads((ROOT/'Verification/item-sources-protocol-EmbeddedServerTests-latest.json').read_text('utf8'))
    assert protocol['passed'] and protocol['coreSha256']==core and all(check['exitCode']==0 for check in protocol['checks'])
    result.update(itemSourceRoutesCompiled=True,itemSourceRoutesModGated=True,itemSourceRoutesDeviceVerified=False)
if options.require_cosmetic_skins:
    cosmetic=json.loads((ROOT/'Verification/cosmetic-skin-protocol-embedded-latest.json').read_text('utf8'))
    assert cosmetic['passed'] and cosmetic['checks']>=14 and cosmetic['coreSha256']==core
    result.update(cosmeticSkinCompiled=True,cosmeticSkinProtocolChecks=cosmetic['checks'],cosmeticSkinDeviceVerified=False)
if options.require_water_note:
    festival=json.loads((ROOT/'Verification/water-note-festival-embedded-latest.json').read_text('utf-8'))
    assert version_code>=89 and festival['passed'] and len(festival['checks'])>=40 and festival['coreSha256']==core
    assert all(name in metadata for name in (b'LocalWaterNoteFestival',b'LocalWaterNoteDrawRequest',b'HandleWaterNoteFestival',b'WaterNoteRewardIndex'))
    assert json.loads((ROOT/'Verification/water-note-native-latest.json').read_text('utf-8'))['persistedFestivalVerified']
    result.update(waterNoteCompiled=True,waterNoteFestivalCompiled=True,waterNoteProtocolChecks=len(core_proof['checks']),waterNoteFestivalChecks=len(festival['checks']),waterNoteDeviceVerified=False)
if options.require_portrait_editor:
    assert version_code >= 95
    result.update(portraitEditorCompiled=True, portraitEditorDeviceVerified=False)
(OUT/'apk-inspection.json').write_text(json.dumps(result,indent=2))
(OUT/'signature.txt').write_text(signature)
(OUT/'badging.txt').write_text(badging,encoding='utf-8')
print(json.dumps({k:v for k,v in result.items() if k!='nativeLibraries'},indent=2))
