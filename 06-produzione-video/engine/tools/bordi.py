# Controlla/ripara i bordi dei segmenti di verticale.json usando l'energia audio.
# in: indietro fino a un silenzio (>=60ms sotto -58 dB) entro 0.7s; out: avanti entro 0.5s.
import json,sys,wave,numpy as np
prj=sys.argv[1]; fix='--fix' in sys.argv
W=json.load(open(f'{prj}/parole.json'))
f=wave.open(f'{prj}/audio16k.wav');x=np.frombuffer(f.readframes(f.getnframes()),np.int16)/32768.
H=0.01
def lv(t):
  i=int(t*16000);s=x[max(i,0):i+160];return 20*np.log10(np.sqrt((s**2).mean())+1e-9) if len(s) else -99
def silenzio(t,dirz,lim):
  # cerca il primo punto t' (in direzione dirz) dove ci sono 6 frame consecutivi < -58
  k=0;run=0
  while k*H<=lim:
    tt=t+dirz*k*H
    if lv(tt)<-58: run+=1
    else: run=0
    if run>=6: return round(tt-dirz*(run-1)*H*0.5,2)  # metà del silenzio trovato verso la parola
    k+=1
  return None
v=json.load(open(f'{prj}/verticale.json'));S=v['segmenti'];prev_out=-1
for j,s in enumerate(S):
  a,b=s['in'],s['out']
  na=silenzio(a,-1,0.7); nb=silenzio(b,+1,0.5)
  # non sconfinare oltre il segmento precedente
  wa=[w['w'] for w in W if na is not None and w['e']>na+0.05 and w['s']<a-0.05]
  wb=[w['w'] for w in W if nb is not None and w['s']<nb-0.05 and w['e']>b+0.05 and w['s']>=b-0.02]
  msg=f"{j:2d} in {a:7.2f}({lv(a):4.0f}) -> {na}  {wa} | out {b:7.2f}({lv(b):4.0f}) -> {nb}  {wb}"
  print(msg)
  if fix:
    if na is not None and not wa: s['in']=min(a,na)
    if nb is not None and not wb: s['out']=max(b,nb)
if fix: json.dump(v,open(f'{prj}/verticale.json','w'),ensure_ascii=False,indent=1); print('salvato')
