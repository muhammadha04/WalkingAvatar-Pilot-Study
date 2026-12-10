# Usage: python3 analyse_take.py <clip csv> : stride-averaged hips heading every 0.5 s, and sideways wobble on straight parts.
import csv, math, sys
rows=[list(map(float,r)) for r in list(csv.reader(open(sys.argv[1])))[1:]]
n=len(rows); W=33
def avg(f):
    a=max(0,f-W); b=min(n-1,f+W); xs=[rows[i][1] for i in range(a,b+1)]; zs=[rows[i][3] for i in range(a,b+1)]
    return sum(xs)/len(xs), sum(zs)/len(zs)
out=[]; prev=None
for f in range(0,n,30):
    x,z=avg(f)
    if prev: dx=x-prev[0]; dz=z-prev[1]; hd=math.degrees(math.atan2(dx,dz)); sp=math.hypot(dx,dz)/0.5
    else: hd=float('nan'); sp=0
    out.append(f"{f/60:4.1f}s ({x:6.2f},{z:6.2f}) h{hd:7.1f} v{sp:4.2f}"); prev=(x,z)
for i in range(0,len(out),3): print('   ' + ' | '.join(out[i:i+3]))
