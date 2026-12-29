"""Degradazione realistica dei PNG in due varianti: 'scan' (fotocopia/scanner) e 'foto' (smartphone).
Per i documenti marcati degrada_forte produce una foto molto degradata (gate qualità deve fermarla)."""
import os, json, warnings, math, random
warnings.filterwarnings("ignore")
import numpy as np, cv2
from augraphy import InkBleed, SubtleNoise, Jpeg, Brightness, Gamma, LightingGradient, ShadowCast, DirtyRollers, Letterpress

ROOT = "corpus_out"
rng = random.Random(2026)

def resize_w(img, w):
    h = int(img.shape[0] * w / img.shape[1])
    return cv2.resize(img, (w, h), interpolation=cv2.INTER_AREA)

def rotate(img, deg, border=(255,255,255)):
    h, w = img.shape[:2]
    M = cv2.getRotationMatrix2D((w/2, h/2), deg, 1.0)
    return cv2.warpAffine(img, M, (w, h), borderValue=border, flags=cv2.INTER_LINEAR)

def perspective(img, amt):
    h, w = img.shape[:2]
    d = amt
    src = np.float32([[0,0],[w,0],[w,h],[0,h]])
    dst = np.float32([[d*w*rng.uniform(.3,1),d*h*rng.uniform(.3,1)],
                      [w-d*w*rng.uniform(.3,1),d*h*rng.uniform(.2,.8)],
                      [w-d*w*rng.uniform(.2,.8),h-d*h*rng.uniform(.3,1)],
                      [d*w*rng.uniform(.2,.8),h-d*h*rng.uniform(.3,1)]])
    M = cv2.getPerspectiveTransform(src, dst)
    return cv2.warpPerspective(img, M, (w, h), borderValue=(255,255,255))

def safe(aug, img):
    try: return aug(img)
    except Exception: return img

def scan(img):
    im = resize_w(img, 1600)
    im = rotate(im, rng.uniform(-1.4, 1.4))
    im = safe(InkBleed(intensity_range=(0.1,0.4)), im)
    im = safe(Letterpress(n_samples=(100,300), value_range=(200,255)), im)
    im = safe(SubtleNoise(subtle_range=10), im)
    im = safe(Gamma(gamma_range=(0.9,1.1)), im)
    return im, rng.randint(58, 74)

def foto(img):
    im = resize_w(img, 1240)
    im = safe(LightingGradient(light_position=None, direction=rng.randint(0,360),
                               max_brightness=255, min_brightness=0), im)
    im = safe(ShadowCast(shadow_side=rng.choice(["left","right","top","bottom"])), im)
    im = perspective(im, rng.uniform(0.02, 0.05))
    im = rotate(im, rng.uniform(-3, 3))
    k = rng.choice([3,3,5])
    im = cv2.GaussianBlur(im, (k,k), 0)
    im = safe(Brightness(brightness_range=(0.85,1.12)), im)
    return im, rng.randint(52, 70)

def foto_degradata(img):
    """Foto molto compromessa: il gate qualità deve fermarla (skew forte + blur + bassa risoluzione)."""
    im = resize_w(img, 720)
    im = safe(LightingGradient(direction=rng.randint(0,360), max_brightness=255, min_brightness=0), im)
    im = safe(ShadowCast(), im)
    im = perspective(im, rng.uniform(0.06, 0.10))
    im = rotate(im, rng.choice([-9, -8.5, 8.5, 9]))   # skew oltre soglia gate (~6.5°)
    im = cv2.GaussianBlur(im, (9,9), 0)
    im = safe(SubtleNoise(subtle_range=25), im)
    return im, rng.randint(28, 40)

def main():
    manifest = json.load(open(os.path.join(ROOT, "manifest.json")))
    forte = set()
    for fx in manifest["fascicoli"]:
        for d in fx["documenti"]:
            if d.get("degrada_forte"):
                forte.add(os.path.join(ROOT, fx["id"], d["tipo"]))
    pngs = []
    for dp, _, files in os.walk(ROOT):
        for fn in files:
            if fn.endswith(".png"): pngs.append(os.path.join(dp, fn))
    n = 0
    for png in sorted(pngs):
        base = png[:-4]
        scan_p, foto_p = base + ".scan.jpg", base + ".foto.jpg"
        if os.path.exists(scan_p) and os.path.exists(foto_p):
            continue
        img = cv2.imread(png)
        if img is None: continue
        s, sq = scan(img)
        cv2.imwrite(scan_p, s, [cv2.IMWRITE_JPEG_QUALITY, sq])
        if base in forte:
            fim, fq = foto_degradata(img)
        else:
            fim, fq = foto(img)
        cv2.imwrite(foto_p, fim, [cv2.IMWRITE_JPEG_QUALITY, fq])
        n += 1
        if n % 30 == 0: print(f"  {n}/{len(pngs)}")
    print("DONE degrade:", n)

if __name__ == "__main__":
    main()
