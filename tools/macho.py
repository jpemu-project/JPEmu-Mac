"""Mach-O（Mac のプログラム）の中身を調べる：CPU の種類、必要な macOS の版、使うライブラリ、署名、外から借りる関数"""
import struct,sys
def slices(d):
    if d[:4]==b'\xca\xfe\xba\xbe':
        n=struct.unpack('>I',d[4:8])[0]
        for i in range(n):
            c,s,o,z,a=struct.unpack('>5I',d[8+20*i:28+20*i]); yield d[o:o+z]
    else: yield d
def info(d):
    magic,cpu,sub,ft,nc,sz,fl,_=struct.unpack('<8I',d[:32])
    r=dict(cpu={0x100000c:'arm64',0x1000007:'x86_64'}.get(cpu,hex(cpu)),libs=[],rpath=[],sig=None,minos=None,undef=[])
    p=32
    for _ in range(nc):
        c,s=struct.unpack('<2I',d[p:p+8]); b=d[p:p+s]; c&=0x7fffffff
        st=lambda o:b[o:].split(b'\0')[0].decode()
        if c in(0xc,0x18,0x1f): r['libs'].append(st(struct.unpack('<I',b[8:12])[0]))
        elif c==0x1c: r['rpath'].append(st(struct.unpack('<I',b[8:12])[0]))
        elif c==0x32 or c==0x24:
            v=struct.unpack('<I',b[12:16] if c==0x32 else b[8:12])[0]; r['minos']=f'{v>>16}.{v>>8&255}'
        elif c==2:
            so,n,sto,ss=struct.unpack('<4I',b[8:24])
            for i in range(n):
                x,t,sec,ds,v=struct.unpack('<IBBHQ',d[so+16*i:so+16*i+16])
                if t&0xe0==0 and t&0xe==0 and t&1: r['undef'].append(d[sto+x:sto+x+200].split(b'\0')[0].decode())
        elif c==0x1d:
            o,z=struct.unpack('<2I',b[8:16]); g=d[o:o+z]
            m,l,n=struct.unpack('>3I',g[:12]); r['sig']=[]
            for i in range(n):
                t,q=struct.unpack('>2I',g[12+8*i:20+8*i]); mg=struct.unpack('>I',g[q:q+4])[0]
                if mg==0xfade0c02:
                    f=struct.unpack('>I',g[q+12:q+16])[0]; ident=g[q+struct.unpack('>I',g[q+20:q+24])[0]:].split(b'\0')[0].decode()
                    r['sig'].append(f'ident={ident} adhoc={bool(f&2)} linker={bool(f&0x20000)} hardened={bool(f&0x10000)}')
                elif mg==0xfade0b01: r['sig'].append(f'CMS{struct.unpack(">I",g[q+4:q+8])[0]}')
        p+=s
    return r
if __name__=='__main__':
    import re
    for f in sys.argv[1:]:
        for s in slices(open(f,'rb').read()):
            r=info(s); print('==',f.replace('\\','/').split('/')[-1],r['cpu'],'macOS',r['minos'],'\n  署名',r['sig'],'\n  libs',r['libs'],'rpath',r['rpath'])
            print('  JIT/GL',[u for u in r['undef'] if re.search('jit|mprotect|_mmap|icache|CGL|sigaction|mach_vm|mach_make',u)], 'gl直接',len([u for u in r['undef'] if re.match('_gl[A-Z]',u)]))
