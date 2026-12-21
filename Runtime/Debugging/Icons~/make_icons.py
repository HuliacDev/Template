import math, sys, os
from PIL import Image, ImageDraw
out = sys.argv[1]
N = 256; W = 20  # 그릴 크기, 선 굵기
def new():
    im = Image.new('RGBA', (N, N), (0,0,0,0)); return im, ImageDraw.Draw(im)
F = (255,255,255,255)
def line(d, pts, w=W): d.line(pts, fill=F, width=w, joint='curve'); [d.ellipse((x-w/2,y-w/2,x+w/2,y+w/2), fill=F) for x,y in (pts[0], pts[-1])]
def rrect(d, box, r=24, w=W): d.rounded_rectangle(box, r, outline=F, width=w)
def circle(d, c, r, w=W): d.ellipse((c[0]-r,c[1]-r,c[0]+r,c[1]+r), outline=F, width=w)
def dot(d, c, r): d.ellipse((c[0]-r,c[1]-r,c[0]+r,c[1]+r), fill=F)
def arc(d, c, r, a0, a1, w=W): d.arc((c[0]-r,c[1]-r,c[0]+r,c[1]+r), a0, a1, fill=F, width=w)
icons = {}
def icon(f): icons[f.__name__] = f; return f

@icon
def clear(d):  # 휴지통
    line(d, [(56,70),(200,70)]); line(d, [(104,70),(110,46),(146,46),(152,70)])
    d.polygon([(70,86),(186,86),(176,214),(80,214)], outline=F, width=W)
    line(d, [(110,112),(112,186)]); line(d, [(146,112),(144,186)])
@icon
def collapse(d):  # 겹친 줄
    rrect(d, (40,140,216,200), 14); rrect(d, (60,96,196,140), 12); line(d, [(84,64),(172,64)])
@icon
def clear_on_load(d):  # 다시 불러오기 화살표
    c, r = (128, 128), 84
    arc(d, c, r, 300, 580)
    t = math.radians(580)
    px, py = c[0] + r*math.cos(t), c[1] + r*math.sin(t)
    tx, ty = -math.sin(t), math.cos(t)
    nx, ny = math.cos(t), math.sin(t)
    d.polygon([(px + tx*40, py + ty*40), (px - tx*8 + nx*36, py - ty*8 + ny*36), (px - tx*8 - nx*36, py - ty*8 - ny*36)], fill=F)
    dot(d, c, 18)
@icon
def time(d):  # 시계
    circle(d, (128,128), 92); line(d, [(128,128),(128,72)]); line(d, [(128,128),(170,150)])
@icon
def scene(d):  # 상자(장면)
    top = [(128,40),(212,84),(128,128),(44,84)]
    d.polygon(top, outline=F, width=W)
    line(d, [(44,84),(44,176),(128,220),(212,176),(212,84)]); line(d, [(128,128),(128,220)])
@icon
def memory(d):  # 칩
    rrect(d, (64,64,192,192), 16); d.rectangle((100,100,156,156), fill=F)
    for i in (88,128,168):
        line(d, [(i,28),(i,60)], 14); line(d, [(i,196),(i,228)], 14); line(d, [(28,i),(60,i)], 14); line(d, [(196,i),(228,i)], 14)
@icon
def fps(d):  # 속도계
    arc(d, (128,160), 96, 180, 360); line(d, [(128,160),(184,96)]); dot(d, (128,160), 18)
    line(d, [(32,160),(56,160)]); line(d, [(200,160),(224,160)])
@icon
def graph(d):  # 꺾은선 그래프
    line(d, [(40,36),(40,216),(220,216)]); line(d, [(72,176),(116,120),(152,150),(208,70)])
@icon
def search(d):  # 돋보기
    circle(d, (108,108), 64); line(d, [(156,156),(216,216)], 28)
@icon
def copy(d):  # 겹친 종이
    rrect(d, (40,40,160,176), 16); d.rounded_rectangle((96,80,216,216), 16, fill=(0,0,0,0)); rrect(d, (96,80,216,216), 16)
@icon
def save(d):  # 플로피
    d.polygon([(40,40),(184,40),(216,72),(216,216),(40,216)], outline=F, width=W)
    d.rectangle((84,40,172,96), outline=F, width=W); d.rectangle((76,140,180,216), outline=F, width=W)
@icon
def info(d):  # i
    circle(d, (128,128), 96); dot(d, (128,80), 16); line(d, [(128,118),(128,184)], 26)
@icon
def log(d):  # 말풍선
    d.rounded_rectangle((32,44,224,176), 28, outline=F, width=W)
    d.polygon([(72,170),(72,224),(124,170)], fill=F); line(d, [(72,92),(184,92)]); line(d, [(72,130),(152,130)])
@icon
def warning(d):  # 세모 !
    d.polygon([(128,32),(232,216),(24,216)], outline=F, width=W); line(d, [(128,96),(128,154)], 24); dot(d, (128,186), 15)
@icon
def error(d):  # 동그라미 X
    circle(d, (128,128), 96); line(d, [(92,92),(164,164)], 24); line(d, [(164,92),(92,164)], 24)
@icon
def close(d):  # X
    line(d, [(56,56),(200,200)], 28); line(d, [(200,56),(56,200)], 28)
@icon
def back(d):  # 왼쪽 화살표
    line(d, [(212,128),(52,128)], 26); line(d, [(116,60),(48,128),(116,196)], 26)

for name, f in icons.items():
    im, d = new(); f(d)
    im.resize((64,64), Image.LANCZOS).save(os.path.join(out, name + '.png'))
    big = Image.new('RGBA', (N,N), (40,44,52,255)); big.alpha_composite(im)
print(len(icons))
