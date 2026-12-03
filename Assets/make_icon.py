from pathlib import Path
import math
import struct
import zlib

root = Path(__file__).resolve().parent
sizes = (16, 24, 32, 48, 64, 128, 256)

def inside(x, y, points):
    result = False
    last_x, last_y = points[-1]
    for this_x, this_y in points:
        if (this_y > y) != (last_y > y):
            if x < (last_x - this_x) * (y - this_y) / (last_y - this_y) + this_x:
                result = not result
        last_x, last_y = this_x, this_y
    return result

def rounded(x, y, left, top, right, bottom, r):
    dx = x - min(max(x, left+r), right-r)
    dy = y - min(max(y, top+r), bottom-r)
    return dx*dx + dy*dy <= r*r

def color(x, y):
    if not rounded(x,y,3,3,61,61,15):
        return (0,0,0,0)
    t = min(1, max(0, (x + y - 8) / 112))
    base = tuple(round(a*(1-t)+b*t) for a,b in zip((25,132,123),(11,43,58)))
    if inside(x,y,((8,48),(26,38),(26,42),(12,51))):
        return (77,201,184,255)
    if inside(x,y,((25,14),(40,14),(51,25),(51,50),(48,53),(25,53),(22,50),(22,17))):
        return (5,53,59,255)
    if inside(x,y,((22,11),(38,11),(49,22),(49,47),(46,50),(22,50),(19,47),(19,14))):
        if inside(x,y,((38,11),(38,22),(49,22))):
            return (143,228,207,255)
        if rounded(x,y,25,27,42,30,1.5) or rounded(x,y,25,34,37,37,1.5):
            return (27,129,120,255)
        return (237,253,248,255)
    return (*base,255)

def chunk(kind, data):
    return struct.pack(">I",len(data)) + kind + data + struct.pack(">I",zlib.crc32(kind+data))

def png(n):
    raster = bytearray()
    samples = 4 if n <= 64 else 2
    for y in range(n):
        raster.append(0)
        for x in range(n):
            pixels = [color((x+(i+.5)/samples)*64/n,(y+(j+.5)/samples)*64/n)
                      for i in range(samples) for j in range(samples)]
            alpha = sum(p[3] for p in pixels)
            raster.extend(round(sum(p[c]*p[3] for p in pixels)/alpha) if alpha else 0 for c in range(3))
            raster.append(round(alpha / len(pixels)))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR",struct.pack(">IIBBBBB",n,n,8,6,0,0,0))
            + chunk(b"IDAT",zlib.compress(raster,9)) + chunk(b"IEND",b""))

images = [png(n) for n in sizes]
offset = 6 + 16*len(images)
directory = bytearray(struct.pack("<HHH",0,1,len(images)))
for n, data in zip(sizes, images):
    directory.extend(struct.pack("<BBBBHHII",n%256,n%256,0,0,1,32,len(data),offset))
    offset += len(data)
(root / "QuickPDF.ico").write_bytes(directory + b"".join(images))
