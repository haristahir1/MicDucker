# Draws the MicDucker logo: a mic whose level is turned down. Small sizes get their own heavier, pixel-aligned drawing.
import sys, os
from PIL import Image, ImageDraw
INK=(30,31,32,255); RED=(236,52,41,255); TILE=(240,239,235,255); REST=(172,171,167,255)
def draw(n):
    k=16; S=n*k; im=Image.new('RGBA',(S,S)); d=ImageDraw.Draw(im)
    small=n<=32
    q=(lambda v: round(v*n)*k) if small else (lambda v: v*S)      # snap to whole pixels when small
    d.rounded_rectangle([0,0,S-1,S-1],radius=S*(.18 if small else .215),fill=TILE)
    even=(lambda v: max(2,2*round(v*n/2))*k) if small else (lambda v: v*S)
    c=S/2; w=even(.30); top=q(.115); bot=q(.625); split=q(.43)
    m=Image.new('L',(S,S)); ImageDraw.Draw(m).rounded_rectangle([c-w/2,top,c+w/2-1,bot-1],radius=w/2,fill=255)
    f=Image.new('RGBA',(S,S),REST); ImageDraw.Draw(f).rectangle([0,split,S,S],fill=RED); im.paste(f,(0,0),m)
    t=max(k*1.5 if small else 0,.07*S); gap=max(k*1.1 if small else 0,.062*S)
    r=w/2+gap+t; cy=bot-w/2; stem=even(.07) if small else t; base=q(.885)
    a=Image.new('L',(S,S)); g=ImageDraw.Draw(a)
    g.ellipse([c-r,cy-r,c+r,cy+r],fill=255); g.ellipse([c-r+t,cy-r+t,c+r-t,cy+r-t],fill=0); g.rectangle([0,0,S,cy],fill=0)
    up=.035*S
    for x in (c-r,c+r-t): g.rounded_rectangle([x,cy-up-t/2,x+t,cy+t/2],radius=t/2,fill=255)
    g.rounded_rectangle([c-stem/2,cy+r-t/2,c+stem/2-1,base],radius=0 if small else t/2,fill=255)
    im.paste(Image.new('RGBA',(S,S),INK),(0,0),a)
    return im.resize((n,n),Image.LANCZOS if not small else Image.BOX)
here=os.path.dirname(os.path.abspath(__file__))
sizes=[16,20,24,32,40,48,64,128,256]
ims=[draw(n) for n in sizes]
ims[-1].save(os.path.join(here,'MicDucker.ico'),sizes=[(n,n) for n in sizes],append_images=ims[:-1])
if len(sys.argv)>1:
    draw(512).save(os.path.join(here,'..','docs','logo.png'))
    s=Image.new('RGB',(1010,560),(240,240,240)); ImageDraw.Draw(s).rectangle([505,0,1010,560],fill=(24,24,26))
    for ox in (0,505):
        b=draw(256); s.paste(b,(ox+30,30),b)
        x=ox+30
        for n in (64,48,32,24,16): t=draw(n); s.paste(t,(x,320),t); x+=n+24
        z=draw(16).resize((128,128),Image.NEAREST); s.paste(z,(ox+310,30),z)
        z=draw(32).resize((128,128),Image.NEAREST); s.paste(z,(ox+310,170),z)
    s.save(sys.argv[1])
