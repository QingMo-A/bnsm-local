"""Inspect a real Unity Xcode export and package it without claiming native compilation."""
from pathlib import Path
import argparse
import hashlib
import json
import plistlib
import re
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def digest(path):
    return hashlib.file_digest(path.open('rb'), 'sha256').hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--export', type=Path, required=True)
    parser.add_argument('--package', action='store_true')
    parser.add_argument('--local-tools', action='store_true')
    parser.add_argument('--require-fivefold', action='store_true')
    args = parser.parse_args()
    export = args.export.resolve()
    checks = []

    def check(value, name):
        if not value:
            raise RuntimeError(name)
        checks.append(name)

    build = json.loads((ROOT / 'Verification/ios-build-result.json').read_text(encoding='utf-8'))
    check(build['result'] == 'Succeeded' and build['errors'] == 0, 'Unity reports successful iOS device export')
    project = (export / 'Unity-iPhone.xcodeproj/project.pbxproj').read_text(encoding='utf-8')
    plist = plistlib.loads((export / 'Info.plist').read_bytes())
    check('UnityFramework' in project and 'arm64' in project, 'ARM64 app and UnityFramework targets present')
    check(not re.search(r'[A-Za-z]:[/\\]', project), 'Xcode references remain portable across machines')
    check('BnsmIosSupport.mm' in project and '-fobjc-arc' in project, 'Native bridge included with ARC')
    check((export / 'Libraries/Plugins/iOS/BnsmIosSupport.mm').read_bytes() == (ROOT / 'Project/Assets/Plugins/iOS/BnsmIosSupport.mm').read_bytes(), 'Exported native source matches current bridge')
    check('UniformTypeIdentifiers.framework' in project, 'Native document picker framework linked')
    check((export / 'BnsmConsoleIcon.png').read_bytes() == (ROOT / 'AndroidSaveManager/app/src/main/res/drawable/cat.png').read_bytes(), 'Original supplied console icon retained')
    check(plist['NSAppTransportSecurity']['NSAllowsLocalNetworking'] and not plist['NSAppTransportSecurity'].get('NSAllowsArbitraryLoads', False), 'Local-only HTTP allowance')
    check(not plist.get('UIBackgroundModes'), 'No fake perpetual background capability')
    check(not plist['UIFileSharingEnabled'] and not plist['LSSupportsOpeningDocumentsInPlace'], 'Live save folder stays private; file picker uses copies')
    group = plist.get('BnsmAssistantAppGroup')
    bundle_id = 'local.bnsm.iosintegrated.tools' if args.local_tools else 'local.bnsm.iosintegrated'
    if args.local_tools:
        check(plist.get('BnsmBuiltInLocalTools') is True and bundle_id in project,
              'Explicit local tools edition and independent app identifier')
        check(not group and 'BnsmGame.entitlements' not in project and not plist.get('CFBundleURLTypes'),
              'Standalone edition needs no assistant or App Group')
    else:
        with (export / 'BnsmGame.entitlements').open('rb') as stream:
            entitlements = plistlib.load(stream)
        check(bool(group) and entitlements['com.apple.security.application-groups'] == [group] and
              'BnsmGame.entitlements' in project, 'Game declares the matching assistant App Group')
        check(any('bnsm-local-game' in item['CFBundleURLSchemes'] for item in plist['CFBundleURLTypes']),
              'Assistant can launch the paired game')
    icon_proof = json.loads((ROOT / 'Verification/ios-launcher-icon.json').read_text(encoding='utf-8'))
    check(icon_proof['sourceSha256'] == digest(ROOT / 'AndroidGameIcon/res/mipmap-xxxhdpi/app_icon.png'), 'Launcher derived from original game icon')
    for icon in icon_proof['icons']:
        check(digest(export / 'Unity-iPhone/Images.xcassets/AppIcon.appiconset' / icon['file']) == icon['sha256'], 'Launcher icon bound: ' + icon['file'])
    branding = (ROOT / 'Project/Assets/Scripts/Assembly-CSharp/LocalBranding.cs').read_text(encoding='utf-8')
    release = re.search(r'ReleaseVersion = "(\d+\.\d+\.\d+)"', branding).group(1)
    check(plist['CFBundleShortVersionString'] == release, 'Apple version matches the client release')
    raw = export / 'Data/Raw'
    check(digest(raw / 'embedded-server.zip') == digest(ROOT / 'Project/Assets/StreamingAssets/embedded-server.zip'), 'Embedded server content matches current project')
    check((raw / 'LocalAndroidContent.json').is_file(), 'Verified mobile data manifest included')
    il2cpp = export / 'Il2CppOutputProject/Source/il2cppOutput'
    cpp_files = list(il2cpp.glob('Assembly-CSharp*.cpp'))
    text = '\n'.join(p.read_text(encoding='utf-8', errors='replace') for p in cpp_files)
    for symbol in ['LocalIosHost', 'BnsmIosInstall', 'LocalMobileSupportArchive', 'SaveInBackground', 'MobileLocal',
                   'BnsmIosAssistantDirectory', 'BnsmIosSetExternalServer', 'IosAssistantWorkspace',
                   'LocalBranding', 'ApplyLoginCredit', 'brandingStarted', 'LocalFestivalPanel']:
        check(symbol in text, 'IL2CPP contains ' + symbol)
    check(('BuiltInLocalToolsSelection' in text) == args.local_tools,
          'Built-in tool selection is compiled only in the separate edition')
    check(any(il2cpp.glob('Bnsm.EmbeddedServer*.cpp')), 'Shared server converted by IL2CPP')
    server_text = '\n'.join(p.read_text(encoding='utf-8', errors='replace') for p in il2cpp.glob('Bnsm.EmbeddedServer*.cpp'))
    for symbol in ['LocalFriendQuickActions', 'LocalUiPageCanvas']:
        check(symbol in text, 'Social and town UI compiled: ' + symbol)
    for symbol in ['LocalGuildRankSettlement', 'RewardedWeek', 'GuildBotContributionPoints']:
        check(symbol in server_text, 'Social server repair compiled: ' + symbol)
    social=json.loads((ROOT/'Verification/android-embedded-regressions/result.json').read_text('utf-8'))
    check(social['passed'] and social['coreSha256']==digest(ROOT/'Project/Assets/Plugins/EmbeddedServer/Bnsm.EmbeddedServer.dll')
          and {'social-repair-test','faction-test','stamina-friend-test','hong-air-test'} <= {c['name'] for c in social['checks'] if c['exitCode']==0},
          'Social repair and Hong airborne regressions match the exported core')
    if args.require_fivefold:
        check(all(symbol in text for symbol in ['LocalFivefoldPanel', 'exhibitionFinalEnemy', 'LocalWorldWarReadyPart']),
              'Hard trials and world-war health sync converted in the iOS client')
        check(all(symbol in server_text for symbol in ['QingMoExhibition', 'exhibitionFinalEnemy', 'WorldWarReadyParts']),
              'Hard trials and world-war health sync converted in the iOS server')
        check({'fivefold-test', 'world-war-test'} <= {c['name'] for c in social['checks'] if c['exitCode'] == 0},
              'Hard trials and world-war protocol regressions match the exported core')
    check('LocalWaterNoteActivity' in text, 'Restored daily package compiled in client')
    check('LocalWaterNoteFestival' in text and 'LocalWaterNoteDrawRequest' in text, 'Rotating three-chest event and epoch-bound native request compiled')
    for symbol in ['LocalWaterNoteActivity','LocalWaterNoteState','BuyWaterNotePackage','WaterNoteBought']:
        check(symbol in server_text, 'Restored daily package compiled in server: ' + symbol)
    water_note=json.loads((ROOT/'Verification/water-note-protocol-embedded-latest.json').read_text('utf-8'))
    check(water_note['passed'] and water_note['coreSha256']==digest(ROOT/'Project/Assets/Plugins/EmbeddedServer/Bnsm.EmbeddedServer.dll'),
          'Restored package protocol proof matches the exported shared server')
    festival=json.loads((ROOT/'Verification/water-note-festival-embedded-latest.json').read_text('utf-8'))
    check(festival['passed'] and len(festival['checks'])>=40 and festival['coreSha256']==water_note['coreSha256'], 'Rotating draw, exact consumption, milestones and exchange protocol checks pass')
    check(any(il2cpp.glob('Live2DUnity*.cpp')), 'Original Live2D managed engine converted by IL2CPP')
    macho_magic = [bytes.fromhex(value) for value in ['cffaedfe', 'feedfacf', 'cafebabe', 'bebafeca', 'cafebabf', 'bfbafeca']]
    for arch, bee_arch in [('arm64', 'arm64'), ('x86_64', 'x64')]:
        deploy = export / ('Il2CppOutputProject/IL2CPP/build/deploy_' + arch)
        for relative in ['il2cpp', 'il2cpp-compile', 'bee_backend/mac-' + bee_arch + '/bee_backend']:
            tool = deploy / relative
            with tool.open('rb') as source:
                magic = source.read(4)
            check(magic in macho_magic, 'Real macOS build tool included: ' + arch + '/' + relative)
    check(not any(p.name in ['players.json', 'bot-world.json'] or p.suffix in ['.p12', '.mobileprovision', '.keystore', '.jks'] for p in export.rglob('*') if p.is_file()), 'Delivery excludes player saves and signing credentials')
    contract = json.loads((ROOT / 'Verification/ios-support-contract.json').read_text(encoding='utf-8'))
    check(contract['success'], 'Portable support archive runtime contract passes')
    sources = []
    for relative in ['LocalIosHost.cs', 'LocalMobileSupportArchive.cs', 'LocalMode.cs', 'LocalEmbeddedServer.cs', 'LocalAndroidBootstrap.cs', 'LocalAndroidDiagnostics.cs', 'LocalBranding.cs', 'ConnectDialog.cs', 'LocalContentPackages.cs','LocalWaterNoteActivity.cs','LocalWaterNoteFestival.cs','LocalWaterNoteText.cs','TextTable.cs','GameSocket.cs','BscEventBodyCashChargeGacha.cs','BscEventMissionCollectPopup.cs','BscEventMissionCollectPopupListItem.cs','BscEventBodyPackage.cs','BscEventPackageBuyPopup.cs','BscEventMissionPopup.cs']:
        path = ROOT / 'Project/Assets/Scripts/Assembly-CSharp' / relative
        sources.append(dict(path=str(path.relative_to(ROOT)), sha256=digest(path)))
    report = dict(product='BnsmLocalGame', target='iOS', artifactType='XcodeProject',
                  unityExported=True, il2cppGenerated=True, nativeCompiled=False, signed=False,
                  deviceVerified=False, appGroup=group, bundleId=bundle_id, builtInLocalTools=args.local_tools,
                  checks=checks, sources=sources,
                  embeddedCoreSha256=digest(ROOT / 'Project/Assets/Plugins/EmbeddedServer/Bnsm.EmbeddedServer.dll'))
    report.update(version=release,socialRepairCompiled=True,guildRankRewardsCompiled=True,friendQuickActionsCompiled=True,
                  waterNoteFestivalCompiled=True,loginLogoSha256=digest(ROOT/'Project/Assets/Texture2D/Title03_BI_512.png'),
                  loginBrandingCompiled=True,loginBrandingDeviceVerified=False,waterNoteCompiled=True,waterNoteDeviceVerified=False)
    if args.require_fivefold:
        report.update(fivefoldHardCompiled=True, worldWarHealthSyncCompiled=True)
    if args.package:
        destination = ROOT / ('Builds/iOS-LocalTools' if args.local_tools else 'Builds/iOS-Integrated')
        destination.mkdir(parents=True, exist_ok=True)
        package = destination / 'BnsmLocal-iOS-Xcode.zip'
        partial = package.with_suffix('.zip.partial')
        with zipfile.ZipFile(partial, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as zip:
            for path in sorted(export.rglob('*')):
                if path.is_file():
                    zip.write(path, 'Xcode/' + path.relative_to(export).as_posix())
            for name in ['build_ipa.py', 'README.md']:
                zip.write(ROOT / 'Tools/iOS' / name, name)
            zip.writestr('delivery.json', json.dumps(report, ensure_ascii=False, indent=2))
        with zipfile.ZipFile(partial) as zip:
            check(zip.testzip() is None, 'Delivery ZIP integrity passes')
        partial.replace(package)
        report.update(package=str(package), bytes=package.stat().st_size, sha256=digest(package))
        (destination / 'latest.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
        index_path = ROOT / 'Builds/latest-artifacts.json'
        index = json.loads(index_path.read_text(encoding='utf-8'))
        index_key = 'iosLocalTools' if args.local_tools else 'ios'
        previous = index.get(index_key, {})
        entry = {
            key: report[key] for key in ['artifactType', 'package', 'bytes', 'sha256', 'unityExported',
                                        'il2cppGenerated', 'nativeCompiled', 'signed', 'deviceVerified', 'bundleId',
                                        'builtInLocalTools', 'version', 'embeddedCoreSha256']}
        if previous.get('lastSuccessfulNativeBuild'):
            native = previous['lastSuccessfulNativeBuild']
            entry['lastSuccessfulNativeBuild'] = dict(native, matchesCurrentExport=False)
        if previous.get('nativeBuildPending', {}).get('userDeferred'):
            entry['nativeBuildPending'] = dict(previous['nativeBuildPending'], version=release)
        index[index_key] = entry
        index_path.write_text(json.dumps(index, ensure_ascii=False, indent=2), encoding='utf-8')
    filename = 'ios-local-tools-export-final.json' if args.local_tools else 'ios-export-final.json'
    (ROOT / 'Verification' / filename).write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({key: report[key] for key in ['artifactType', 'nativeCompiled', 'signed', 'deviceVerified']}))
    print(str(len(checks)) + ' iOS export checks passed')


if __name__ == '__main__':
    main()
