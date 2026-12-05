"""Manage the running preview server's NPC residents over its loopback debug API."""
import argparse,json,urllib.request
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--port',type=int,default=58601)
parser.add_argument('--add',type=int)
parser.add_argument('--bot',type=int)
parser.add_argument('--strength',choices=['mixed','casual','regular','expert','legend'],default='mixed')
parser.add_argument('--style',choices=['balanced','burst','control','sustain','counter'],default='balanced')
parser.add_argument('--ai',choices=['casual','regular','expert','legend'])
args=parser.parse_args()
if not 1<=args.port<=65535:parser.error('Invalid port')
if args.add is not None and args.bot is not None:parser.error('Choose --add or --bot')
path='/debug/bots';body=None
if args.add is not None:
    path+='/generate';body={'count':args.add,'strength':args.strength}
elif args.bot is not None:
    if args.strength=='mixed':parser.error('A single bot needs a specific --strength')
    path+='/configure';body={'botUid':args.bot,'strength':args.strength,'style':args.style}
    if args.ai:body['aiStrength']=args.ai
request=urllib.request.Request('http://127.0.0.1:'+str(args.port)+path,data=None if body is None else json.dumps(body).encode(),headers={'Content-Type':'application/json'})
with urllib.request.urlopen(request,timeout=15) as response:result=json.load(response)
if not result.get('ok'):raise SystemExit(result.get('message','Request failed'))
print('Residents:',result['count'],'; Faction PvP:',result.get('factionPvpReady',False))
print(result.get('message',''))
for row in result['bots']:print(row['uid'],row['name'],'Lv'+str(row['level']),row['strength'],row['style'],'AI='+row['aiStrength'])
