# turntable folder (NN.jpg 1200x1800) -> one file per outfit + first frame + full-size frames, all WebP
#   <dst>/0.webp   first frame 600x900 (shown at once, also the outfit button)
#   <dst>/t.bin    "TTP1" + uint32 json length + json [[frame, bytes],...] + the 72 frames 600x900 back to back, every 9th frame first
#   <dst>/NN.webp  1200x1800, only fetched for the frame someone stops on / zooms into
import sys,os,io,json,struct
from concurrent.futures import ProcessPoolExecutor
from PIL import Image
def enc(a):
    f,q1,q2=a; im=Image.open(f).convert('RGB'); b=io.BytesIO(); im.resize((600,900),Image.LANCZOS).save(b,'WEBP',quality=q1,method=6); c=io.BytesIO(); im.save(c,'WEBP',quality=q2,method=5); return b.getvalue(),c.getvalue()
def main(jobs):
    with ProcessPoolExecutor(max_workers=max(2,(os.cpu_count() or 4)-2)) as ex:
        tot=[0,0,0]
        for src,dst in jobs:
            fr=list(ex.map(enc,[(f'{src}/{i:02d}.jpg',82,82) for i in range(72)],chunksize=4)); os.makedirs(dst,exist_ok=True)
            order=[]; [order.append(i) for st in (9,3,1) for i in range(0,72,st) if i not in order]
            head=json.dumps([[i,len(fr[i][0])] for i in order],separators=(',',':')).encode()
            with open(f'{dst}/t.bin','wb') as o: o.write(b'TTP1'+struct.pack('<I',len(head))+head); [o.write(fr[i][0]) for i in order]
            open(f'{dst}/0.webp','wb').write(fr[0][0])
            for i in range(72): open(f'{dst}/{i:02d}.webp','wb').write(fr[i][1])
            a=sum(len(x[0]) for x in fr);b=sum(len(x[1]) for x in fr); print(dst[-18:],f'{a/1048576:.2f}MB big {b/1048576:.2f}MB',flush=True); tot[0]+=a;tot[1]+=b
        print('total',[round(x/1048576,1) for x in tot])
if __name__=='__main__': main([tuple(x.split('=>')) for x in sys.argv[1:]])
