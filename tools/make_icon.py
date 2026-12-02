"""Uygulama ikonunu üretir (Assets/app.ico + app.png). Çalıştırma: python3 tools/make_icon.py"""
from PIL import Image, ImageDraw
import os

S = 1024  # süper-örnekleme boyutu
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# Yuvarlatılmış kare arka plan (koyu lacivert -> mavi degrade)
bg = Image.new("RGBA", (S, S))
bd = ImageDraw.Draw(bg)
for y in range(S):
    t = y / (S - 1)
    c = (int(18 + 20 * t), int(28 + 40 * t), int(52 + 70 * t), 255)
    bd.line([(0, y), (S, y)], fill=c)
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=210, fill=255)
img.paste(bg, (0, 0), mask)

# Ekran çerçevesi
d.rounded_rectangle([190, 250, S - 190, 700], radius=60, outline=(235, 241, 250, 255), width=44)
# Ekran ayağı
d.rounded_rectangle([430, 720, S - 430, 790], radius=20, fill=(235, 241, 250, 255))
d.rounded_rectangle([320, 790, S - 320, 850], radius=28, fill=(235, 241, 250, 255))
# Kayıt noktası (kırmızı)
cx, cy, r = S // 2, 475, 120
d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(235, 52, 64, 255))
d.ellipse([cx - r - 22, cy - r - 22, cx + r + 22, cy + r + 22], outline=(255, 255, 255, 90), width=10)

os.makedirs("src/OtoEkranKayit/Assets", exist_ok=True)
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
imgs = [img.resize((s, s), Image.LANCZOS) for s in sizes]
imgs[-1].save("src/OtoEkranKayit/Assets/app.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
img.resize((256, 256), Image.LANCZOS).save("src/OtoEkranKayit/Assets/app.png")
print("ok")
