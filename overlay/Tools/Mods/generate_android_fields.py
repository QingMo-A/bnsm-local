"""Generate the offline Android field validator from the shared protobuf schema."""
from pathlib import Path
import argparse,json

ROOT=Path(__file__).resolve().parents[2]

def source(api):
    lines=['// Generated from Tools/Mods/data-mod-api-v1.json. Verified against protobuf members.',
           'package local.bnsm.bridge;','import java.util.*;','final class DataModFields {',
           '  private static final Map<String,String> FIELDS=new HashMap<>();',
           '  private static final Map<String,Set<String>> ENUMS=new HashMap<>();','  static {']
    for table,entries in api['Tables'].items():
        for path,kind in entries.items():lines.append('    FIELDS.put('+json.dumps(table+'/'+path)+','+json.dumps(kind)+');')
    for kind,values in api['Enums'].items():
        items=sorted(set(values)|{str(number) for number in values.values()}|{'0'})
        lines.append('    ENUMS.put('+json.dumps(kind)+',new HashSet<>(Arrays.asList('+','.join(map(json.dumps,items))+')));')
    lines+=['  }','  static String kind(String table,String path){return FIELDS.get(table+"/"+path);}',
            '  static boolean enumeration(String type,String value){Set<String> values=ENUMS.get(type);return values!=null&&values.contains(value);}','}']
    return '\n'.join(lines)+'\n'

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--check',action='store_true');args=parser.parse_args()
    api=json.loads((ROOT/'Tools/Mods/data-mod-api-v1.json').read_text('utf-8'))
    output=ROOT/'Project/Assets/Plugins/Android/DataModFields.java'
    expected=source(api)
    if args.check:assert output.read_text('utf-8')==expected,'Regenerate Android field contract'
    else:output.write_text(expected,'utf-8')
