# scales each tree's far-version gains by near (LOD2) / far (L3), from mech/sack/lodm.cs output on stdin
import re,sys
for l in sys.stdin:
    m=re.match(r'.*?(fir_\w+) \|',l)
    if not m: continue
    P=re.findall(r'L\d \d+ F ([\d.]+) ([\d.]+) ([\d.]+) B ([\d.]+) ([\d.]+) ([\d.]+)',l); a=[float(x) for x in P[2]]; b=[float(x) for x in P[3]]
    f='export/'+m[1]+'2_gain.txt'; g=[float(x) for x in open(f).read().split()]; r=[x/y for x,y in zip(a,b)]
    if len(sys.argv)>1: r[3:]=[1,1,1]
    open(f,'w').write(' '.join(f'{x*y:.3f}' for x,y in zip(g,r))); print(m[1],[round(x,2) for x in r],open(f).read())
