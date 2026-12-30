"""Build a Windows .res with a floppy glyph and UAC manifest using only Python stdlib."""
import struct as s
from pathlib import Path
def record(kind,num,data,flags=0x1030):
    return s.pack('<IIHHHHIHHII',len(data),32,65535,kind,65535,num,0,flags,0,0,0)+data+b'\0'*(-len(data)%4)
def glyph(n):
    buf=bytearray()
    for y in reversed(range(n)):
        for x in range(n):
            i=(x+.5)*32/n
            j=(y+.5)*32/n
            ink=0xff15313b
            gold=0xffffd06b
            pixel=ink
            if (max(4-i,i-28,0)**2+max(4-j,j-28,0)**2)>16:pixel=0
            if 5<=i<27 and 5<=j<27 and i-j<=18:
                pixel=gold
                if (10<=i<21 and j<13) or (8<=i<24 and j>=17):pixel=ink
                if 17<=i<20 and 6<=j<11:pixel=gold
                if (10<=i<22 and 19<=j<21) or (10<=i<18 and 23<=j<25):pixel=gold
            buf.extend(s.pack('<I',pixel))
    return s.pack('<IiiHHIIiiII',40,n,2*n,1,32,0,len(buf),0,0,0,0)+buf+bytes(((n+31)//32)*4*n)
sizes=(16,24,32,48,64,128)
res=record(0,0,b'',0)
group=s.pack('<HHH',0,1,len(sizes))
for index,n in enumerate(sizes,1):
    data=glyph(n)
    group+=s.pack('<BBBBHHIH',n,n,0,0,1,32,len(data),index)
    res+=record(3,index,data)
Path('app.res').write_bytes(res+record(14,1,group)+record(24,1,Path('app.manifest').read_bytes()))
