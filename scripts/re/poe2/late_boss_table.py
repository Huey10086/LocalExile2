"""Late bosses: every action, every part, when it comes, what is played (84f7da006's rule). python table.py bosses-late.json [boss part ...]"""
import json,re,sys,collections
W=re.compile(r"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")
IGN={"boss","skill","standalone","random","the","map"}
def words(s): return [m.lower() for m in W.findall(s)]
CLASS=re.compile(r"^(GAA|GSA|GTA|CGEA|EASA|EAAA|MPSA|MPAA|MMSA|LGA|EGA|MAASA|MAAS|CGE|EAS|EAA|EDS|EDA|MPS|MPA|MMS|SSM|DTT|CTS\d|GA|GS|GT|LG|EG|SO|MD|WLK|TB|DD)(?=[A-Z_])")
def stem(e):
    m=re.match(r"^(MAAS|CGE|EAS|EAA|EDS|EDA|MPS|MPA|MMS|SSM|SSS|DTT|CTS\d|GCS|GCA|GPA|GPS|GA|GS|GT|LG|EG|SO|MD|TB)(?=[A-Z])",e)
    return e[m.end():] if m else e
def norm(w): return w[:-1] if len(w)>3 and w.endswith('s') else w
def sw(e): return [norm(w) for w in words(stem(e))]
def dmg(s):
    x=next((x for x in s['sets'] if x.get('hit') or x.get('dotPerMinute')),None)
    a=(s['skill'] or '')
    if x: return 'spell'
    if a in('melee','blade_flurry') or a.startswith('geometry_attack') or 'slam' in a or a in('effect_driven_attack','execute_geal'): return 'attack'
    if 'projectile' in a or 'mortar' in a or 'glaive' in a: return 'proj'
    return None
def old(m,all_,own):
    ws={w for w in words(m['effect']) if len(w)>2 and w not in IGN}; best,bs=None,1
    for t in all_:
        if t['animation'] is not None or t is m or not dmg(t): continue
        n=sum(w in ws for w in words(t['effect']))
        if n>bs: best,bs=t,n
    return best
def analyse(b):
    sk=b['skills']; n=len(sk)
    cnt=collections.Counter(w for s in sk for w in set(sw(s['effect'])))
    common={w for w,c in cnt.items() if c>n*0.5 and not w.isdigit()}
    acts=[s for s in sk if s['animation']]; parts=[s for s in sk if not s['animation'] and s['skill']!='melee']
    own=lambda s:[w for w in sw(s['effect']) if w not in common and w not in IGN]
    res=collections.OrderedDict((a['effect'],[]) for a in acts); lost=[]
    for p in parts:
        pw=own(p); best=[];bs=0
        for a in acts:
            aw=own(a); k=0
            for w in aw:
                if w in pw: k+=1
            if not k: continue
            sc=(k, -len([w for w in aw if w not in pw]))
            if not best or sc>bs: best,bs=[a],sc
            elif sc==bs: best.append(a)
        if not best: lost.append(p)
        for a in best: res[a['effect']].append((p,[w for w in pw if w not in own(a)],len(best)))
    return acts,res,lost
def clip(a):
    return a.get('clips') or []
def main():
    d=json.load(open(sys.argv[1],encoding='utf-8')); pats=[p.lower() for p in sys.argv[2:]]
    for b in d:
        if pats and not any(p in b['id'].lower() for p in pats): continue
        acts,res,lost=analyse(b)
        print('##',b['id'],'|',b['name'],'|',','.join(f"{a['area']}:{a['level']}" for a in b['areas']))
        for a in acts:
            o=None if dmg(a) else old(a,b['skills'],None)
            print(f"  {a['effect']} [{a['skill']}] cd {a['cooldownMs']/1000:g} own={dmg(a)} old={(o or {}).get('effect')}")
            for c in clip(a): print('      clip',c.get('stance','-'),c['clip'],c.get('ms'),c.get('events'))
            for p,rest,ties in res[a['effect']]:
                m=p['sets'][0]; print('      part',p['effect'],f"[{p['skill']}]",dmg(p),rest,'x%d'%ties if ties>1 else '','more',m.get('moreDamagePermyriad',0),'hit',m.get('hit'),'be',m['baseEffectiveness'],'dot',m.get('dotPerMinute'),{k:v for k,v in m.get('shape',{}).items() if 'project' in k})
        for p in lost: print('    NO MOVE',p['effect'],p['skill'],dmg(p))
if __name__=='__main__': main()
