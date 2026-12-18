"""Generates FixIt/app.ico (green rounded square with a white F)."""
import os
from PIL import Image, ImageDraw, ImageFont

img = Image.new("RGBA", (256, 256), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
d.rounded_rectangle((8, 8, 248, 248), radius=56, fill=(46, 160, 67, 255))
try:
    font = ImageFont.truetype("segoeuib.ttf", 176)
except OSError:
    font = ImageFont.load_default()
d.text((128, 134), "F", fill="white", font=font, anchor="mm")
out = os.path.join(os.path.dirname(__file__), "..", "FixIt", "app.ico")
img.save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("saved", out)
