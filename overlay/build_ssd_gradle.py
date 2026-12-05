"""Package Unity's completed ARM64 native export on the task's SSD cache."""
from pathlib import Path
import argparse
import datetime
import json
import os
import subprocess
import time

root = Path('I:/BnsmModernWork')
parser=argparse.ArgumentParser()
parser.add_argument('--project',type=Path,default=Path('C:/BnsmModernBuildCache/GradleProject'))
parser.add_argument('--label',default='android-gradle-ssd')
args=parser.parse_args()
assert args.label.replace('-','').isalnum()
project = args.project
home = Path('C:/BnsmModernBuildCache/GradleHome')
android = Path('I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer')
java = android / 'OpenJDK/bin/java.exe'
jar = android / 'Tools/gradle/lib/gradle-launcher-9.3.1.jar'
log = root / ('Verification/'+args.label+'.log')
assert project.is_dir() and java.is_file() and jar.is_file()
environment = os.environ.copy()
environment['GRADLE_USER_HOME'] = str(home)
command = [str(java), '-classpath', str(jar), 'org.gradle.launcher.GradleMain',
           '--console=plain', '--max-workers=2', '--info', 'assembleRelease']
started = time.monotonic()
with log.open('wb') as stream:
    process = subprocess.Popen(command, cwd=project, env=environment,
                               stdout=stream, stderr=subprocess.STDOUT)
    print('Gradle packaging PID=' + str(process.pid) + '; log=' + str(log), flush=True)
    code = process.wait()
apk = project / 'launcher/build/outputs/apk/release/launcher-release.apk'
result = {'workflow': 'Unity native export followed by external Gradle packaging on SSD',
          'unityEditor': '6000.3.27f1', 'gradle': '9.3.1', 'project': str(project),
          'exitCode': code, 'success': code == 0 and apk.is_file(),
          'apk': str(apk), 'bytes': apk.stat().st_size if apk.is_file() else 0,
          'seconds': round(time.monotonic()-started, 2), 'log': str(log),
          'utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
          'unityNativeExportReport': str(project.parent/'build-result.json')}
(root / ('Verification/'+args.label+'.json')).write_text(json.dumps(result, indent=2), encoding='utf8')
print(json.dumps(result), flush=True)
raise SystemExit(0 if result['success'] else 1)
